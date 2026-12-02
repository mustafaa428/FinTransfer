namespace FinTransfer.Core.Helpers;

public static class TurkishTextHelper
{
    public static string NormalizeCase(string value) =>
        value
            .Replace('İ', 'i')
            .Replace('I', 'i')
            .Replace('ı', 'i')
            .ToLowerInvariant();
}