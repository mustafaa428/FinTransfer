using System.Text.Json.Serialization;

namespace FinTransfer.Core.Results
{
    public class Result
    {
        public bool IsSuccess { get; }

        [JsonIgnore]
        public bool IsFailure => !IsSuccess;

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Error? Error { get; }

        protected Result(bool isSuccess, Error? error)
        {
            if (isSuccess && error is not null)
                throw new ArgumentException("Başarılı bir sonuç hata (Error) içeremez.", nameof(error));

            if (!isSuccess && error is null)
                throw new ArgumentException("Başarısız bir sonuç hata (Error) içermek zorundadır.", nameof(error));

            IsSuccess = isSuccess;
            Error = error;
        }

        // --- Factory Methods (Non-Generic) ---
        public static Result Success()
            => new(true, null);

        public static Result Failure(Error error)
            => new(false, error);

        // --- Factory Methods (Generic Shorthands) ---
        public static Result<T> Success<T>(T value)
            => Result<T>.Success(value);

        public static Result<T> Failure<T>(Error error)
            => Result<T>.Failure(error);
    }
}