using FinTransfer.Domain.Entities.Base;
using FinTransfer.Domain.Enums;

namespace FinTransfer.Domain.Entities;

public class Transaction : BaseEntity
{
    public string ReferenceNumber { get; private set; } = string.Empty;
    public string? IdempotencyKey { get; private set; }
    public TransactionType Type { get; private set; }
    public TransactionStatus Status { get; private set; }

    public Guid? SourceAccountId { get; private set; }
    public Account? SourceAccount { get; private set; }

    public Guid? TargetAccountId { get; private set; }
    public Account? TargetAccount { get; private set; }

    public decimal Amount { get; private set; }
    public Currency Currency { get; private set; }
    public string? Description { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    private readonly List<LedgerEntry> _ledgerEntries = [];
    public IReadOnlyCollection<LedgerEntry> LedgerEntries => _ledgerEntries.AsReadOnly();

    private Transaction() { }

    public Transaction(
        TransactionType type,
        decimal amount,
        Currency currency,
        Guid? sourceAccountId,
        Guid? targetAccountId,
        string? description,
        string? idempotencyKey = null)
    {
        ReferenceNumber = GenerateReferenceNumber();
        IdempotencyKey = idempotencyKey;
        Type = type;
        Status = TransactionStatus.Pending;
        SourceAccountId = sourceAccountId;
        TargetAccountId = targetAccountId;
        Amount = amount;
        Currency = currency;
        Description = description?.Trim();
    }

    public void MarkCompleted()
    {
        Status = TransactionStatus.Completed;
        CompletedAt = DateTimeOffset.UtcNow;
        MarkUpdated();
    }

    public void MarkFailed(string reason)
    {
        Status = TransactionStatus.Failed;
        FailureReason = reason;
        CompletedAt = DateTimeOffset.UtcNow;
        MarkUpdated();
    }

    public void AddLedgerEntry(LedgerEntry entry) => _ledgerEntries.Add(entry);

    private static string GenerateReferenceNumber()
    {
        var datePart = DateTime.UtcNow.ToString("yyyyMMdd");
        var randomPart = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return $"TRX-{datePart}-{randomPart}";
    }
}