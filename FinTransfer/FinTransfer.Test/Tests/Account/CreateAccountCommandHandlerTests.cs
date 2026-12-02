using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Accounts.CreateAccount;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Accounts;

[Collection("Pg")]
public class CreateAccountCommandHandlerTests
{
    private readonly PostgresFixture _fixture;

    public CreateAccountCommandHandlerTests(PostgresFixture fixture)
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

    [Fact]
    public async Task Handle_ValidCustomerWithCustomAccountName_ShouldCreateActiveZeroBalanceAccount()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Ahmet Yılmaz");
        var handler = new CreateAccountCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<CreateAccountCommandHandler>.Instance);

        var command = new CreateAccountCommand(
            CustomerId: customerId,
            AccountName: "  Birikim Hesabım  ",
            Currency: Currency.TRY);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(customerId, result.Data.CustomerId);
        Assert.Equal("Ahmet Yılmaz", result.Data.CustomerFullName);
        Assert.Equal("Birikim Hesabım", result.Data.AccountName);
        Assert.Equal("TRY", result.Data.Currency);
        Assert.Equal(0m, result.Data.Balance);
        Assert.Equal(nameof(AccountStatus.Active), result.Data.Status);
        Assert.StartsWith("TR", result.Data.AccountNumber);
        Assert.Equal(18, result.Data.AccountNumber.Length);
        Assert.Null(result.Data.UpdatedAt);

        // DB kalıcılık kontrolü
        var dbRow = await conn.QuerySingleAsync<(string AccountName, decimal Balance, string Currency, string Status)>(
            """
            SELECT "AccountName", "Balance", "Currency", "Status"
            FROM "Accounts"
            WHERE "Id" = @Id;
            """,
            new { Id = result.Data.Id });

        Assert.Equal("Birikim Hesabım", dbRow.AccountName);
        Assert.Equal(0m, dbRow.Balance);
        Assert.Equal("TRY", dbRow.Currency);
        Assert.Equal(nameof(AccountStatus.Active), dbRow.Status);
    }

    [Fact]
    public async Task Handle_NullOrWhitespaceAccountName_ShouldAssignDefaultCurrencyAccountName()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Zeynep Kaya");
        var handler = new CreateAccountCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<CreateAccountCommandHandler>.Instance);

        var command = new CreateAccountCommand(
            CustomerId: customerId,
            AccountName: "   ",
            Currency: Currency.USD);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal("USD Hesabı", result.Data.AccountName);
        Assert.Equal("USD", result.Data.Currency);
    }

    [Fact]
    public async Task Handle_AdminCreatesAccountForAnotherCustomer_ShouldSucceed()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var targetCustomerId = await InsertCustomer(conn, "Müşteri");
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);

        var handler = new CreateAccountCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<CreateAccountCommandHandler>.Instance);

        var command = new CreateAccountCommand(
            CustomerId: targetCustomerId,
            AccountName: "Döviz Hesabı",
            Currency: Currency.EUR);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(targetCustomerId, result.Data!.CustomerId);
        Assert.Equal("EUR", result.Data.Currency);
    }

    [Fact]
    public async Task Handle_NonAdminCreatesAccountForAnotherCustomer_ShouldReturnUnauthorizedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var targetCustomerId = await InsertCustomer(conn, "Hedef Müşteri");
        var otherUserId = await InsertCustomer(conn, "Yetkisiz Kullanıcı");

        var handler = new CreateAccountCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<CreateAccountCommandHandler>.Instance);

        var command = new CreateAccountCommand(
            CustomerId: targetCustomerId,
            AccountName: "İzinsiz Hesap",
            Currency: Currency.TRY);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);

        var count = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Accounts";""");
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task Handle_NonExistentCustomer_ShouldReturnCustomerNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var adminId = await InsertCustomer(conn, role: UserRole.Admin);
        var handler = new CreateAccountCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<CreateAccountCommandHandler>.Instance);

        var command = new CreateAccountCommand(
            CustomerId: Guid.CreateVersion7(),
            AccountName: "Test Hesabı",
            Currency: Currency.EUR);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);

        var count = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Accounts";""");
        Assert.Equal(0, count);
    }
}