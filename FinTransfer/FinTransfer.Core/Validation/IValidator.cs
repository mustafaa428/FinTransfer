namespace FinTransfer.Application.Validation
{
    public interface IValidator<T>
    {
        Core.Results.Result Validate(T command);
    }
}
