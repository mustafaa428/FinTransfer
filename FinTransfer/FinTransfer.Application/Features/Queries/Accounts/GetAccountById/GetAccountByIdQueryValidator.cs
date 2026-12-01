using FinTransfer.Application.Errors;
using FinTransfer.Application.Features.Queries.Accounts.GetAccountById;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

public sealed class GetAccountByIdQueryValidator : BaseValidator<GetAccountByIdQuery>
{
    public override Result Validate(GetAccountByIdQuery request)
    {
        var errors = new List<Error>();
        if (request.AccountId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidAccountId(nameof(request.AccountId)));

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}