using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Customers.UpdateCustomer;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Customers;

[Collection("Pg")]
public class UpdateCustomerCommandHandlerTests
{
    private readonly PostgresFixture _fixture;

    public UpdateCustomerCommandHandlerTests(PostgresFixture fixture)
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
    public async Task Handle_OwnerUpdatesOwnProfile_ShouldNormalizeFieldsPersistAndReturnUpdatedDto()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(
            conn,
            fullName: "Eski İsim",
            email: "eski@fintransfer.com",
            identityNumber: "12345678901");

        var handler = new UpdateCustomerCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<UpdateCustomerCommandHandler>.Instance);

        var command = new UpdateCustomerCommand(
            CustomerId: customerId,
            FullName: "  Yeni İsim  ",
            Email: "  YENI@FinTransfer.com  ");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(customerId, result.Data.Id);
        Assert.Equal("Yeni İsim", result.Data.FullName);
        Assert.Equal("yeni@fintransfer.com", result.Data.Email);
        Assert.Equal("12345678901", result.Data.IdentityNumber);
        Assert.Equal(nameof(UserRole.Customer), result.Data.Role);

        var dbRow = await conn.QuerySingleAsync<(string FullName, string Email, DateTime? UpdatedAt)>(
            """
            SELECT "FullName", "Email", "UpdatedAt"
            FROM "Customers"
            WHERE "Id" = @Id;
            """,
            new { Id = customerId });

        Assert.Equal("Yeni İsim", dbRow.FullName);
        Assert.Equal("yeni@fintransfer.com", dbRow.Email);
        Assert.NotNull(dbRow.UpdatedAt);
    }

    [Fact]
    public async Task Handle_AdminUpdatesAnotherCustomer_ShouldSucceed()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var targetCustomerId = await InsertCustomer(conn, fullName: "Ahmet Yılmaz", email: "ahmet@fintransfer.com");
        var adminId = await InsertCustomer(conn, fullName: "Sistem Yöneticisi", role: UserRole.Admin);

        var handler = new UpdateCustomerCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<UpdateCustomerCommandHandler>.Instance);

        var command = new UpdateCustomerCommand(
            CustomerId: targetCustomerId,
            FullName: "Ahmet Yılmaz Güncel",
            Email: "ahmet@fintransfer.com");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("Ahmet Yılmaz Güncel", result.Data!.FullName);
        Assert.Equal("ahmet@fintransfer.com", result.Data.Email);
    }

    [Fact]
    public async Task Handle_NonAdminUpdatesAnotherCustomer_ShouldReturnUnauthorizedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var targetCustomerId = await InsertCustomer(conn, fullName: "Hedef Müşteri", email: "hedef@fintransfer.com");
        var otherUserId = await InsertCustomer(conn, fullName: "Yetkisiz Kullanıcı");

        var handler = new UpdateCustomerCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<UpdateCustomerCommandHandler>.Instance);

        var command = new UpdateCustomerCommand(
            CustomerId: targetCustomerId,
            FullName: "Hack İsim",
            Email: "hedef@fintransfer.com");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);

        var dbName = await conn.ExecuteScalarAsync<string>(
            """SELECT "FullName" FROM "Customers" WHERE "Id" = @Id;""",
            new { Id = targetCustomerId });
        Assert.Equal("Hedef Müşteri", dbName);
    }

    [Fact]
    public async Task Handle_NonExistentCustomer_ShouldReturnCustomerNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var adminId = await InsertCustomer(conn, role: UserRole.Admin);
        var handler = new UpdateCustomerCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<UpdateCustomerCommandHandler>.Instance);

        var command = new UpdateCustomerCommand(
            CustomerId: Guid.CreateVersion7(),
            FullName: "Olmayan Müşteri",
            Email: "yok@fintransfer.com");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }

    [Fact]
    public async Task Handle_EmailAlreadyTakenByAnotherCustomer_ShouldReturnDuplicateEmailError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customer1 = await InsertCustomer(conn, fullName: "Birinci", email: "birinci@fintransfer.com");
        await InsertCustomer(conn, fullName: "İkinci", email: "ikinci@fintransfer.com");

        var handler = new UpdateCustomerCommandHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customer1),
            NullLogger<UpdateCustomerCommandHandler>.Instance);

        var command = new UpdateCustomerCommand(
            CustomerId: customer1,
            FullName: "Birinci Güncel",
            Email: "IKINCI@FinTransfer.com");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var dbEmail = await conn.ExecuteScalarAsync<string>(
            """SELECT "Email" FROM "Customers" WHERE "Id" = @Id;""",
            new { Id = customer1 });
        Assert.Equal("birinci@fintransfer.com", dbEmail);
    }
}