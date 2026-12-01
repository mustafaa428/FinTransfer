using FinTransfer.Application.Validation;
using FinTransfer.Core.Results;

namespace FinTransfer.Core.Validation
{
    public abstract class BaseValidator<T> : IValidator<T>
    {
        public abstract Result Validate(T entity);

        protected Result Success() => Result.Success();

        protected Result Failure(string code, string message, int statusCode = 400)
            => Result.Failure(new Error(code, message, statusCode));

        protected Result Failure(List<Error> errors)
        {
            var combinedMessage = string.Join(" | ", errors.Select(e => e.Message));

            var combinedCode = errors.FirstOrDefault()?.Code ?? "ValidationError";

            return Result.Failure(new Error(combinedCode, combinedMessage, 400));
        }
    }
}