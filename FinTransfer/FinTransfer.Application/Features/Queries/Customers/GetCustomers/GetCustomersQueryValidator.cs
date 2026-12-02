using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Queries.Customers.GetCustomers;

public sealed class GetCustomersQueryValidator : BaseValidator<GetCustomersQuery>
{
    public override Result Validate(GetCustomersQuery request)
    {
        if (request.PageNumber < 1 || request.PageSize is < 1 or > 100)
            return Failure([ValidationErrors.InvalidPagination]);

        return Success();
    }
}