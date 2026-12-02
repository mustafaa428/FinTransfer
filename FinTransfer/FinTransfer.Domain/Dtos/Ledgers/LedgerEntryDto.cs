namespace FinTransfer.Domain.Dtos.Ledger;

public sealed record LedgerEntryDto(
    Guid Id,
    Guid TransactionId,
    string ReferenceNumber,
    string TransactionType,
    string Direction,
    decimal Amount,
    decimal BalanceBefore,
    decimal BalanceAfter,
    string? Description,
    DateTime CreatedAtUtc);