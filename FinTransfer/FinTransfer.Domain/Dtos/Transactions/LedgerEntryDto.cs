namespace FinTransfer.Domain.Dtos.Transactions;

public sealed record LedgerEntryDto(
    Guid LedgerEntryId,
    Guid TransactionId,
    string ReferenceNumber,
    string TransactionType,
    string Direction,
    decimal Amount,
    decimal BalanceBefore,
    decimal BalanceAfter,
    string? CounterpartyAccountNumber,
    string? Description,
    DateTime CreatedAtUtc);