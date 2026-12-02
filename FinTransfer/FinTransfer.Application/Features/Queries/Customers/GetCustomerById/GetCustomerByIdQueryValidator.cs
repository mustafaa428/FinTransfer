using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Queries.Customers.GetCustomerById;

public sealed class GetCustomerByIdQueryValidator : BaseValidator<GetCustomerByIdQuery>
{
    public override Result Validate(GetCustomerByIdQuery request)
    {
        if (request.CustomerId == Guid.Empty)
            return Failure([ValidationErrors.InvalidCustomerId(nameof(request.CustomerId))]);

        return Success();
    }
}