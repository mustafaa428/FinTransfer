using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Queries.Transactions.GetTransactionByReference;

public sealed class GetTransactionByReferenceQueryValidator : BaseValidator<GetTransactionByReferenceQuery>
{
    public override Result Validate(GetTransactionByReferenceQuery request)
    {
        if (string.IsNullOrWhiteSpace(request.ReferenceNumber))
            return Failure([ValidationErrors.Required(nameof(request.ReferenceNumber))]);

        return Success();
    }
}