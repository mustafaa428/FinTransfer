using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Commands.Auth.Login;

public sealed class LoginCommandValidator : BaseValidator<LoginCommand>
{
    public override Result Validate(LoginCommand request)
    {
        var errors = new List<Error>();

        if (string.IsNullOrWhiteSpace(request.Email))
            errors.Add(ValidationErrors.Required(nameof(request.Email)));

        if (string.IsNullOrWhiteSpace(request.Password))
            errors.Add(ValidationErrors.Required(nameof(request.Password)));

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}