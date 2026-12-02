using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Accounts;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Accounts.GetAccountById;

public sealed record GetAccountByIdQuery(Guid AccountId) : IRequest<Result<AccountDto>>;

public sealed class GetAccountByIdQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetAccountByIdQueryHandler> logger)
    : IRequestHandler<GetAccountByIdQuery, Result<AccountDto>>
{
    public async Task<Result<AccountDto>> Handle(
        GetAccountByIdQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;

        logger.LogDebug(
            "Fetching account details. AccountId: {AccountId}, RequestingUserId: {RequestingUserId}, IsAdmin: {IsAdmin}",
            request.AccountId,
            requestingUserId,
            isAdmin);

        const string sql = """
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
            WHERE a."Id" = @AccountId;
            """;

        var account = await connection.QueryFirstOrDefaultAsync<AccountDto>(
            new CommandDefinition(sql, new { request.AccountId }, cancellationToken: cancellationToken));

        if (account is null)
        {
            logger.LogWarning(
                "Account lookup failed because account was not found. AccountId: {AccountId}, RequestingUserId: {RequestingUserId}",
                request.AccountId,
                requestingUserId);

            return AppErrors.AccountNotFound(request.AccountId);
        }

        if (!isAdmin && account.CustomerId != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized account detail access attempt. AccountId: {AccountId}, OwnerId: {OwnerId}, RequestingUserId: {RequestingUserId}",
                account.Id,
                account.CustomerId,
                requestingUserId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        logger.LogDebug(
            "Account details retrieved successfully. AccountId: {AccountId}, CustomerId: {CustomerId}, AccountNumber: {AccountNumber}, Currency: {Currency}, Status: {Status}",
            account.Id,
            account.CustomerId,
            account.AccountNumber,
            account.Currency,
            account.Status);

        return Result.Success(account);
    }
}