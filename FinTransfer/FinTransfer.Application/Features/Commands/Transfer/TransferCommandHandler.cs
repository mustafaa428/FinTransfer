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

namespace FinTransfer.Application.Features.Commands.Transfer;

public sealed record TransferCommand(
    Guid SourceAccountId,
    Guid TargetAccountId,
    decimal Amount,
    string? Description) : IRequest<Result<TransactionResultDto>>;

public sealed class TransferCommandHandler(
    IDbConnection connection,
    AppDbContext dbContext,
    IPublishEndpoint publishEndpoint,
    ICurrentUserService currentUser,
    ILogger<TransferCommandHandler> logger)
    : IRequestHandler<TransferCommand, Result<TransactionResultDto>>
{
    public async Task<Result<TransactionResultDto>> Handle(
        TransferCommand request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        if (request.Amount <= 0)
            return AppErrors.InvalidAmount();

        if (request.SourceAccountId == request.TargetAccountId)
            return AppErrors.SameAccountTransfer();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;

        logger.LogInformation(
            "Transfer transaction started. SourceAccountId: {SourceAccountId}, TargetAccountId: {TargetAccountId}, Amount: {Amount}, RequestingUserId: {RequestingUserId}",
            request.SourceAccountId,
            request.TargetAccountId,
            request.Amount,
            requestingUserId);

        await connection.EnsureOpenAsync(cancellationToken);

        await using var tx = connection is DbConnection asyncConn
            ? await asyncConn.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : (DbTransaction)connection.BeginTransaction(IsolationLevel.ReadCommitted);

        await dbContext.Database.UseTransactionAsync(tx, cancellationToken);

        var orderedIds = new[] { request.SourceAccountId, request.TargetAccountId }
            .OrderBy(id => id)
            .ToArray();

        const string lockAccountsSql = """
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
            WHERE a."Id" = ANY(@AccountIds)
            ORDER BY a."Id"
            FOR UPDATE OF a;
            """;

        var lockedAccounts = (await connection.QueryAsync<AccountLockDto>(
            new CommandDefinition(lockAccountsSql, new { AccountIds = orderedIds }, transaction: tx, cancellationToken: cancellationToken)))
            .ToList();

        var sourceAccount = lockedAccounts.FirstOrDefault(a => a.Id == request.SourceAccountId);
        if (sourceAccount is null)
        {
            logger.LogWarning(
                "Transfer rejected because source account was not found. SourceAccountId: {SourceAccountId}, TargetAccountId: {TargetAccountId}, Amount: {Amount}",
                request.SourceAccountId,
                request.TargetAccountId,
                request.Amount);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.SourceAccountNotFound(request.SourceAccountId);
        }

        if (!isAdmin && sourceAccount.CustomerId != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized transfer attempt. SourceAccountId: {SourceAccountId}, OwnerId: {OwnerId}, RequestingUserId: {RequestingUserId}",
                sourceAccount.Id,
                sourceAccount.CustomerId,
                requestingUserId);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.UnauthorizedAccountAccess();
        }

        var targetAccount = lockedAccounts.FirstOrDefault(a => a.Id == request.TargetAccountId);
        if (targetAccount is null)
        {
            logger.LogWarning(
                "Transfer rejected because target account was not found. SourceAccountId: {SourceAccountId}, TargetAccountId: {TargetAccountId}, Amount: {Amount}",
                request.SourceAccountId,
                request.TargetAccountId,
                request.Amount);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.TargetAccountNotFound(request.TargetAccountId);
        }

        if (sourceAccount.Status != AccountStatus.Active)
        {
            logger.LogWarning(
                "Transfer rejected because source account is inactive. SourceAccountId: {SourceAccountId}, SourceAccountNumber: {SourceAccountNumber}, Status: {Status}, Amount: {Amount}",
                sourceAccount.Id,
                sourceAccount.AccountNumber,
                sourceAccount.Status,
                request.Amount);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.AccountInactive(sourceAccount.AccountNumber);
        }

        if (targetAccount.Status != AccountStatus.Active)
        {
            logger.LogWarning(
                "Transfer rejected because target account is inactive. TargetAccountId: {TargetAccountId}, TargetAccountNumber: {TargetAccountNumber}, Status: {Status}, Amount: {Amount}",
                targetAccount.Id,
                targetAccount.AccountNumber,
                targetAccount.Status,
                request.Amount);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.AccountInactive(targetAccount.AccountNumber);
        }

        if (!string.Equals(sourceAccount.Currency, targetAccount.Currency, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning(
                "Transfer rejected due to currency mismatch. SourceAccountId: {SourceAccountId}, SourceCurrency: {SourceCurrency}, TargetAccountId: {TargetAccountId}, TargetCurrency: {TargetCurrency}, Amount: {Amount}",
                sourceAccount.Id,
                sourceAccount.Currency,
                targetAccount.Id,
                targetAccount.Currency,
                request.Amount);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.CurrencyMismatch(sourceAccount.Currency, targetAccount.Currency);
        }

        if (sourceAccount.Balance < request.Amount)
        {
            logger.LogWarning(
                "Transfer rejected due to insufficient balance. SourceAccountId: {SourceAccountId}, SourceAccountNumber: {SourceAccountNumber}, AvailableBalance: {AvailableBalance}, RequestedAmount: {RequestedAmount}, Currency: {Currency}",
                sourceAccount.Id,
                sourceAccount.AccountNumber,
                sourceAccount.Balance,
                request.Amount,
                sourceAccount.Currency);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.InsufficientBalance(sourceAccount.Balance, request.Amount, sourceAccount.Currency);
        }

        var sourceBalanceAfter = sourceAccount.Balance - request.Amount;
        var targetBalanceAfter = targetAccount.Balance + request.Amount;

        var now = DateTime.UtcNow;
        var transactionId = Guid.CreateVersion7();
        var referenceNumber = $"TRF-{now:yyyyMMdd}-{transactionId.ToString("N")[^12..].ToUpperInvariant()}";

        const string updateAccountSql = """
            UPDATE "Accounts"
            SET "Balance" = @Balance,
                "UpdatedAt" = @Now
            WHERE "Id" = @Id;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(updateAccountSql, new { Balance = sourceBalanceAfter, Now = now, Id = sourceAccount.Id }, transaction: tx, cancellationToken: cancellationToken));

        await connection.ExecuteAsync(
            new CommandDefinition(updateAccountSql, new { Balance = targetBalanceAfter, Now = now, Id = targetAccount.Id }, transaction: tx, cancellationToken: cancellationToken));

        const string insertTransactionSql = """
            INSERT INTO "Transactions"
                ("Id", "ReferenceNumber", "SourceAccountId", "TargetAccountId", "Amount", "Currency", "Type", "Status", "Description", "CompletedAt", "CreatedAt")
            VALUES
                (@Id, @ReferenceNumber, @SourceAccountId, @TargetAccountId, @Amount, @Currency, @Type, @Status, @Description, @CompletedAt, @CreatedAt);
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(insertTransactionSql, new
            {
                Id = transactionId,
                ReferenceNumber = referenceNumber,
                SourceAccountId = sourceAccount.Id,
                TargetAccountId = targetAccount.Id,
                request.Amount,
                sourceAccount.Currency,
                Type = nameof(TransactionType.Transfer),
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
            new CommandDefinition(insertLedgerSql, new[]
            {
                new
                {
                    Id = Guid.CreateVersion7(),
                    TransactionId = transactionId,
                    AccountId = sourceAccount.Id,
                    Direction = nameof(EntryDirection.Debit),
                    request.Amount,
                    BalanceAfter = sourceBalanceAfter,
                    CreatedAt = now
                },
                new
                {
                    Id = Guid.CreateVersion7(),
                    TransactionId = transactionId,
                    AccountId = targetAccount.Id,
                    Direction = nameof(EntryDirection.Credit),
                    request.Amount,
                    BalanceAfter = targetBalanceAfter,
                    CreatedAt = now
                }
            }, transaction: tx, cancellationToken: cancellationToken));

        await publishEndpoint.Publish(new TransactionCompletedEvent(
            TransactionId: transactionId,
            ReferenceNumber: referenceNumber,
            TransactionType: nameof(TransactionType.Transfer),
            Amount: request.Amount,
            Currency: sourceAccount.Currency,
            SourceAccountNumber: sourceAccount.AccountNumber,
            SourceCustomerEmail: sourceAccount.CustomerEmail,
            SourceCustomerName: sourceAccount.CustomerFullName,
            TargetAccountNumber: targetAccount.AccountNumber,
            TargetCustomerEmail: targetAccount.CustomerEmail,
            TargetCustomerName: targetAccount.CustomerFullName,
            Description: request.Description,
            OccurredAtUtc: now), cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Transfer transaction completed successfully. TransactionId: {TransactionId}, ReferenceNumber: {ReferenceNumber}, SourceAccountId: {SourceAccountId}, SourceAccountNumber: {SourceAccountNumber}, TargetAccountId: {TargetAccountId}, TargetAccountNumber: {TargetAccountNumber}, Amount: {Amount}, Currency: {Currency}, SourceBalanceAfter: {SourceBalanceAfter}, TargetBalanceAfter: {TargetBalanceAfter}",
            transactionId,
            referenceNumber,
            sourceAccount.Id,
            sourceAccount.AccountNumber,
            targetAccount.Id,
            targetAccount.AccountNumber,
            request.Amount,
            sourceAccount.Currency,
            sourceBalanceAfter,
            targetBalanceAfter);

        return Result.Success(new TransactionResultDto(
            TransactionId: transactionId,
            ReferenceNumber: referenceNumber,
            Type: nameof(TransactionType.Transfer),
            Status: nameof(TransactionStatus.Completed),
            Amount: request.Amount,
            Currency: sourceAccount.Currency,
            SourceBalanceAfter: sourceBalanceAfter,
            TargetBalanceAfter: targetBalanceAfter,
            CreatedAtUtc: now));
    }
}