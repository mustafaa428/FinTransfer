using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Core.Validation;
using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Application.Features.Queries.Accounts.GetCustomerAccounts
{
    public sealed class GetCustomerAccountsQueryValidator : BaseValidator<GetCustomerAccountsQuery>
    {
        public override Result Validate(GetCustomerAccountsQuery request)
        {
            var errors = new List<Error>();
            if (request.CustomerId == Guid.Empty)
                errors.Add(ValidationErrors.InvalidAccountId(nameof(request.CustomerId)));

            return errors.Count > 0 ? Failure(errors) : Success();
        }
    }
}
