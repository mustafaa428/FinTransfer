using FinTransfer.Application.Features.Queries.Accounts.GetAccountById;
using FinTransfer.Application.Features.Queries.Accounts.GetCustomerAccounts;
using FinTransfer.Application.Features.Queries.Transactions.GetAccountLedger;
using FinTransfer.WebAPI.Controllers.Base;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace FinTransfer.WebAPI.Controllers;

[Route("api/[controller]")]
public sealed class AccountsController(IMediator mediator) : BaseApiController
{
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

    [HttpGet("{accountId:guid}/ledger")]
    public async Task<IActionResult> GetLedger(
        Guid accountId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await mediator.Send(new GetAccountLedgerQuery(accountId, page, pageSize), cancellationToken);
        return HandleResult(result);
    }
}