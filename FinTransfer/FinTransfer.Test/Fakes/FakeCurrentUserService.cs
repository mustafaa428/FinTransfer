using FinTransfer.Application.Services.Abstract;

namespace FinTransfer.Test.Fakes;

public sealed class FakeCurrentUserService : ICurrentUserService
{
    public bool IsAuthenticated { get; set; }
    public Guid? UserId { get; set; }
    public bool IsAdmin { get; set; }

    public static FakeCurrentUserService AuthenticatedCustomer(Guid userId) => new()
    {
        IsAuthenticated = true,
        UserId = userId,
        IsAdmin = false
    };

    public static FakeCurrentUserService AuthenticatedAdmin(Guid userId) => new()
    {
        IsAuthenticated = true,
        UserId = userId,
        IsAdmin = true
    };

    public static FakeCurrentUserService Unauthenticated() => new()
    {
        IsAuthenticated = false,
        UserId = null,
        IsAdmin = false
    };
}