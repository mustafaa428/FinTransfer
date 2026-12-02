using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Accounts.GetAccountById;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Accounts;

[Collection("Pg")]
public class GetAccountByIdQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetAccountByIdQueryHandlerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static async Task ResetDatabase(IDbConnection conn)
    {
        await conn.ExecuteAsync("""
            TRUNCATE TABLE "LedgerEntries", "Transactions", "Accounts", "Customers" CASCADE;
            """);
    }

    private static async Task<Guid> InsertCustomer(
        IDbConnection conn,
        string fullName = "Mustafa Arslan",
        string? email = null,
        string? identityNumber = null,
        UserRole role = UserRole.Customer)
    {
        var id = Guid.CreateVersion7();
        email ??= $"user_{id:N}@example.com";
        identityNumber ??= Random.Shared.NextInt64(10000000000, 99999999999).ToString();

        await conn.ExecuteAsync("""
            INSERT INTO "Customers" ("Id", "FullName", "Email", "IdentityNumber", "PasswordHash", "Role", "CreatedAt")
            VALUES (@Id, @FullName, @Email, @IdentityNumber, @PasswordHash, @Role, NOW());
            """, new
        {
            Id = id,
            FullName = fullName,
            Email = email,
            IdentityNumber = identityNumber,
            PasswordHash = "test_hash_placeholder",
            Role = (int)role
        });
        return id;
    }

    private static async Task<Guid> InsertAccount(
        IDbConnection conn,
        Guid customerId,
        string accountNumber = "TR1000000001",
        string accountName = "Vadesiz Hesap",
        decimal balance = 1000m,
        string currency = "TRY",
        AccountStatus status = AccountStatus.Active,
        DateTime? updatedAt = null)
    {
        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO "Accounts" ("Id", "CustomerId", "AccountNumber", "AccountName", "Balance", "Currency", "Status", "CreatedAt", "UpdatedAt")
            VALUES (@Id, @CustomerId, @AccountNumber, @AccountName, @Balance, @Currency, @Status, NOW(), @UpdatedAt);
            """, new
        {
            Id = id,
            CustomerId = customerId,
            AccountNumber = accountNumber,
            AccountName = accountName,
            Balance = balance,
            Currency = currency,
            Status = status.ToString(),
            UpdatedAt = updatedAt
        });
        return id;
    }

    [Fact]
    public async Task Handle_ExistingActiveAccountByOwner_ShouldReturnMappedAccountDto()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var updatedAt = DateTime.UtcNow;
        var customerId = await InsertCustomer(conn, "Ahmet Yılmaz");
        var accountId = await InsertAccount(
            conn,
            customerId,
            accountNumber: "TR1000000001",
            balance: 2450.50m,
            currency: "TRY",
            status: AccountStatus.Active,
            updatedAt: updatedAt);

        var handler = new GetAccountByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetAccountByIdQueryHandler>.Instance);

        var query = new GetAccountByIdQuery(accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(accountId, result.Data.Id);
        Assert.Equal(customerId, result.Data.CustomerId);
        Assert.Equal("Ahmet Yılmaz", result.Data.CustomerFullName);
        Assert.Equal("TR1000000001", result.Data.AccountNumber);
        Assert.Equal(nameof(AccountStatus.Active), result.Data.Status);
        Assert.Equal(2450.50m, result.Data.Balance);
        Assert.Equal("TRY", result.Data.Currency);
        Assert.NotEqual(default, result.Data.CreatedAt);
        Assert.NotNull(result.Data.UpdatedAt);
    }

    [Fact]
    public async Task Handle_ExistingPassiveForeignCurrencyAccount_ShouldReturnAccountDtoWithPassiveStatus()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Zeynep Kaya");
        var accountId = await InsertAccount(
            conn,
            customerId,
            accountNumber: "TR2000000001",
            balance: 750m,
            currency: "USD",
            status: AccountStatus.Passive);

        var handler = new GetAccountByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetAccountByIdQueryHandler>.Instance);

        var query = new GetAccountByIdQuery(accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(accountId, result.Data.Id);
        Assert.Equal("Zeynep Kaya", result.Data.CustomerFullName);
        Assert.Equal("USD", result.Data.Currency);
        Assert.Equal(nameof(AccountStatus.Passive), result.Data.Status);
        Assert.Equal(750m, result.Data.Balance);
        Assert.Null(result.Data.UpdatedAt);
    }

    [Fact]
    public async Task Handle_AdminRequestsAnotherCustomersAccount_ShouldReturnAccountDto()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customer1 = await InsertCustomer(conn, "Müşteri Bir");
        var customer2 = await InsertCustomer(conn, "Müşteri İki");
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);

        await InsertAccount(conn, customer1, "TR1000000001", balance: 100m);
        var targetAccountId = await InsertAccount(conn, customer2, "TR1000000002", balance: 999m);

        var handler = new GetAccountByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetAccountByIdQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetAccountByIdQuery(targetAccountId), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(targetAccountId, result.Data!.Id);
        Assert.Equal("Müşteri İki", result.Data.CustomerFullName);
        Assert.Equal(999m, result.Data.Balance);
    }

    [Fact]
    public async Task Handle_NonOwnerWithoutAdminRole_ShouldReturnUnauthorizedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var ownerId = await InsertCustomer(conn, "Hesap Sahibi");
        var otherUserId = await InsertCustomer(conn, "Yetkisiz Kullanıcı");
        var accountId = await InsertAccount(conn, ownerId, "TR1000000001", balance: 500m);

        var handler = new GetAccountByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<GetAccountByIdQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetAccountByIdQuery(accountId), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }

    [Fact]
    public async Task Handle_NonExistentAccountId_ShouldReturnAccountNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var adminId = await InsertCustomer(conn, role: UserRole.Admin);
        var handler = new GetAccountByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetAccountByIdQueryHandler>.Instance);

        var query = new GetAccountByIdQuery(Guid.CreateVersion7());

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }
}