using System.Text.Json.Serialization;

namespace FinTransfer.Core.Results
{
    public class Result<T> : Result
    {
        private readonly T? _value;

        [JsonIgnore]
        public T Value => IsSuccess
            ? _value!
            : throw new InvalidOperationException("Başarısız bir sonucun değeri (Value) okunamaz.");

        [JsonPropertyName("data")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public T? Data => IsSuccess ? _value : default;

        [JsonConstructor]
        protected internal Result(T? value, bool isSuccess, Error? error)
            : base(isSuccess, error)
        {
            _value = value;
        }
        public static Result<T> Success(T value)
            => new(value, true, null);

        public new static Result<T> Failure(Error error)
            => new(default, false, error);

        public static implicit operator Result<T>(T value)
            => Success(value);

        public static implicit operator Result<T>(Error error)
            => Failure(error);
    }
}