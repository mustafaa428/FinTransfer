using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Customers.CreateCustomer;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Customers;

[Collection("Pg")]
public class CreateCustomerCommandHandlerTests
{
    private readonly PostgresFixture _fixture;

    public CreateCustomerCommandHandlerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed class StubPasswordHasher : IPasswordHasher
    {
        public string HashPassword(string password) => $"HASH::{password}";

        public bool VerifyPassword(string password, string passwordHash) =>
            passwordHash == $"HASH::{password}";
    }

    private static async Task ResetDatabase(IDbConnection conn)
    {
        await conn.ExecuteAsync("""
            TRUNCATE TABLE "LedgerEntries", "Transactions", "Accounts", "Customers" CASCADE;
            """);
    }

    private static async Task<Guid> InsertCustomer(
        IDbConnection conn,
        string fullName = "Mevcut Müşteri",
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
            PasswordHash = "HASH::Existing123!",
            Role = (int)role
        });

        return id;
    }

    [Fact]
    public async Task Handle_ValidUniqueCustomer_ShouldTrimNormalizeHashPasswordAndPersistCustomer()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var hasher = new StubPasswordHasher();
        var handler = new CreateCustomerCommandHandler(
            conn,
            hasher,
            NullLogger<CreateCustomerCommandHandler>.Instance);

        var command = new CreateCustomerCommand(
            FullName: "  Mustafa Arslan  ",
            Email: "  MUSTAFA@FinTransfer.com  ",
            IdentityNumber: "  12345678901  ",
            Password: "StrongPassword123!");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.NotEqual(Guid.Empty, result.Data.Id);
        Assert.Equal("Mustafa Arslan", result.Data.FullName);
        Assert.Equal("mustafa@fintransfer.com", result.Data.Email);
        Assert.Equal("12345678901", result.Data.IdentityNumber);
        Assert.Equal(nameof(UserRole.Customer), result.Data.Role);
        Assert.NotEqual(default, result.Data.CreatedAtUtc);

        // Veritabanı kalıcılık ve şifre hash kontrolü
        var dbRow = await conn.QuerySingleAsync<(string FullName, string Email, string IdentityNumber, string PasswordHash, int Role)>(
            """
            SELECT "FullName", "Email", "IdentityNumber", "PasswordHash", "Role"
            FROM "Customers"
            WHERE "Id" = @Id;
            """,
            new { Id = result.Data.Id });

        Assert.Equal("Mustafa Arslan", dbRow.FullName);
        Assert.Equal("mustafa@fintransfer.com", dbRow.Email);
        Assert.Equal("12345678901", dbRow.IdentityNumber);
        Assert.Equal("HASH::StrongPassword123!", dbRow.PasswordHash);
        Assert.Equal((int)UserRole.Customer, dbRow.Role);
    }

    [Fact]
    public async Task Handle_DuplicateEmailCaseInsensitive_ShouldReturnDuplicateEmailError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await InsertCustomer(conn, email: "ahmet@fintransfer.com", identityNumber: "11111111111");

        var handler = new CreateCustomerCommandHandler(
            conn,
            new StubPasswordHasher(),
            NullLogger<CreateCustomerCommandHandler>.Instance);

        var command = new CreateCustomerCommand(
            FullName: "Ahmet İkinci",
            Email: "  AHMET@FinTransfer.com ",
            IdentityNumber: "22222222222",
            Password: "Password123!");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var count = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Customers";""");
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Handle_DuplicateIdentityNumber_ShouldReturnDuplicateIdentityNumberError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await InsertCustomer(conn, email: "zeynep@fintransfer.com", identityNumber: "98765432109");

        var handler = new CreateCustomerCommandHandler(
            conn,
            new StubPasswordHasher(),
            NullLogger<CreateCustomerCommandHandler>.Instance);

        var command = new CreateCustomerCommand(
            FullName: "Zeynep Farklı",
            Email: "farkli@fintransfer.com",
            IdentityNumber: "98765432109",
            Password: "Password123!");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var count = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Customers";""");
        Assert.Equal(1, count);
    }
}