using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Reports;
using FinTransfer.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Reports.GetPeriodicTransactionReport;

public sealed record GetPeriodicTransactionReportQuery(
    ReportPeriod Period = ReportPeriod.Daily,
    DateTime? StartDateUtc = null,
    DateTime? EndDateUtc = null,
    Currency? Currency = null) : IRequest<Result<PeriodicTransactionReportDto>>;

public sealed class GetPeriodicTransactionReportQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetPeriodicTransactionReportQueryHandler> logger)
    : IRequestHandler<GetPeriodicTransactionReportQuery, Result<PeriodicTransactionReportDto>>
{
    public async Task<Result<PeriodicTransactionReportDto>> Handle(
        GetPeriodicTransactionReportQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || !currentUser.IsAdmin)
            return AppErrors.UnauthorizedAccountAccess();

        var now = DateTime.UtcNow;
        var endDate = request.EndDateUtc ?? now;
        var startDate = request.StartDateUtc ?? request.Period switch
        {
            ReportPeriod.Daily => endDate.AddDays(-30),
            ReportPeriod.Weekly => endDate.AddDays(-84),
            ReportPeriod.Monthly => endDate.AddMonths(-12),
            _ => endDate.AddDays(-30)
        };

        var truncUnit = request.Period switch
        {
            ReportPeriod.Daily => "day",
            ReportPeriod.Weekly => "week",
            ReportPeriod.Monthly => "month",
            _ => "day"
        };

        var currencyFilter = request.Currency?.ToString();

        logger.LogDebug(
            "Fetching periodic transaction report. Period: {Period}, StartDateUtc: {StartDateUtc}, EndDateUtc: {EndDateUtc}, Currency: {Currency}",
            request.Period,
            startDate,
            endDate,
            currencyFilter);

        var sql = $"""
            SELECT
                DATE_TRUNC('{truncUnit}', "CreatedAt") AS "PeriodStartUtc",
                "Currency",
                COUNT(*)::int AS "TotalTransactionCount",
                COUNT(*) FILTER (WHERE "Status" = 'Completed')::int AS "CompletedCount",
                COUNT(*) FILTER (WHERE "Status" = 'Failed')::int AS "FailedCount",
                COUNT(*) FILTER (WHERE "Status" = 'Pending')::int AS "PendingCount",
                COALESCE(SUM("Amount") FILTER (WHERE "Status" = 'Completed' AND "Type" = 'Deposit'), 0) AS "TotalInflowAmount",
                COALESCE(SUM("Amount") FILTER (WHERE "Status" = 'Completed' AND "Type" = 'Withdrawal'), 0) AS "TotalOutflowAmount",
                COALESCE(SUM("Amount") FILTER (WHERE "Status" = 'Completed' AND "Type" = 'Transfer'), 0) AS "TotalTransferAmount"
            FROM "Transactions"
            WHERE "CreatedAt" >= @StartDate
              AND "CreatedAt" <= @EndDate
              AND (@Currency::text IS NULL OR "Currency" = @Currency::text)
            GROUP BY DATE_TRUNC('{truncUnit}', "CreatedAt"), "Currency"
            ORDER BY "PeriodStartUtc" DESC, "Currency" ASC;
            """;

        var buckets = (await connection.QueryAsync<PeriodicReportBucketDto>(
            new CommandDefinition(sql, new
            {
                StartDate = startDate,
                EndDate = endDate,
                Currency = currencyFilter
            }, cancellationToken: cancellationToken))).ToList();

        logger.LogDebug(
            "Periodic transaction report retrieved successfully. Period: {Period}, BucketCount: {BucketCount}, StartDateUtc: {StartDateUtc}, EndDateUtc: {EndDateUtc}",
            request.Period,
            buckets.Count,
            startDate,
            endDate);

        return Result.Success(new PeriodicTransactionReportDto(
            Period: request.Period.ToString(),
            StartDateUtc: startDate,
            EndDateUtc: endDate,
            Buckets: buckets));
    }
}