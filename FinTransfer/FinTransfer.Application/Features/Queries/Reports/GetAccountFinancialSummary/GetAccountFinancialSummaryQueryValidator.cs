using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Queries.Reports.GetAccountFinancialSummary;

public sealed class GetAccountFinancialSummaryQueryValidator : BaseValidator<GetAccountFinancialSummaryQuery>
{
    public override Result Validate(GetAccountFinancialSummaryQuery request)
    {
        var errors = new List<Error>();

        if (request.AccountId == Guid.Empty)
            errors.Add(ValidationErrors.InvalidAccountId(nameof(request.AccountId)));

        if (request.StartDateUtc.HasValue && request.EndDateUtc.HasValue && request.StartDateUtc > request.EndDateUtc)
            errors.Add(ValidationErrors.InvalidDateRange);

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}