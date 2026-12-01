using FinTransfer.Domain.Entities.Base;
using FinTransfer.Domain.Enums;

namespace FinTransfer.Domain.Entities;

public class LedgerEntry : BaseEntity
{
    public Guid TransactionId { get; private set; }
    public Transaction Transaction { get; private set; } = null!;

    public Guid AccountId { get; private set; }
    public Account Account { get; private set; } = null!;

    public LedgerEntryDirection Direction { get; private set; }
    public decimal Amount { get; private set; }
    public decimal BalanceAfter { get; private set; }

    private LedgerEntry() { }

    public LedgerEntry(
        Guid transactionId,
        Guid accountId,
        LedgerEntryDirection direction,
        decimal amount,
        decimal balanceAfter)
    {
        TransactionId = transactionId;
        AccountId = accountId;
        Direction = direction;
        Amount = amount;
        BalanceAfter = balanceAfter;
    }
}