using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Queries.Transactions.GetTransactionById;

public sealed class GetTransactionByIdQueryValidator : BaseValidator<GetTransactionByIdQuery>
{
    public override Result Validate(GetTransactionByIdQuery request)
    {
        if (request.TransactionId == Guid.Empty)
            return Failure([new Error("Validation.InvalidTransactionId", "Geçersiz işlem kimliği.", 400)]);

        return Success();
    }
}