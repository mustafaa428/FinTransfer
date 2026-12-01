using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Common;
using FinTransfer.Domain.Dtos.Transactions;
using MediatR;

namespace FinTransfer.Application.Features.Queries.Transactions.GetAccountLedger;

public sealed record GetAccountLedgerQuery(
    Guid AccountId,
    int Page = 1,
    int PageSize = 20) : IRequest<Result<PagedResultDto<LedgerEntryDto>>>;

public sealed class GetAccountLedgerQueryHandler(IDbConnection connection)
    : IRequestHandler<GetAccountLedgerQuery, Result<PagedResultDto<LedgerEntryDto>>>
{
    public async Task<Result<PagedResultDto<LedgerEntryDto>>> Handle(
        GetAccountLedgerQuery request,
        CancellationToken cancellationToken)
    {
        const string accountExistsSql = """
            SELECT EXISTS(SELECT 1 FROM "Accounts" WHERE "Id" = @AccountId);
            """;

        var exists = await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(accountExistsSql, new { request.AccountId }, cancellationToken: cancellationToken));

        if (!exists)
            return AppErrors.AccountNotFound(request.AccountId);

        const string countSql = """
            SELECT COUNT(*)
            FROM "LedgerEntries"
            WHERE "AccountId" = @AccountId;
            """;

        var totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, new { request.AccountId }, cancellationToken: cancellationToken));

        var offset = (request.Page - 1) * request.PageSize;

        const string itemsSql = """
            SELECT
                le."Id" AS "LedgerEntryId",
                t."Id" AS "TransactionId",
                t."ReferenceNumber",
                t."Type" AS "TransactionType",
                le."Direction" AS "Direction",
                le."Amount",
                CASE
                    WHEN le."Direction" = 'Credit' THEN le."BalanceAfter" - le."Amount"
                    ELSE le."BalanceAfter" + le."Amount"
                END AS "BalanceBefore",
                le."BalanceAfter",
                CASE
                    WHEN t."SourceAccountId" = @AccountId THEN targetAcc."AccountNumber"
                    ELSE sourceAcc."AccountNumber"
                END AS "CounterpartyAccountNumber",
                t."Description",
                le."CreatedAt" AS "CreatedAtUtc"
            FROM "LedgerEntries" le
            INNER JOIN "Transactions" t ON t."Id" = le."TransactionId"
            LEFT JOIN "Accounts" sourceAcc ON sourceAcc."Id" = t."SourceAccountId"
            LEFT JOIN "Accounts" targetAcc ON targetAcc."Id" = t."TargetAccountId"
            WHERE le."AccountId" = @AccountId
            ORDER BY le."CreatedAt" DESC
            LIMIT @PageSize OFFSET @Offset;
            """;

        var items = (await connection.QueryAsync<LedgerEntryDto>(
            new CommandDefinition(itemsSql, new { request.AccountId, request.PageSize, Offset = offset }, cancellationToken: cancellationToken)))
            .ToList();

        return new PagedResultDto<LedgerEntryDto>(
            Items: items,
            Page: request.Page,
            PageSize: request.PageSize,
            TotalCount: totalCount);
    }
}