using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Commands.Withdraw;

public sealed class WithdrawCommandValidator : BaseValidator<WithdrawCommand>
{
    public override Result Validate(WithdrawCommand request)
    {
        var errors = new List<Error>();

        if (request.AccountId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidAccountId(nameof(request.AccountId)));

        if (request.Amount <= 0)
            errors.Add(ValidationErrors.InvalidAmount);
        else if (decimal.Round(request.Amount, 2) != request.Amount)
            errors.Add(ValidationErrors.AmountPrecisionExceeded);

        if (request.Description is { Length: > 250 })
            errors.Add(ValidationErrors.DescriptionTooLong);

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}