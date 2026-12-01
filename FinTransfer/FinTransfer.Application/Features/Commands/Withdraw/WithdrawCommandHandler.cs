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

namespace FinTransfer.Application.Features.Commands.Withdraw;

public sealed record WithdrawCommand(
    Guid AccountId,
    decimal Amount,
    string? Description) : IRequest<Result<TransactionResultDto>>;

public sealed class WithdrawCommandHandler(
    IDbConnection connection,
    AppDbContext dbContext,
    IPublishEndpoint publishEndpoint)
    : IRequestHandler<WithdrawCommand, Result<TransactionResultDto>>
{
    public async Task<Result<TransactionResultDto>> Handle(
        WithdrawCommand request,
        CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Open)
            await ((DbConnection)connection).OpenAsync(cancellationToken);

        await using var tx = await ((DbConnection)connection).BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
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

        var account = await connection.QueryFirstOrDefaultAsync<AccountLockRow>(
            new CommandDefinition(lockAccountSql, new { request.AccountId }, transaction: tx, cancellationToken: cancellationToken));

        if (account is null)
            return AppErrors.AccountNotFound(request.AccountId);

        if (account.Status != AccountStatus.Active)
            return AppErrors.AccountInactive(account.AccountNumber);

        if (account.Balance < request.Amount)
            return AppErrors.InsufficientBalance(account.Balance, request.Amount, account.Currency);

        var balanceAfter = account.Balance - request.Amount;
        var now = DateTime.UtcNow;
        var transactionId = Guid.CreateVersion7();
        var referenceNumber = $"WDR-{now:yyyyMMdd}-{transactionId.ToString("N")[..8].ToUpperInvariant()}";

        const string updateAccountSql = """
            UPDATE "Accounts"
            SET "Balance" = @BalanceAfter,
                "UpdatedAt" = @Now
            WHERE "Id" = @AccountId;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(updateAccountSql, new { BalanceAfter = balanceAfter, Now = now, request.AccountId }, transaction: tx, cancellationToken: cancellationToken));

        const string insertTransactionSql = """
            INSERT INTO "Transactions"
                ("Id", "ReferenceNumber", "SourceAccountId", "TargetAccountId", "Amount", "Currency", "Type", "Status", "Description", "CompletedAt", "CreatedAt")
            VALUES
                (@Id, @ReferenceNumber, @SourceAccountId, NULL, @Amount, @Currency, @Type, @Status, @Description, @CompletedAt, @CreatedAt);
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(insertTransactionSql, new
            {
                Id = transactionId,
                ReferenceNumber = referenceNumber,
                SourceAccountId = account.Id,
                request.Amount,
                account.Currency,
                Type = nameof(TransactionType.Withdrawal),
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
                Direction = nameof(EntryDirection.Debit),
                request.Amount,
                BalanceAfter = balanceAfter,
                CreatedAt = now
            }, transaction: tx, cancellationToken: cancellationToken));

        await publishEndpoint.Publish(new TransactionCompletedEvent(
            TransactionId: transactionId,
            ReferenceNumber: referenceNumber,
            TransactionType: nameof(TransactionType.Withdrawal),
            Amount: request.Amount,
            Currency: account.Currency,
            SourceAccountNumber: account.AccountNumber,
            SourceCustomerEmail: account.CustomerEmail,
            SourceCustomerName: account.CustomerFullName,
            TargetAccountNumber: null,
            TargetCustomerEmail: null,
            TargetCustomerName: null,
            Description: request.Description,
            OccurredAtUtc: now), cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return new TransactionResultDto(
            TransactionId: transactionId,
            ReferenceNumber: referenceNumber,
            Type: nameof(TransactionType.Withdrawal),
            Status: nameof(TransactionStatus.Completed),
            Amount: request.Amount,
            Currency: account.Currency,
            SourceBalanceAfter: balanceAfter,
            TargetBalanceAfter: null,
            CreatedAtUtc: now);
    }
}