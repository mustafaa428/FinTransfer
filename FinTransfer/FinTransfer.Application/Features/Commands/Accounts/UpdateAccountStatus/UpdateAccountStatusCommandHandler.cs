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

namespace FinTransfer.Application.Features.Commands.Accounts.UpdateAccountStatus;

public sealed record UpdateAccountStatusCommand(
    Guid AccountId,
    AccountStatus Status) : IRequest<Result<AccountDto>>;

public sealed class UpdateAccountStatusCommandHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<UpdateAccountStatusCommandHandler> logger)
    : IRequestHandler<UpdateAccountStatusCommand, Result<AccountDto>>
{
    public async Task<Result<AccountDto>> Handle(
        UpdateAccountStatusCommand request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || !currentUser.IsAdmin)
            return AppErrors.UnauthorizedAccountAccess();

        logger.LogInformation(
            "Updating account status. AccountId: {AccountId}, TargetStatus: {TargetStatus}, RequestingUserId: {RequestingUserId}",
            request.AccountId,
            request.Status,
            currentUser.UserId);

        await connection.EnsureOpenAsync(cancellationToken);

        await using var tx = connection is DbConnection asyncConn
            ? await asyncConn.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : (DbTransaction)connection.BeginTransaction(IsolationLevel.ReadCommitted);

        const string lockSql = """
            SELECT 
                a."Id",
                a."CustomerId",
                a."AccountName",
                c."FullName" AS "CustomerFullName",
                a."AccountNumber",
                a."Balance",
                a."Currency",
                a."Status",
                a."CreatedAt",
                a."UpdatedAt"
            FROM "Accounts" a
            INNER JOIN "Customers" c ON c."Id" = a."CustomerId"
            WHERE a."Id" = @AccountId
            FOR UPDATE OF a;
            """;

        var account = await connection.QueryFirstOrDefaultAsync<AccountDto>(
            new CommandDefinition(lockSql, new { request.AccountId }, transaction: tx, cancellationToken: cancellationToken));

        if (account is null)
        {
            logger.LogWarning(
                "Account status update failed because account was not found. AccountId: {AccountId}",
                request.AccountId);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.AccountNotFound(request.AccountId);
        }

        var targetStatus = request.Status.ToString();

        if (string.Equals(account.Status, targetStatus, StringComparison.OrdinalIgnoreCase))
        {
            await tx.CommitAsync(cancellationToken);

            logger.LogInformation(
                "Account status update skipped (already in target status). AccountId: {AccountId}, AccountNumber: {AccountNumber}, Status: {Status}",
                account.Id,
                account.AccountNumber,
                account.Status);

            return Result.Success(account);
        }

        if (request.Status == AccountStatus.Passive && account.Balance > 0)
        {
            logger.LogWarning(
                "Account deactivation rejected due to non-zero balance. AccountId: {AccountId}, AccountNumber: {AccountNumber}, Balance: {Balance}, Currency: {Currency}",
                account.Id,
                account.AccountNumber,
                account.Balance,
                account.Currency);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.CannotDeactivateAccountWithBalance(account.AccountNumber, account.Balance, account.Currency);
        }

        var now = DateTime.UtcNow;

        const string updateSql = """
            UPDATE "Accounts"
            SET "Status" = @Status,
                "UpdatedAt" = @Now
            WHERE "Id" = @AccountId;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(updateSql, new
            {
                Status = targetStatus,
                Now = now,
                request.AccountId
            }, transaction: tx, cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Account status updated successfully. AccountId: {AccountId}, AccountNumber: {AccountNumber}, PreviousStatus: {PreviousStatus}, NewStatus: {NewStatus}",
            account.Id,
            account.AccountNumber,
            account.Status,
            targetStatus);

        return Result.Success(account with
        {
            Status = targetStatus,
            UpdatedAt = now
        });
    }
}