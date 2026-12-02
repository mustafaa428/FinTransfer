using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Customers.GetCustomerById;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Customers;

[Collection("Pg")]
public class GetCustomerByIdQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetCustomerByIdQueryHandlerTests(PostgresFixture fixture)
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
    public async Task Handle_OwnerRequestsOwnCustomerProfile_ShouldReturnMappedCustomerDto()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(
            conn,
            fullName: "Ahmet Yılmaz",
            email: "ahmet@fintransfer.com",
            identityNumber: "12345678901",
            role: UserRole.Customer);

        var handler = new GetCustomerByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetCustomerByIdQueryHandler>.Instance);

        var query = new GetCustomerByIdQuery(CustomerId: customerId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(customerId, result.Data.Id);
        Assert.Equal("Ahmet Yılmaz", result.Data.FullName);
        Assert.Equal("ahmet@fintransfer.com", result.Data.Email);
        Assert.Equal("12345678901", result.Data.IdentityNumber);
        Assert.Equal(nameof(UserRole.Customer), result.Data.Role);
        Assert.NotEqual(default, result.Data.CreatedAtUtc);
    }

    [Fact]
    public async Task Handle_AdminRequestsAnotherCustomerProfile_ShouldReturnCustomerDto()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var targetCustomerId = await InsertCustomer(
            conn,
            fullName: "Zeynep Kaya",
            email: "zeynep@fintransfer.com",
            identityNumber: "98765432109");
        var adminId = await InsertCustomer(conn, fullName: "Sistem Yöneticisi", role: UserRole.Admin);

        var handler = new GetCustomerByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetCustomerByIdQueryHandler>.Instance);

        var query = new GetCustomerByIdQuery(CustomerId: targetCustomerId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(targetCustomerId, result.Data.Id);
        Assert.Equal("Zeynep Kaya", result.Data.FullName);
        Assert.Equal("zeynep@fintransfer.com", result.Data.Email);
        Assert.Equal("98765432109", result.Data.IdentityNumber);
    }

    [Fact]
    public async Task Handle_NonAdminRequestsAnotherCustomerProfile_ShouldReturnUnauthorizedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var targetCustomerId = await InsertCustomer(conn, fullName: "Hedef Müşteri");
        var otherUserId = await InsertCustomer(conn, fullName: "Yetkisiz Kullanıcı");

        var handler = new GetCustomerByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<GetCustomerByIdQueryHandler>.Instance);

        var query = new GetCustomerByIdQuery(CustomerId: targetCustomerId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }

    [Fact]
    public async Task Handle_NonExistentCustomer_ShouldReturnCustomerNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var adminId = await InsertCustomer(conn, role: UserRole.Admin);

        var handler = new GetCustomerByIdQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetCustomerByIdQueryHandler>.Instance);

        var query = new GetCustomerByIdQuery(CustomerId: Guid.CreateVersion7());

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }
}