using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Accounts;
using FinTransfer.Infrastructure.Extensions;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Accounts.GetCustomerAccounts;

public sealed record GetCustomerAccountsQuery(Guid CustomerId) : IRequest<Result<IReadOnlyList<AccountDto>>>;

public sealed class GetCustomerAccountsQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetCustomerAccountsQueryHandler> logger)
    : IRequestHandler<GetCustomerAccountsQuery, Result<IReadOnlyList<AccountDto>>>
{
    public async Task<Result<IReadOnlyList<AccountDto>>> Handle(
        GetCustomerAccountsQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;

        logger.LogDebug(
            "Fetching accounts. TargetCustomerId: {CustomerId}, RequestingUserId: {RequestingUserId}, IsAdmin: {IsAdmin}",
            request.CustomerId,
            requestingUserId,
            isAdmin);

        if (!isAdmin && request.CustomerId != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized customer accounts access attempt. TargetCustomerId: {CustomerId}, RequestingUserId: {RequestingUserId}",
                request.CustomerId,
                requestingUserId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        await connection.EnsureOpenAsync(cancellationToken);

        const string customerExistsSql = """
            SELECT EXISTS(SELECT 1 FROM "Customers" WHERE "Id" = @CustomerId);
            """;

        var customerExists = await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(customerExistsSql, new { request.CustomerId }, cancellationToken: cancellationToken));

        if (!customerExists)
        {
            logger.LogWarning(
                "Customer accounts lookup failed because customer was not found. CustomerId: {CustomerId}, RequestingUserId: {RequestingUserId}",
                request.CustomerId,
                requestingUserId);

            return AppErrors.CustomerNotFound(request.CustomerId);
        }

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
            WHERE a."CustomerId" = @CustomerId
            ORDER BY a."CreatedAt" ASC;
            """;

        var accounts = (await connection.QueryAsync<AccountDto>(
            new CommandDefinition(sql, new { request.CustomerId }, cancellationToken: cancellationToken)))
            .ToList();

        logger.LogDebug(
            "Customer accounts retrieved successfully. CustomerId: {CustomerId}, AccountCount: {AccountCount}",
            request.CustomerId,
            accounts.Count);

        return Result.Success<IReadOnlyList<AccountDto>>(accounts);
    }
}