using FinTransfer.Domain.Entities.Base;
using FinTransfer.Domain.Enums;

namespace FinTransfer.Domain.Entities;

public class Customer : BaseEntity
{
    public string FullName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string IdentityNumber { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public UserRole Role { get; private set; } = UserRole.Customer;

    private readonly List<Account> _accounts = [];
    public IReadOnlyCollection<Account> Accounts => _accounts.AsReadOnly();

    private Customer() { }

    public Customer(
        string fullName,
        string email,
        string identityNumber,
        string passwordHash,
        UserRole role = UserRole.Customer)
    {
        FullName = fullName.Trim();
        Email = email.Trim().ToLowerInvariant();
        IdentityNumber = identityNumber.Trim();
        PasswordHash = passwordHash;
        Role = role;
    }

    public void Update(string fullName, string email)
    {
        FullName = fullName.Trim();
        Email = email.Trim().ToLowerInvariant();
        MarkUpdated();
    }

    public void UpdatePasswordHash(string newPasswordHash)
    {
        PasswordHash = newPasswordHash;
        MarkUpdated();
    }

    public void ChangeRole(UserRole role)
    {
        Role = role;
        MarkUpdated();
    }
}