using System.Data;
using System.Data.Common;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Deposit;
using FinTransfer.Domain.Dtos.Transactions;
using FinTransfer.Domain.Enums;
using FinTransfer.Domain.Events;
using FinTransfer.Infrastructure.Context;
using MassTransit;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace FinTransfer.Application.Features.Commands.Transfer;

public sealed record TransferCommand(
    Guid SourceAccountId,
    Guid TargetAccountId,
    decimal Amount,
    string? Description) : IRequest<Result<TransactionResultDto>>;

public sealed class TransferCommandHandler(
    IDbConnection connection,
    AppDbContext dbContext,
    IPublishEndpoint publishEndpoint)
    : IRequestHandler<TransferCommand, Result<TransactionResultDto>>
{
    public async Task<Result<TransactionResultDto>> Handle(
        TransferCommand request,
        CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Open)
            await ((DbConnection)connection).OpenAsync(cancellationToken);

        await using var tx = await ((DbConnection)connection).BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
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

        var lockedAccounts = (await connection.QueryAsync<AccountLockRow>(
            new CommandDefinition(lockAccountsSql, new { AccountIds = orderedIds }, transaction: tx, cancellationToken: cancellationToken)))
            .ToList();

        var sourceAccount = lockedAccounts.FirstOrDefault(a => a.Id == request.SourceAccountId);
        if (sourceAccount is null)
            return AppErrors.SourceAccountNotFound(request.SourceAccountId);

        var targetAccount = lockedAccounts.FirstOrDefault(a => a.Id == request.TargetAccountId);
        if (targetAccount is null)
            return AppErrors.TargetAccountNotFound(request.TargetAccountId);

        if (sourceAccount.Status != AccountStatus.Active)
            return AppErrors.AccountInactive(sourceAccount.AccountNumber);

        if (targetAccount.Status != AccountStatus.Active)
            return AppErrors.AccountInactive(targetAccount.AccountNumber);

        if (!string.Equals(sourceAccount.Currency, targetAccount.Currency, StringComparison.OrdinalIgnoreCase))
            return AppErrors.CurrencyMismatch(sourceAccount.Currency, targetAccount.Currency);

        if (sourceAccount.Balance < request.Amount)
            return AppErrors.InsufficientBalance(sourceAccount.Balance, request.Amount, sourceAccount.Currency);

        var sourceBalanceAfter = sourceAccount.Balance - request.Amount;
        var targetBalanceAfter = targetAccount.Balance + request.Amount;

        var now = DateTime.UtcNow;
        var transactionId = Guid.CreateVersion7();
        var referenceNumber = $"TRF-{now:yyyyMMdd}-{transactionId.ToString("N")[..8].ToUpperInvariant()}";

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

        return new TransactionResultDto(
            TransactionId: transactionId,
            ReferenceNumber: referenceNumber,
            Type: nameof(TransactionType.Transfer),
            Status: nameof(TransactionStatus.Completed),
            Amount: request.Amount,
            Currency: sourceAccount.Currency,
            SourceBalanceAfter: sourceBalanceAfter,
            TargetBalanceAfter: targetBalanceAfter,
            CreatedAtUtc: now);
    }
}