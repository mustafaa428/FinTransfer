using FinTransfer.Application.Features.Commands.Accounts.CreateAccount;
using FinTransfer.Application.Features.Commands.Accounts.UpdateAccountStatus;
using FinTransfer.Application.Features.Queries.Accounts.GetAccountById;
using FinTransfer.Application.Features.Queries.Accounts.GetAccountLedger;
using FinTransfer.Application.Features.Queries.Accounts.GetCustomerAccounts;
using FinTransfer.Domain.Enums;
using FinTransfer.WebAPI.Controllers.Base;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinTransfer.WebAPI.Controllers;

[Authorize]
[Route("api/[controller]")]
public sealed class AccountsController(IMediator mediator) : BaseApiController
{
    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateAccountCommand command,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        return HandleResult(result);
    }

    [HttpGet("{accountId:guid}")]
    public async Task<IActionResult> GetById(Guid accountId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetAccountByIdQuery(accountId), cancellationToken);
        return HandleResult(result);
    }

    [HttpGet("customer/{customerId:guid}")]
    public async Task<IActionResult> GetByCustomerId(Guid customerId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetCustomerAccountsQuery(customerId), cancellationToken);
        return HandleResult(result);
    }

    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpPatch("{accountId:guid}/status")]
    public async Task<IActionResult> UpdateStatus(
        Guid accountId,
        [FromBody] UpdateAccountStatusCommand command,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(
            command with { AccountId = accountId },
            cancellationToken);

        return HandleResult(result);
    }

    [HttpGet("{accountId:guid}/ledger")]
    public async Task<IActionResult> GetLedger(
        Guid accountId,
        [FromQuery] DateTime? startDateUtc = null,
        [FromQuery] DateTime? endDateUtc = null,
        [FromQuery] TransactionType? type = null,
        [FromQuery] EntryDirection? direction = null,
        [FromQuery] decimal? minAmount = null,
        [FromQuery] decimal? maxAmount = null,
        [FromQuery] string sortBy = "createdAt",
        [FromQuery] string sortDirection = "desc",
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await mediator.Send(
            new GetAccountLedgerQuery(
                AccountId: accountId,
                StartDateUtc: startDateUtc,
                EndDateUtc: endDateUtc,
                Type: type,
                Direction: direction,
                MinAmount: minAmount,
                MaxAmount: maxAmount,
                SortBy: sortBy,
                SortDirection: sortDirection,
                PageNumber: pageNumber,
                PageSize: pageSize),
            cancellationToken);

        return HandleResult(result);
    }
}