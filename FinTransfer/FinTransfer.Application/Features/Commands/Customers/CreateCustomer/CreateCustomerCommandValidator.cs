using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;
using FinTransfer.Core.Validation.DomainValidation;

namespace FinTransfer.Application.Features.Commands.Customers.CreateCustomer;

public sealed class CreateCustomerCommandValidator : BaseValidator<CreateCustomerCommand>
{
    public override Result Validate(CreateCustomerCommand request)
    {
        var errors = new List<Error>();

        if (string.IsNullOrWhiteSpace(request.FullName))
            errors.Add(ValidationErrors.Required(nameof(request.FullName)));
        else if (request.FullName.Trim().Length is < 2 or > 150)
            errors.Add(ValidationErrors.InvalidFullNameLength);

        if (string.IsNullOrWhiteSpace(request.Email))
            errors.Add(ValidationErrors.Required(nameof(request.Email)));
        else if (request.Email.Trim().Length > 200 || !EmailRegex.IsValid(request.Email))
            errors.Add(ValidationErrors.InvalidEmail);

        if (string.IsNullOrWhiteSpace(request.IdentityNumber))
            errors.Add(ValidationErrors.Required(nameof(request.IdentityNumber)));
        else if (request.IdentityNumber.Trim().Length is < 5 or > 20)
            errors.Add(ValidationErrors.InvalidIdentityNumber);

        if (string.IsNullOrWhiteSpace(request.Password))
            errors.Add(ValidationErrors.Required(nameof(request.Password)));
        else if (request.Password.Length < 8)
            errors.Add(ValidationErrors.PasswordTooShort);

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}