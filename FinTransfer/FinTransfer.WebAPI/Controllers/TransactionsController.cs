using FinTransfer.Application.Features.Commands.Deposit;
using FinTransfer.Application.Features.Commands.Transfer;
using FinTransfer.Application.Features.Commands.Withdraw;
using FinTransfer.Application.Features.Queries.Transactions.GetTransactionById;
using FinTransfer.Application.Features.Queries.Transactions.GetTransactionByReference;
using FinTransfer.WebAPI.Controllers.Base;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinTransfer.WebAPI.Controllers;

[Authorize]
[Route("api/[controller]")]
public sealed class TransactionsController(IMediator mediator) : BaseApiController
{
    [HttpPost("deposit")]
    public async Task<IActionResult> Deposit([FromBody] DepositCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        return HandleResult(result);
    }

    [HttpPost("withdraw")]
    public async Task<IActionResult> Withdraw([FromBody] WithdrawCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        return HandleResult(result);
    }

    [HttpPost("transfer")]
    public async Task<IActionResult> Transfer([FromBody] TransferCommand command, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        return HandleResult(result);
    }

    [HttpGet("{transactionId:guid}")]
    public async Task<IActionResult> GetById(Guid transactionId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetTransactionByIdQuery(transactionId), cancellationToken);
        return HandleResult(result);
    }

    [HttpGet("reference/{referenceNumber}")]
    public async Task<IActionResult> GetByReference(string referenceNumber, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetTransactionByReferenceQuery(referenceNumber), cancellationToken);
        return HandleResult(result);
    }
}