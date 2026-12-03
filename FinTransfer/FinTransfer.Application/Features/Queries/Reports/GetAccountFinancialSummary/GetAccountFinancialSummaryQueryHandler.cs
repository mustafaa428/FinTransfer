using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Reports;
using FinTransfer.Infrastructure.Extensions;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Reports.GetAccountFinancialSummary;

public sealed record GetAccountFinancialSummaryQuery(
    Guid AccountId,
    DateTime? StartDateUtc = null,
    DateTime? EndDateUtc = null) : IRequest<Result<AccountFinancialSummaryDto>>;

public sealed class GetAccountFinancialSummaryQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetAccountFinancialSummaryQueryHandler> logger)
    : IRequestHandler<GetAccountFinancialSummaryQuery, Result<AccountFinancialSummaryDto>>
{
    public async Task<Result<AccountFinancialSummaryDto>> Handle(
        GetAccountFinancialSummaryQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;

        logger.LogDebug(
            "Fetching account financial summary. AccountId: {AccountId}, RequestingUserId: {RequestingUserId}, IsAdmin: {IsAdmin}, StartDateUtc: {StartDateUtc}, EndDateUtc: {EndDateUtc}",
            request.AccountId,
            requestingUserId,
            isAdmin,
            request.StartDateUtc,
            request.EndDateUtc);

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
                "Account financial summary failed because account was not found. AccountId: {AccountId}, RequestingUserId: {RequestingUserId}",
                request.AccountId,
                requestingUserId);

            return AppErrors.AccountNotFound(request.AccountId);
        }

        if (!isAdmin && ownerId.Value != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized account financial summary access attempt. AccountId: {AccountId}, OwnerId: {OwnerId}, RequestingUserId: {RequestingUserId}",
                request.AccountId,
                ownerId.Value,
                requestingUserId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        const string summarySql = """
            SELECT
                a."Id" AS "AccountId",
                a."AccountNumber",
                a."AccountName",
                a."Currency",
                a."Status",
                a."Balance" AS "CurrentBalance",
                COUNT(l."Id")::int AS "TotalEntryCount",
                COUNT(l."Id") FILTER (WHERE l."Direction" = 'Credit')::int AS "CreditCount",
                COALESCE(SUM(l."Amount") FILTER (WHERE l."Direction" = 'Credit'), 0) AS "TotalCreditAmount",
                COUNT(l."Id") FILTER (WHERE l."Direction" = 'Debit')::int AS "DebitCount",
                COALESCE(SUM(l."Amount") FILTER (WHERE l."Direction" = 'Debit'), 0) AS "TotalDebitAmount",
                COALESCE(SUM(l."Amount") FILTER (WHERE l."Direction" = 'Credit'), 0)
                    - COALESCE(SUM(l."Amount") FILTER (WHERE l."Direction" = 'Debit'), 0) AS "NetChangeAmount",
                @StartDateUtc::timestamptz AS "StartDateUtc",
                @EndDateUtc::timestamptz AS "EndDateUtc"
            FROM "Accounts" a
            LEFT JOIN "LedgerEntries" l
                ON l."AccountId" = a."Id"
               AND (@StartDateUtc::timestamptz IS NULL OR l."CreatedAt" >= @StartDateUtc::timestamptz)
               AND (@EndDateUtc::timestamptz IS NULL OR l."CreatedAt" <= @EndDateUtc::timestamptz)
            WHERE a."Id" = @AccountId
            GROUP BY
                a."Id",
                a."AccountNumber",
                a."AccountName",
                a."Currency",
                a."Status",
                a."Balance";
            """;

        var summary = await connection.QueryFirstOrDefaultAsync<AccountFinancialSummaryDto>(
            new CommandDefinition(summarySql, new
            {
                request.AccountId,
                request.StartDateUtc,
                request.EndDateUtc
            }, cancellationToken: cancellationToken));

        if (summary is null)
            return AppErrors.AccountNotFound(request.AccountId);

        logger.LogDebug(
            "Account financial summary retrieved successfully. AccountId: {AccountId}, AccountNumber: {AccountNumber}, Currency: {Currency}, TotalEntryCount: {TotalEntryCount}, TotalCreditAmount: {TotalCreditAmount}, TotalDebitAmount: {TotalDebitAmount}, NetChangeAmount: {NetChangeAmount}",
            summary.AccountId,
            summary.AccountNumber,
            summary.Currency,
            summary.TotalEntryCount,
            summary.TotalCreditAmount,
            summary.TotalDebitAmount,
            summary.NetChangeAmount);

        return Result.Success(summary);
    }
}