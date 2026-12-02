using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Commands.Accounts.CreateAccount;

public sealed class CreateAccountCommandValidator : BaseValidator<CreateAccountCommand>
{
    public override Result Validate(CreateAccountCommand request)
    {
        var errors = new List<Error>();

        if (request.CustomerId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidCustomerId(nameof(request.CustomerId)));

        if (!Enum.IsDefined(request.Currency))
            errors.Add(ValidationErrors.InvalidCurrency);

        if (request.AccountName is { Length: > 100 })
            errors.Add(ValidationErrors.AccountNameTooLong);

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}