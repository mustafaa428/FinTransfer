using FinTransfer.Domain.Entities.Base;
using FinTransfer.Domain.Enums;

namespace FinTransfer.Domain.Entities;

public class Account : BaseEntity
{
    public Guid CustomerId { get; private set; }
    public Customer Customer { get; private set; } = null!;

    public string AccountNumber { get; private set; } = string.Empty;
    public string AccountName { get; private set; } = string.Empty;
    public Currency Currency { get; private set; }
    public decimal Balance { get; private set; }
    public AccountStatus Status { get; private set; }

    private Account() { }

    public Account(Guid customerId, string accountNumber, string accountName, Currency currency)
    {
        CustomerId = customerId;
        AccountNumber = accountNumber.Trim().ToUpperInvariant();
        AccountName = string.IsNullOrWhiteSpace(accountName) ? $"{currency} Hesabı" : accountName.Trim();
        Currency = currency;
        Balance = 0m;
        Status = AccountStatus.Active;
    }

    public void Activate()
    {
        Status = AccountStatus.Active;
        MarkUpdated();
    }

    public void Deactivate()
    {
        Status = AccountStatus.Passive;
        MarkUpdated();
    }

    public void Deposit(decimal amount)
    {
        Balance += amount;
        MarkUpdated();
    }

    public void Withdraw(decimal amount)
    {
        Balance -= amount;
        MarkUpdated();
    }
}