using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;
using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Application.Features.Queries.Reports.GetDailySummaryReports
{
    public sealed class GetDailySummaryReportsQueryValidator : BaseValidator<GetDailySummaryReportsQuery>
    {
        public override Result Validate(GetDailySummaryReportsQuery request)
        {
            var errors = new List<Error>();

            if (request.PageNumber < 1 || request.PageSize is < 1 or > 100)
                errors.Add(ValidationErrors.InvalidPagination);

            if (request.StartDate.HasValue && request.EndDate.HasValue && request.StartDate > request.EndDate)
                errors.Add(ValidationErrors.InvalidDateRange);

            if (request.Currency.HasValue && !Enum.IsDefined(request.Currency.Value))
                errors.Add(ValidationErrors.InvalidCurrency);

            return errors.Count > 0 ? Failure(errors) : Success();
        }
    }
}
