using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Accounts.UpdateAccountStatus;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Accounts;

[Collection("Pg")]
public class UpdateAccountStatusCommandHandlerTests
{
    private readonly PostgresFixture _fixture;

    public UpdateAccountStatusCommandHandlerTests(PostgresFixture fixture)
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
        decimal balance = 0m,
        string currency = "TRY",
        AccountStatus status = AccountStatus.Active,
        DateTime? updatedAt = null)
    {
        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO "Accounts" ("Id", "CustomerId", "AccountNumber", "AccountName", "Balance", "Currency", "Status", "CreatedAt", "UpdatedAt")
            VALUES (@Id, @CustomerId, @AccountNumber, 'Vadesiz Hesap', @Balance, @Currency, @Status, NOW(), @UpdatedAt);
            """, new
        {
            Id = id,
            CustomerId = customerId,
            AccountNumber = accountNumber,
            Balance = balance,
            Currency = currency,
            Status = status.ToString(),
            UpdatedAt = updatedAt
        });
        return id;
    }

    [Fact]
    public async Task Handle_ZeroBalanceActiveAccountByAdmin_ShouldDeactivateAccountAndSetUpdatedAt()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Ahmet Yılmaz");
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);
        var accountId = await InsertAccount(conn, customerId, balance: 0m, status: AccountStatus.Active);

        var handler = new UpdateAccountStatusCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<UpdateAccountStatusCommandHandler>.Instance);

        var command = new UpdateAccountStatusCommand(accountId, AccountStatus.Passive);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(accountId, result.Data.Id);
        Assert.Equal(nameof(AccountStatus.Passive), result.Data.Status);
        Assert.NotNull(result.Data.UpdatedAt);

        var dbStatus = await conn.ExecuteScalarAsync<string>(
            """SELECT "Status" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = accountId });
        Assert.Equal(nameof(AccountStatus.Passive), dbStatus);
    }

    [Fact]
    public async Task Handle_PassiveAccountByAdmin_ShouldActivateAccount()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Zeynep Kaya");
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);
        var accountId = await InsertAccount(conn, customerId, balance: 0m, status: AccountStatus.Passive);

        var handler = new UpdateAccountStatusCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<UpdateAccountStatusCommandHandler>.Instance);

        var command = new UpdateAccountStatusCommand(accountId, AccountStatus.Active);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(nameof(AccountStatus.Active), result.Data!.Status);
        Assert.NotNull(result.Data.UpdatedAt);
    }

    [Fact]
    public async Task Handle_OwnerWithoutAdminRole_ShouldReturnUnauthorizedErrorAndKeepOriginalStatus()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var ownerId = await InsertCustomer(conn, "Hesap Sahibi");
        var accountId = await InsertAccount(conn, ownerId, balance: 0m, status: AccountStatus.Active);

        var handler = new UpdateAccountStatusCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(ownerId),
            NullLogger<UpdateAccountStatusCommandHandler>.Instance);

        var command = new UpdateAccountStatusCommand(accountId, AccountStatus.Passive);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);

        var dbStatus = await conn.ExecuteScalarAsync<string>(
            """SELECT "Status" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = accountId });
        Assert.Equal(nameof(AccountStatus.Active), dbStatus);
    }

    [Fact]
    public async Task Handle_NonOwnerWithoutAdminRole_ShouldReturnUnauthorizedErrorAndKeepOriginalStatus()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var ownerId = await InsertCustomer(conn, "Hesap Sahibi");
        var otherUserId = await InsertCustomer(conn, "Yetkisiz Kullanıcı");
        var accountId = await InsertAccount(conn, ownerId, balance: 0m, status: AccountStatus.Active);

        var handler = new UpdateAccountStatusCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<UpdateAccountStatusCommandHandler>.Instance);

        var command = new UpdateAccountStatusCommand(accountId, AccountStatus.Passive);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);

        var dbStatus = await conn.ExecuteScalarAsync<string>(
            """SELECT "Status" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = accountId });
        Assert.Equal(nameof(AccountStatus.Active), dbStatus);
    }

    [Fact]
    public async Task Handle_AccountWithPositiveBalance_WhenDeactivatingByAdmin_ShouldReturnBusinessErrorAndKeepActive()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);
        var accountId = await InsertAccount(conn, customerId, accountNumber: "TR9900000001", balance: 250.75m, status: AccountStatus.Active);

        var handler = new UpdateAccountStatusCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<UpdateAccountStatusCommandHandler>.Instance);

        var command = new UpdateAccountStatusCommand(accountId, AccountStatus.Passive);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var dbStatus = await conn.ExecuteScalarAsync<string>(
            """SELECT "Status" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = accountId });
        Assert.Equal(nameof(AccountStatus.Active), dbStatus);
    }

    [Fact]
    public async Task Handle_AccountAlreadyInTargetStatusByAdmin_ShouldReturnSuccessIdempotentlyWithoutUpdatingTimestamp()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);
        var accountId = await InsertAccount(conn, customerId, balance: 500m, status: AccountStatus.Active, updatedAt: null);

        var handler = new UpdateAccountStatusCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<UpdateAccountStatusCommandHandler>.Instance);

        var command = new UpdateAccountStatusCommand(accountId, AccountStatus.Active);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(nameof(AccountStatus.Active), result.Data!.Status);
        Assert.Null(result.Data.UpdatedAt);
    }

    [Fact]
    public async Task Handle_NonExistentAccount_ShouldReturnAccountNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var adminId = await InsertCustomer(conn, role: UserRole.Admin);
        var handler = new UpdateAccountStatusCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<UpdateAccountStatusCommandHandler>.Instance);

        var command = new UpdateAccountStatusCommand(Guid.CreateVersion7(), AccountStatus.Passive);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }
}