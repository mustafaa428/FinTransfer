using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Commands.Accounts.UpdateAccountStatus;

public sealed class UpdateAccountStatusCommandValidator : BaseValidator<UpdateAccountStatusCommand>
{
    public override Result Validate(UpdateAccountStatusCommand request)
    {
        var errors = new List<Error>();

        if (request.AccountId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidAccountId(nameof(request.AccountId)));

        if (!Enum.IsDefined(request.Status))
            errors.Add(ValidationErrors.InvalidAccountStatus);

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}