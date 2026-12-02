using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Reports;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Reports.GetSystemOverview;

public sealed record GetSystemOverviewQuery : IRequest<Result<SystemOverviewDto>>;

public sealed class GetSystemOverviewQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetSystemOverviewQueryHandler> logger)
    : IRequestHandler<GetSystemOverviewQuery, Result<SystemOverviewDto>>
{
    public async Task<Result<SystemOverviewDto>> Handle(
        GetSystemOverviewQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || !currentUser.IsAdmin)
            return AppErrors.UnauthorizedAccountAccess();

        logger.LogDebug("Fetching system overview report.");

        const string sql = """
            SELECT COUNT(*)::int FROM "Customers";

            WITH account_stats AS (
                SELECT
                    "Currency",
                    COUNT(*) FILTER (WHERE "Status" = 'Active')::int AS "ActiveAccountCount",
                    COUNT(*) FILTER (WHERE "Status" = 'Passive')::int AS "PassiveAccountCount",
                    COALESCE(SUM("Balance"), 0) AS "TotalSystemBalance"
                FROM "Accounts"
                GROUP BY "Currency"
            ),
            tx_stats AS (
                SELECT
                    "Currency",
                    COUNT(*)::int AS "CompletedTransactionCount",
                    COALESCE(SUM("Amount"), 0) AS "TotalTransactionVolume"
                FROM "Transactions"
                WHERE "Status" = 'Completed'
                GROUP BY "Currency"
            )
            SELECT
                a."Currency",
                a."ActiveAccountCount",
                a."PassiveAccountCount",
                a."TotalSystemBalance",
                COALESCE(t."CompletedTransactionCount", 0)::int AS "CompletedTransactionCount",
                COALESCE(t."TotalTransactionVolume", 0) AS "TotalTransactionVolume"
            FROM account_stats a
            LEFT JOIN tx_stats t ON t."Currency" = a."Currency"
            ORDER BY a."Currency";
            """;

        await using var multi = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        var totalCustomers = await multi.ReadSingleAsync<int>();
        var currencies = (await multi.ReadAsync<CurrencyOverviewDto>()).ToList();

        logger.LogDebug(
            "System overview report retrieved successfully. TotalCustomers: {TotalCustomers}, CurrencyGroupCount: {CurrencyGroupCount}",
            totalCustomers,
            currencies.Count);

        return Result.Success(new SystemOverviewDto(
            TotalCustomers: totalCustomers,
            Currencies: currencies,
            GeneratedAtUtc: DateTime.UtcNow));
    }
}