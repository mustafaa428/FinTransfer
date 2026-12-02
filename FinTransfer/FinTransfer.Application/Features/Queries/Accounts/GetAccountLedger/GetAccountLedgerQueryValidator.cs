using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Queries.Accounts.GetAccountLedger;

public sealed class GetAccountLedgerQueryValidator : BaseValidator<GetAccountLedgerQuery>
{
    public override Result Validate(GetAccountLedgerQuery request)
    {
        var errors = new List<Error>();

        if (request.AccountId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidAccountId(nameof(request.AccountId)));

        if (request.PageNumber < 1 || request.PageSize is < 1 or > 100)
            errors.Add(ValidationErrors.InvalidPagination);

        if (request.StartDateUtc.HasValue && request.EndDateUtc.HasValue && request.StartDateUtc > request.EndDateUtc)
            errors.Add(ValidationErrors.InvalidDateRange);

        if (request.MinAmount.HasValue && request.MinAmount < 0)
            errors.Add(ValidationErrors.InvalidAmount);

        if (request.MaxAmount.HasValue && request.MaxAmount < 0)
            errors.Add(ValidationErrors.InvalidAmount);

        if (request.MinAmount.HasValue && request.MaxAmount.HasValue && request.MinAmount > request.MaxAmount)
            errors.Add(ValidationErrors.InvalidAmountRange);

        if (request.Type.HasValue && !Enum.IsDefined(request.Type.Value))
            errors.Add(new Error("Validation.InvalidTransactionType", "Geçersiz işlem tipi.", 400));

        if (request.Direction.HasValue && !Enum.IsDefined(request.Direction.Value))
            errors.Add(new Error("Validation.InvalidEntryDirection", "Geçersiz hareket yönü.", 400));

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}