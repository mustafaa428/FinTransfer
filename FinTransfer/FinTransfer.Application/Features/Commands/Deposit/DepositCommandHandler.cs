using System.Data;
using System.Data.Common;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Deposit;
using FinTransfer.Domain.Dtos.Transactions;
using FinTransfer.Domain.Enums;
using FinTransfer.Domain.Events;
using FinTransfer.Infrastructure.Context;
using FinTransfer.Infrastructure.Extensions;
using MassTransit;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Commands.Deposit;

public sealed record DepositCommand(
    Guid AccountId,
    decimal Amount,
    string? Description) : IRequest<Result<TransactionResultDto>>;

public sealed class DepositCommandHandler(
    IDbConnection connection,
    AppDbContext dbContext,
    IPublishEndpoint publishEndpoint,
    ICurrentUserService currentUser,
    ILogger<DepositCommandHandler> logger)
    : IRequestHandler<DepositCommand, Result<TransactionResultDto>>
{
    public async Task<Result<TransactionResultDto>> Handle(
        DepositCommand request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        if (request.Amount <= 0)
            return AppErrors.InvalidAmount();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;

        logger.LogInformation(
            "Deposit transaction started. AccountId: {AccountId}, Amount: {Amount}, RequestingUserId: {RequestingUserId}",
            request.AccountId,
            request.Amount,
            requestingUserId);

        await connection.EnsureOpenAsync(cancellationToken);

        await using var tx = connection is DbConnection asyncConn
            ? await asyncConn.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : (DbTransaction)connection.BeginTransaction(IsolationLevel.ReadCommitted);

        await dbContext.Database.UseTransactionAsync(tx, cancellationToken);

        const string lockAccountSql = """
            SELECT 
                a."Id",
                a."CustomerId",
                a."AccountNumber",
                a."Balance",
                a."Currency",
                a."Status",
                c."Email" AS "CustomerEmail",
                c."FullName" AS "CustomerFullName"
            FROM "Accounts" a
            INNER JOIN "Customers" c ON c."Id" = a."CustomerId"
            WHERE a."Id" = @AccountId
            FOR UPDATE OF a;
            """;

        var account = await connection.QueryFirstOrDefaultAsync<AccountLockDto>(
            new CommandDefinition(lockAccountSql, new { request.AccountId }, transaction: tx, cancellationToken: cancellationToken));

        if (account is null)
        {
            logger.LogWarning(
                "Deposit rejected because account was not found. AccountId: {AccountId}, Amount: {Amount}",
                request.AccountId,
                request.Amount);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.AccountNotFound(request.AccountId);
        }

        if (!isAdmin && account.CustomerId != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized deposit attempt. AccountId: {AccountId}, OwnerId: {OwnerId}, RequestingUserId: {RequestingUserId}",
                account.Id,
                account.CustomerId,
                requestingUserId);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.UnauthorizedAccountAccess();
        }

        if (account.Status != AccountStatus.Active)
        {
            logger.LogWarning(
                "Deposit rejected because account is inactive. AccountId: {AccountId}, AccountNumber: {AccountNumber}, Status: {Status}, Amount: {Amount}",
                account.Id,
                account.AccountNumber,
                account.Status,
                request.Amount);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.AccountInactive(account.AccountNumber);
        }

        var balanceAfter = account.Balance + request.Amount;
        var now = DateTime.UtcNow;
        var transactionId = Guid.CreateVersion7();
        var referenceNumber = $"DEP-{now:yyyyMMdd}-{transactionId.ToString("N")[^12..].ToUpperInvariant()}";

        const string updateAccountSql = """
            UPDATE "Accounts"
            SET "Balance" = @BalanceAfter,
                "UpdatedAt" = @Now
            WHERE "Id" = @AccountId;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(updateAccountSql, new
            {
                BalanceAfter = balanceAfter,
                Now = now,
                request.AccountId
            }, transaction: tx, cancellationToken: cancellationToken));

        const string insertTransactionSql = """
            INSERT INTO "Transactions"
                ("Id", "ReferenceNumber", "SourceAccountId", "TargetAccountId", "Amount", "Currency", "Type", "Status", "Description", "CompletedAt", "CreatedAt")
            VALUES
                (@Id, @ReferenceNumber, NULL, @TargetAccountId, @Amount, @Currency, @Type, @Status, @Description, @CompletedAt, @CreatedAt);
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(insertTransactionSql, new
            {
                Id = transactionId,
                ReferenceNumber = referenceNumber,
                TargetAccountId = account.Id,
                request.Amount,
                account.Currency,
                Type = nameof(TransactionType.Deposit),
                Status = nameof(TransactionStatus.Completed),
                request.Description,
                CompletedAt = now,
                CreatedAt = now
            }, transaction: tx, cancellationToken: cancellationToken));

        const string insertLedgerSql = """
            INSERT INTO "LedgerEntries"
                ("Id", "TransactionId", "AccountId", "Direction", "Amount", "BalanceAfter", "CreatedAt")
            VALUES
                (@Id, @TransactionId, @AccountId, @Direction, @Amount, @BalanceAfter, @CreatedAt);
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(insertLedgerSql, new
            {
                Id = Guid.CreateVersion7(),
                TransactionId = transactionId,
                AccountId = account.Id,
                Direction = nameof(EntryDirection.Credit),
                request.Amount,
                BalanceAfter = balanceAfter,
                CreatedAt = now
            }, transaction: tx, cancellationToken: cancellationToken));

        await publishEndpoint.Publish(new TransactionCompletedEvent(
            TransactionId: transactionId,
            ReferenceNumber: referenceNumber,
            TransactionType: nameof(TransactionType.Deposit),
            Amount: request.Amount,
            Currency: account.Currency,
            SourceAccountNumber: null,
            SourceCustomerEmail: null,
            SourceCustomerName: null,
            TargetAccountNumber: account.AccountNumber,
            TargetCustomerEmail: account.CustomerEmail,
            TargetCustomerName: account.CustomerFullName,
            Description: request.Description,
            OccurredAtUtc: now), cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Deposit transaction completed successfully. TransactionId: {TransactionId}, ReferenceNumber: {ReferenceNumber}, AccountId: {AccountId}, AccountNumber: {AccountNumber}, Amount: {Amount}, Currency: {Currency}, BalanceAfter: {BalanceAfter}",
            transactionId,
            referenceNumber,
            account.Id,
            account.AccountNumber,
            request.Amount,
            account.Currency,
            balanceAfter);

        return Result.Success(new TransactionResultDto(
            TransactionId: transactionId,
            ReferenceNumber: referenceNumber,
            Type: nameof(TransactionType.Deposit),
            Status: nameof(TransactionStatus.Completed),
            Amount: request.Amount,
            Currency: account.Currency,
            SourceBalanceAfter: null,
            TargetBalanceAfter: balanceAfter,
            CreatedAtUtc: now));
    }
}