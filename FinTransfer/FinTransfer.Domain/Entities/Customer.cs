using FinTransfer.Domain.Entities.Base;
using System.Security.Principal;

namespace FinTransfer.Domain.Entities;

public class Customer : BaseEntity
{
    public string FullName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string IdentityNumber { get; private set; } = string.Empty;

    private readonly List<Account> _accounts = [];
    public IReadOnlyCollection<Account> Accounts => _accounts.AsReadOnly();

    private Customer() { }

    public Customer(string fullName, string email, string identityNumber)
    {
        FullName = fullName.Trim();
        Email = email.Trim().ToLowerInvariant();
        IdentityNumber = identityNumber.Trim();
    }

    public void Update(string fullName, string email)
    {
        FullName = fullName.Trim();
        Email = email.Trim().ToLowerInvariant();
        MarkUpdated();
    }
}