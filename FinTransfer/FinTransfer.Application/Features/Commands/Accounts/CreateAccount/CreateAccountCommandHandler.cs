using System.Data;
using System.Data.Common;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Accounts;
using FinTransfer.Domain.Enums;
using FinTransfer.Infrastructure.Extensions;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Commands.Accounts.CreateAccount;

public sealed record CreateAccountCommand(
    Guid CustomerId,
    string? AccountName,
    Currency Currency) : IRequest<Result<AccountDto>>;

public sealed class CreateAccountCommandHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<CreateAccountCommandHandler> logger)
    : IRequestHandler<CreateAccountCommand, Result<AccountDto>>
{
    public async Task<Result<AccountDto>> Handle(
        CreateAccountCommand request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        if (!currentUser.IsAdmin && request.CustomerId != currentUser.UserId.Value)
        {
            logger.LogWarning(
                "Unauthorized account creation attempt. RequestingUserId: {RequestingUserId}, TargetCustomerId: {TargetCustomerId}",
                currentUser.UserId.Value,
                request.CustomerId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        logger.LogInformation(
            "Creating new account for CustomerId: {CustomerId}, Currency: {Currency}",
            request.CustomerId,
            request.Currency);

        await connection.EnsureOpenAsync(cancellationToken);

        await using var tx = connection is DbConnection asyncConn
            ? await asyncConn.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : (DbTransaction)connection.BeginTransaction(IsolationLevel.ReadCommitted);

        const string getCustomerSql = """
            SELECT "FullName"
            FROM "Customers"
            WHERE "Id" = @CustomerId;
            """;

        var customerFullName = await connection.QueryFirstOrDefaultAsync<string>(
            new CommandDefinition(
                getCustomerSql,
                new { request.CustomerId },
                transaction: tx,
                cancellationToken: cancellationToken));

        if (customerFullName is null)
        {
            logger.LogWarning(
                "Account creation failed because customer was not found. CustomerId: {CustomerId}",
                request.CustomerId);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.CustomerNotFound(request.CustomerId);
        }

        var accountId = Guid.CreateVersion7();
        var now = DateTime.UtcNow;
        var accountNumber = $"TR{now:yyMMdd}{accountId.ToString("N")[^10..].ToUpperInvariant()}";
        var accountName = string.IsNullOrWhiteSpace(request.AccountName)
            ? $"{request.Currency} Hesabı"
            : request.AccountName.Trim();

        const string insertAccountSql = """
            INSERT INTO "Accounts"
                ("Id", "CustomerId", "AccountNumber", "AccountName", "Currency", "Balance", "Status", "CreatedAt")
            VALUES
                (@Id, @CustomerId, @AccountNumber, @AccountName, @Currency, @Balance, @Status, @CreatedAt);
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                insertAccountSql,
                new
                {
                    Id = accountId,
                    request.CustomerId,
                    AccountNumber = accountNumber,
                    AccountName = accountName,
                    Currency = request.Currency.ToString(),
                    Balance = 0m,
                    Status = nameof(AccountStatus.Active),
                    CreatedAt = now
                },
                transaction: tx,
                cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Account created successfully. AccountId: {AccountId}, CustomerId: {CustomerId}, AccountNumber: {AccountNumber}, Currency: {Currency}",
            accountId,
            request.CustomerId,
            accountNumber,
            request.Currency);

        return Result.Success(new AccountDto(
            Id: accountId,
            CustomerId: request.CustomerId,
            AccountName: accountName,
            CustomerFullName: customerFullName,
            AccountNumber: accountNumber,
            Balance: 0m,
            Currency: request.Currency.ToString(),
            Status: nameof(AccountStatus.Active),
            CreatedAt: now,
            UpdatedAt: null));
    }
}