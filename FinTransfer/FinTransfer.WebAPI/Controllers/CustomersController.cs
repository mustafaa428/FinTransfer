using FinTransfer.Application.Features.Commands.Customers.CreateCustomer;
using FinTransfer.Application.Features.Commands.Customers.UpdateCustomer;
using FinTransfer.Application.Features.Queries.Customers.GetCustomerById;
using FinTransfer.Application.Features.Queries.Customers.GetCustomers;
using FinTransfer.Domain.Enums;
using FinTransfer.WebAPI.Controllers.Base;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinTransfer.WebAPI.Controllers;

[Route("api/[controller]")]
public sealed class CustomersController(IMediator mediator) : BaseApiController
{
    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateCustomerCommand command,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(command, cancellationToken);
        return HandleResult(result);
    }

    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? search,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await mediator.Send(new GetCustomersQuery(search, pageNumber, pageSize), cancellationToken);
        return HandleResult(result);
    }

    [Authorize]
    [HttpGet("{customerId:guid}")]
    public async Task<IActionResult> GetById(Guid customerId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetCustomerByIdQuery(customerId), cancellationToken);
        return HandleResult(result);
    }

    [Authorize]
    [HttpPut("{customerId:guid}")]
    public async Task<IActionResult> Update(
        Guid customerId,
        [FromBody] UpdateCustomerCommand command,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(
            command with { CustomerId = customerId },
            cancellationToken);

        return HandleResult(result);
    }
}