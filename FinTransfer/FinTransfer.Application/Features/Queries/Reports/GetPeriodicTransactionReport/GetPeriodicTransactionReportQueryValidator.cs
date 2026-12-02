using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;

namespace FinTransfer.Application.Features.Queries.Reports.GetPeriodicTransactionReport;

public sealed class GetPeriodicTransactionReportQueryValidator : BaseValidator<GetPeriodicTransactionReportQuery>
{
    public override Result Validate(GetPeriodicTransactionReportQuery request)
    {
        var errors = new List<Error>();

        if (!Enum.IsDefined(request.Period))
            errors.Add(new Error("Validation.InvalidReportPeriod", "Geçersiz rapor periyodu (Daily, Weekly, Monthly).", 400));

        if (request.StartDateUtc.HasValue && request.EndDateUtc.HasValue && request.StartDateUtc > request.EndDateUtc)
            errors.Add(ValidationErrors.InvalidDateRange);

        if (request.Currency.HasValue && !Enum.IsDefined(request.Currency.Value))
            errors.Add(ValidationErrors.InvalidCurrency);

        return errors.Count > 0 ? Failure(errors) : Success();
    }
}