using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Common;
using FinTransfer.Domain.Dtos.Ledger;
using FinTransfer.Domain.Enums;
using FinTransfer.Infrastructure.Extensions;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Accounts.GetAccountLedger;

public sealed record GetAccountLedgerQuery(
    Guid AccountId,
    DateTime? StartDateUtc = null,
    DateTime? EndDateUtc = null,
    TransactionType? Type = null,
    EntryDirection? Direction = null,
    decimal? MinAmount = null,
    decimal? MaxAmount = null,
    string SortBy = "createdAt",
    string SortDirection = "desc",
    int PageNumber = 1,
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
            "Fetching account ledger. AccountId: {AccountId}, RequestingUserId: {RequestingUserId}, PageNumber: {PageNumber}, PageSize: {PageSize}, SortBy: {SortBy}, SortDirection: {SortDirection}",
            request.AccountId,
            requestingUserId,
            request.PageNumber,
            request.PageSize,
            request.SortBy,
            request.SortDirection);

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
                "Account ledger lookup failed because account was not found. AccountId: {AccountId}, RequestingUserId: {RequestingUserId}",
                request.AccountId,
                requestingUserId);

            return AppErrors.AccountNotFound(request.AccountId);
        }

        if (!isAdmin && ownerId.Value != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized account ledger access attempt. AccountId: {AccountId}, OwnerId: {OwnerId}, RequestingUserId: {RequestingUserId}",
                request.AccountId,
                ownerId.Value,
                requestingUserId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        var offset = (request.PageNumber - 1) * request.PageSize;
        var typeFilter = request.Type?.ToString();
        var directionFilter = request.Direction?.ToString();

        var orderColumn = string.Equals(request.SortBy, "amount", StringComparison.OrdinalIgnoreCase)
            ? """le."Amount" """.TrimEnd()
            : """le."CreatedAt" """.TrimEnd();
        var orderDir = string.Equals(request.SortDirection, "asc", StringComparison.OrdinalIgnoreCase)
            ? "ASC"
            : "DESC";

        var sql = $"""
            SELECT COUNT(*)::int
            FROM "LedgerEntries" le
            INNER JOIN "Transactions" t ON t."Id" = le."TransactionId"
            WHERE le."AccountId" = @AccountId
              AND (@StartDateUtc::timestamptz IS NULL OR le."CreatedAt" >= @StartDateUtc::timestamptz)
              AND (@EndDateUtc::timestamptz IS NULL OR le."CreatedAt" <= @EndDateUtc::timestamptz)
              AND (@Type::text IS NULL OR t."Type" = @Type::text)
              AND (@Direction::text IS NULL OR le."Direction" = @Direction::text)
              AND (@MinAmount::numeric IS NULL OR le."Amount" >= @MinAmount::numeric)
              AND (@MaxAmount::numeric IS NULL OR le."Amount" <= @MaxAmount::numeric);

            SELECT
                le."Id",
                le."TransactionId",
                t."ReferenceNumber",
                t."Type" AS "TransactionType",
                le."Direction",
                le."Amount",
                CASE
                    WHEN le."Direction" = 'Credit' THEN le."BalanceAfter" - le."Amount"
                    ELSE le."BalanceAfter" + le."Amount"
                END AS "BalanceBefore",
                le."BalanceAfter",
                t."Description",
                le."CreatedAt" AS "CreatedAtUtc"
            FROM "LedgerEntries" le
            INNER JOIN "Transactions" t ON t."Id" = le."TransactionId"
            WHERE le."AccountId" = @AccountId
              AND (@StartDateUtc::timestamptz IS NULL OR le."CreatedAt" >= @StartDateUtc::timestamptz)
              AND (@EndDateUtc::timestamptz IS NULL OR le."CreatedAt" <= @EndDateUtc::timestamptz)
              AND (@Type::text IS NULL OR t."Type" = @Type::text)
              AND (@Direction::text IS NULL OR le."Direction" = @Direction::text)
              AND (@MinAmount::numeric IS NULL OR le."Amount" >= @MinAmount::numeric)
              AND (@MaxAmount::numeric IS NULL OR le."Amount" <= @MaxAmount::numeric)
            ORDER BY {orderColumn} {orderDir}, le."Id" {orderDir}
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        await using var multi = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, new
            {
                request.AccountId,
                request.StartDateUtc,
                request.EndDateUtc,
                Type = typeFilter,
                Direction = directionFilter,
                request.MinAmount,
                request.MaxAmount,
                Offset = offset,
                request.PageSize
            }, cancellationToken: cancellationToken));

        var totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<LedgerEntryDto>()).ToList();

        logger.LogDebug(
            "Account ledger retrieved successfully. AccountId: {AccountId}, TotalCount: {TotalCount}, ReturnedCount: {ReturnedCount}, PageNumber: {PageNumber}",
            request.AccountId,
            totalCount,
            items.Count,
            request.PageNumber);

        return Result.Success(new PagedResultDto<LedgerEntryDto>(
            Items: items,
            TotalCount: totalCount,
            PageNumber: request.PageNumber,
            PageSize: request.PageSize));
    }
}