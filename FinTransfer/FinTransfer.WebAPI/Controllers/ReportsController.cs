using FinTransfer.Application.Features.Queries.Reports.GetAccountFinancialSummary;
using FinTransfer.Application.Features.Queries.Reports.GetDailySummaryReports;
using FinTransfer.Application.Features.Queries.Reports.GetPeriodicTransactionReport;
using FinTransfer.Application.Features.Queries.Reports.GetSystemOverview;
using FinTransfer.Domain.Enums;
using FinTransfer.WebAPI.Controllers.Base;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinTransfer.WebAPI.Controllers;

[Authorize]
[Route("api/[controller]")]
public sealed class ReportsController(IMediator mediator) : BaseApiController
{
    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpGet("daily-summary")]
    public async Task<IActionResult> GetDailySummary(
        [FromQuery] DateOnly? startDate = null,
        [FromQuery] DateOnly? endDate = null,
        [FromQuery] Currency? currency = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 30,
        CancellationToken cancellationToken = default)
    {
        var result = await mediator.Send(
            new GetDailySummaryReportsQuery(startDate, endDate, currency, pageNumber, pageSize),
            cancellationToken);

        return HandleResult(result);
    }

    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpGet("system-overview")]
    public async Task<IActionResult> GetSystemOverview(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetSystemOverviewQuery(), cancellationToken);
        return HandleResult(result);
    }

    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpGet("periodic")]
    public async Task<IActionResult> GetPeriodicReport(
        [FromQuery] ReportPeriod period = ReportPeriod.Daily,
        [FromQuery] DateTime? startDateUtc = null,
        [FromQuery] DateTime? endDateUtc = null,
        [FromQuery] Currency? currency = null,
        CancellationToken cancellationToken = default)
    {
        var result = await mediator.Send(
            new GetPeriodicTransactionReportQuery(period, startDateUtc, endDateUtc, currency),
            cancellationToken);

        return HandleResult(result);
    }

    [HttpGet("accounts/{accountId:guid}/summary")]
    public async Task<IActionResult> GetAccountSummary(
        Guid accountId,
        [FromQuery] DateTime? startDateUtc = null,
        [FromQuery] DateTime? endDateUtc = null,
        CancellationToken cancellationToken = default)
    {
        var result = await mediator.Send(
            new GetAccountFinancialSummaryQuery(accountId, startDateUtc, endDateUtc),
            cancellationToken);

        return HandleResult(result);
    }
}