using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Accounts.GetCustomerAccounts;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Accounts;

[Collection("Pg")]
public class GetCustomerAccountsQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetCustomerAccountsQueryHandlerTests(PostgresFixture fixture)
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
        DateTime? createdAt = null)
    {
        var id = Guid.CreateVersion7();
        createdAt ??= DateTime.UtcNow;

        await conn.ExecuteAsync("""
            INSERT INTO "Accounts" ("Id", "CustomerId", "AccountNumber", "AccountName", "Balance", "Currency", "Status", "CreatedAt")
            VALUES (@Id, @CustomerId, @AccountNumber, @AccountName, @Balance, @Currency, @Status, @CreatedAt);
            """, new
        {
            Id = id,
            CustomerId = customerId,
            AccountNumber = accountNumber,
            AccountName = accountName,
            Balance = balance,
            Currency = currency,
            Status = status.ToString(),
            CreatedAt = createdAt
        });
        return id;
    }

    [Fact]
    public async Task Handle_OwnerWithMultipleAccounts_ShouldReturnAllAccountsOrderedByCreatedAtAsc()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Ahmet Yılmaz");
        var baseTime = DateTime.UtcNow.AddHours(-3);

        var firstAccountId = await InsertAccount(
            conn,
            customerId,
            accountNumber: "TR1000000001",
            balance: 5000m,
            currency: "TRY",
            status: AccountStatus.Active,
            createdAt: baseTime);

        var secondAccountId = await InsertAccount(
            conn,
            customerId,
            accountNumber: "TR1000000002",
            balance: 1200m,
            currency: "USD",
            status: AccountStatus.Active,
            createdAt: baseTime.AddHours(1));

        var thirdAccountId = await InsertAccount(
            conn,
            customerId,
            accountNumber: "TR1000000003",
            balance: 300m,
            currency: "EUR",
            status: AccountStatus.Passive,
            createdAt: baseTime.AddHours(2));

        var handler = new GetCustomerAccountsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetCustomerAccountsQueryHandler>.Instance);

        var query = new GetCustomerAccountsQuery(customerId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(3, result.Data.Count);

        Assert.Equal(firstAccountId, result.Data[0].Id);
        Assert.Equal("TR1000000001", result.Data[0].AccountNumber);
        Assert.Equal("TRY", result.Data[0].Currency);
        Assert.Equal(5000m, result.Data[0].Balance);
        Assert.Equal("Ahmet Yılmaz", result.Data[0].CustomerFullName);

        Assert.Equal(secondAccountId, result.Data[1].Id);
        Assert.Equal("TR1000000002", result.Data[1].AccountNumber);
        Assert.Equal("USD", result.Data[1].Currency);
        Assert.Equal(1200m, result.Data[1].Balance);

        Assert.Equal(thirdAccountId, result.Data[2].Id);
        Assert.Equal("TR1000000003", result.Data[2].AccountNumber);
        Assert.Equal("EUR", result.Data[2].Currency);
        Assert.Equal(300m, result.Data[2].Balance);
    }

    [Fact]
    public async Task Handle_AdminRequestsAnotherCustomersAccounts_ShouldReturnOnlyTargetCustomersAccounts()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customer1 = await InsertCustomer(conn, "Ahmet Yılmaz");
        var customer2 = await InsertCustomer(conn, "Zeynep Kaya");
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);

        var customer1Account1 = await InsertAccount(conn, customer1, "TR1000000001", balance: 1000m);
        var customer1Account2 = await InsertAccount(conn, customer1, "TR1000000002", balance: 2000m);
        await InsertAccount(conn, customer2, "TR2000000001", balance: 9999m);

        var handler = new GetCustomerAccountsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetCustomerAccountsQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetCustomerAccountsQuery(customer1), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Data!.Count);
        Assert.All(result.Data, a =>
        {
            Assert.Equal(customer1, a.CustomerId);
            Assert.Equal("Ahmet Yılmaz", a.CustomerFullName);
        });
        Assert.Contains(result.Data, a => a.Id == customer1Account1);
        Assert.Contains(result.Data, a => a.Id == customer1Account2);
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
        await InsertAccount(conn, ownerId, "TR1000000001", balance: 500m);

        var handler = new GetCustomerAccountsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<GetCustomerAccountsQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetCustomerAccountsQuery(ownerId), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }

    [Fact]
    public async Task Handle_CustomerWithNoAccounts_ShouldReturnEmptyList()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Hesapsız Müşteri");
        var handler = new GetCustomerAccountsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetCustomerAccountsQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetCustomerAccountsQuery(customerId), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Empty(result.Data);
    }

    [Fact]
    public async Task Handle_NonExistentCustomerIdByAdmin_ShouldReturnCustomerNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var adminId = await InsertCustomer(conn, role: UserRole.Admin);
        var handler = new GetCustomerAccountsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetCustomerAccountsQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetCustomerAccountsQuery(Guid.CreateVersion7()), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }
}