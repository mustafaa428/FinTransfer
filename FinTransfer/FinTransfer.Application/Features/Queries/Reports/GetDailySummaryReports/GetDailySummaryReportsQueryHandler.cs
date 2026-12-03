using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Common;
using FinTransfer.Domain.Dtos.Reports;
using FinTransfer.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Reports.GetDailySummaryReports;

public sealed record GetDailySummaryReportsQuery(
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    Currency? Currency = null,
    int PageNumber = 1,
    int PageSize = 30) : IRequest<Result<PagedResultDto<DailySummaryReportDto>>>;

public sealed class GetDailySummaryReportsQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetDailySummaryReportsQueryHandler> logger)
    : IRequestHandler<GetDailySummaryReportsQuery, Result<PagedResultDto<DailySummaryReportDto>>>
{
    public async Task<Result<PagedResultDto<DailySummaryReportDto>>> Handle(
        GetDailySummaryReportsQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || !currentUser.IsAdmin)
            return AppErrors.UnauthorizedAccountAccess();

        var offset = (request.PageNumber - 1) * request.PageSize;
        var currencyFilter = request.Currency?.ToString();
        var startDateParam = request.StartDate?.ToDateTime(TimeOnly.MinValue);
        var endDateParam = request.EndDate?.ToDateTime(TimeOnly.MinValue);

        logger.LogDebug(
            "Fetching daily summary reports. StartDate: {StartDate}, EndDate: {EndDate}, Currency: {Currency}, PageNumber: {PageNumber}, PageSize: {PageSize}",
            request.StartDate,
            request.EndDate,
            currencyFilter,
            request.PageNumber,
            request.PageSize);

        const string sql = """
            SELECT COUNT(*)::int
            FROM "DailySummaryReports"
            WHERE (@StartDate::date IS NULL OR "ReportDate" >= @StartDate::date)
              AND (@EndDate::date IS NULL OR "ReportDate" <= @EndDate::date)
              AND (@Currency::text IS NULL OR "Currency" = @Currency::text);

            SELECT
                "Id",
                "ReportDate",
                "Currency",
                "TotalTransactionCount",
                "TotalDepositAmount",
                "TotalWithdrawalAmount",
                "TotalTransferAmount",
                "PeriodStartUtc",
                "PeriodEndUtc",
                "IsEmailSent",
                "CreatedAt" AS "CreatedAtUtc"
            FROM "DailySummaryReports"
            WHERE (@StartDate::date IS NULL OR "ReportDate" >= @StartDate::date)
              AND (@EndDate::date IS NULL OR "ReportDate" <= @EndDate::date)
              AND (@Currency::text IS NULL OR "Currency" = @Currency::text)
            ORDER BY "ReportDate" DESC, "Currency" ASC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        await using var multi = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, new
            {
                StartDate = startDateParam,
                EndDate = endDateParam,
                Currency = currencyFilter,
                Offset = offset,
                request.PageSize
            }, cancellationToken: cancellationToken));

        var totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<DailySummaryReportDto>()).ToList();

        logger.LogDebug(
            "Daily summary reports retrieved successfully. TotalCount: {TotalCount}, ReturnedCount: {ReturnedCount}, PageNumber: {PageNumber}",
            totalCount,
            items.Count,
            request.PageNumber);

        return Result.Success(new PagedResultDto<DailySummaryReportDto>(
            Items: items,
            TotalCount: totalCount,
            PageNumber: request.PageNumber,
            PageSize: request.PageSize));
    }
}