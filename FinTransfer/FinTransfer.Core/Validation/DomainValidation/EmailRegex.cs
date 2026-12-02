using System.Text.RegularExpressions;

namespace FinTransfer.Core.Validation.DomainValidation;

public static partial class EmailRegex
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    public static partial Regex Pattern();

    public static bool IsValid(string? email) =>
        !string.IsNullOrWhiteSpace(email) && Pattern().IsMatch(email.Trim());
}