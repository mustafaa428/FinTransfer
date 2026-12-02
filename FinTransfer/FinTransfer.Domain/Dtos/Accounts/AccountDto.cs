namespace FinTransfer.Domain.Dtos.Accounts;

public sealed record AccountDto(
    Guid Id,
    Guid CustomerId,
    string AccountName,
    string CustomerFullName,
    string AccountNumber,
    decimal Balance,
    string Currency,
    string Status,
    DateTime CreatedAt,
    DateTime? UpdatedAt);