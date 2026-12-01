using FinTransfer.Application.Features.Commands.Deposit;
using FinTransfer.Application.Features.Commands.Transfer;
using FinTransfer.Application.Features.Commands.Withdraw;
using FinTransfer.WebAPI.Controllers.Base;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace FinTransfer.WebAPI.Controllers;

[Route("api/[controller]")]
public sealed class TransactionsController(IMediator mediator) : BaseApiController
{
    public sealed record DepositRequest(Guid AccountId, decimal Amount, string? Description);
    public sealed record WithdrawRequest(Guid AccountId, decimal Amount, string? Description);
    public sealed record TransferRequest(Guid SourceAccountId, Guid TargetAccountId, decimal Amount, string? Description);

    [HttpPost("deposit")]
    public async Task<IActionResult> Deposit([FromBody] DepositRequest request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new DepositCommand(request.AccountId, request.Amount, request.Description), cancellationToken);
        return HandleResult(result);
    }

    [HttpPost("withdraw")]
    public async Task<IActionResult> Withdraw([FromBody] WithdrawRequest request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new WithdrawCommand(request.AccountId, request.Amount, request.Description), cancellationToken);
        return HandleResult(result);
    }

    [HttpPost("transfer")]
    public async Task<IActionResult> Transfer([FromBody] TransferRequest request, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new TransferCommand(request.SourceAccountId, request.TargetAccountId, request.Amount, request.Description), cancellationToken);
        return HandleResult(result);
    }
}