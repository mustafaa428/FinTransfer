using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Commands.Transfer;

public sealed class TransferCommandValidator : BaseValidator<TransferCommand>
{
    public override Result Validate(TransferCommand request)
    {
        var errors = new List<Error>();

        if (request.SourceAccountId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidAccountId(nameof(request.SourceAccountId)));

        if (request.TargetAccountId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidAccountId(nameof(request.TargetAccountId)));

        if (request.SourceAccountId != Guid.Empty && request.SourceAccountId == request.TargetAccountId)
            errors.Add(ValidationErrors.SameAccountTransfer);

        if (request.Amount <= 0)
            errors.Add(ValidationErrors.InvalidAmount);
        else if (decimal.Round(request.Amount, 2) != request.Amount)
            errors.Add(ValidationErrors.AmountPrecisionExceeded);

        if (request.Description is { Length: > 250 })
            errors.Add(ValidationErrors.DescriptionTooLong);

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}