namespace FinTransfer.Core.Results
{
    public record Error(
        string Code,
        string Message,
        int StatusCode);
}