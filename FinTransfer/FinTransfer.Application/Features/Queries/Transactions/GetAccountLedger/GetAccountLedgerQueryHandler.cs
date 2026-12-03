using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Common;
using FinTransfer.Domain.Dtos.Transactions;
using FinTransfer.Infrastructure.Extensions;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Transactions.GetAccountLedger;

public sealed record GetAccountLedgerQuery(
    Guid AccountId,
    int Page = 1,
    int PageSize = 20) : IRequest<Result<PagedResultDto<LedgerEntryDto>>>;

public sealed class GetAccountLedgerQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetAccountLedgerQueryHandler> logger)
    : IRequestHandler<GetAccountLedgerQuery, Result<PagedResultDto<LedgerEntryDto>>>
{
    public async Task<Result<PagedResultDto<LedgerEntryDto>>> Handle(
        GetAccountLedgerQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;

        logger.LogDebug(
            "Fetching transaction ledger entries. AccountId: {AccountId}, RequestingUserId: {RequestingUserId}, IsAdmin: {IsAdmin}, Page: {Page}, PageSize: {PageSize}",
            request.AccountId,
            requestingUserId,
            isAdmin,
            request.Page,
            request.PageSize);

        await connection.EnsureOpenAsync(cancellationToken);

        const string ownerSql = """
            SELECT "CustomerId"
            FROM "Accounts"
            WHERE "Id" = @AccountId;
            """;

        var ownerId = await connection.QueryFirstOrDefaultAsync<Guid?>(
            new CommandDefinition(ownerSql, new { request.AccountId }, cancellationToken: cancellationToken));

        if (ownerId is null)
        {
            logger.LogWarning(
                "Transaction ledger lookup failed because account was not found. AccountId: {AccountId}, RequestingUserId: {RequestingUserId}",
                request.AccountId,
                requestingUserId);

            return AppErrors.AccountNotFound(request.AccountId);
        }

        if (!isAdmin && ownerId.Value != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized transaction ledger access attempt. AccountId: {AccountId}, OwnerId: {OwnerId}, RequestingUserId: {RequestingUserId}",
                request.AccountId,
                ownerId.Value,
                requestingUserId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        var offset = (request.Page - 1) * request.PageSize;

        const string ledgerSql = """
            SELECT COUNT(*)::int
            FROM "LedgerEntries"
            WHERE "AccountId" = @AccountId;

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
            ORDER BY le."CreatedAt" DESC, le."Id" DESC
            LIMIT @PageSize OFFSET @Offset;
            """;

        await using var multi = await connection.QueryMultipleAsync(
            new CommandDefinition(ledgerSql, new
            {
                request.AccountId,
                request.PageSize,
                Offset = offset
            }, cancellationToken: cancellationToken));

        var totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<LedgerEntryDto>()).ToList();

        logger.LogDebug(
            "Transaction ledger entries retrieved successfully. AccountId: {AccountId}, TotalCount: {TotalCount}, ReturnedCount: {ReturnedCount}, Page: {Page}",
            request.AccountId,
            totalCount,
            items.Count,
            request.Page);

        return Result.Success(new PagedResultDto<LedgerEntryDto>(
            Items: items,
            PageNumber: request.Page,
            PageSize: request.PageSize,
            TotalCount: totalCount));
    }
}