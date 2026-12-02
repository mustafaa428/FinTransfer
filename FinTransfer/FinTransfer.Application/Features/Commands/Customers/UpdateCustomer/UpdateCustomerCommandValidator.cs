using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;
using FinTransfer.Core.Validation.DomainValidation;
using System.Text.RegularExpressions;

namespace FinTransfer.Application.Features.Commands.Customers.UpdateCustomer;

public sealed partial class UpdateCustomerCommandValidator : BaseValidator<UpdateCustomerCommand>
{
    public override Result Validate(UpdateCustomerCommand request)
    {
        var errors = new List<Error>();

        if (request.CustomerId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidCustomerId(nameof(request.CustomerId)));

        if (string.IsNullOrWhiteSpace(request.FullName))
            errors.Add(ValidationErrors.Required(nameof(request.FullName)));
        else if (request.FullName.Trim().Length is < 2 or > 150)
            errors.Add(ValidationErrors.InvalidFullNameLength);

        if (string.IsNullOrWhiteSpace(request.Email))
            errors.Add(ValidationErrors.Required(nameof(request.Email)));
        else if (request.Email.Trim().Length > 200 || !EmailRegex.IsValid(request.Email))
            errors.Add(ValidationErrors.InvalidEmail);

        return errors.Count > 0 ? Failure(errors) : Success();
    }

}