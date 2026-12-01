using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;
using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Application.Features.Queries.Transactions.GetAccountLedger
{
    public sealed class GetAccountLedgerQueryValidator : BaseValidator<GetAccountLedgerQuery>
    {
        public override Result Validate(GetAccountLedgerQuery request)
        {
            var errors = new List<Error>();

            if (request.AccountId == Guid.Empty)
                errors.Add(ValidationErrors.InvalidAccountId(nameof(request.AccountId)));

            if (request.Page < 1 || request.PageSize is < 1 or > 100)
                errors.Add(ValidationErrors.InvalidPagination);

            return errors.Count > 0 ? Failure(errors) : Success();
        }
    }

}
