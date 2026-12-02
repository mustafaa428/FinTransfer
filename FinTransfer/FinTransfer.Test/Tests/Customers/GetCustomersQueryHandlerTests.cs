using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Customers.GetCustomers;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Customers;

[Collection("Pg")]
public class GetCustomersQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetCustomersQueryHandlerTests(PostgresFixture fixture)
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
        string fullName,
        string email,
        string identityNumber,
        DateTime createdAtUtc,
        UserRole role = UserRole.Customer)
    {
        var id = Guid.CreateVersion7();

        await conn.ExecuteAsync("""
            INSERT INTO "Customers" ("Id", "FullName", "Email", "IdentityNumber", "PasswordHash", "Role", "CreatedAt")
            VALUES (@Id, @FullName, @Email, @IdentityNumber, @PasswordHash, @Role, @CreatedAt);
            """, new
        {
            Id = id,
            FullName = fullName,
            Email = email,
            IdentityNumber = identityNumber,
            PasswordHash = "test_hash_placeholder",
            Role = (int)role,
            CreatedAt = createdAtUtc
        });

        return id;
    }

    [Fact]
    public async Task Handle_WithoutSearchFilter_ShouldReturnCustomersOrderedByCreatedAtDescWithPagination()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var baseTime = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        var firstId = await InsertCustomer(conn, "Birinci Müşteri", "bir@fintransfer.com", "11111111111", baseTime);
        var secondId = await InsertCustomer(conn, "İkinci Müşteri", "iki@fintransfer.com", "22222222222", baseTime.AddMinutes(10));
        var thirdId = await InsertCustomer(conn, "Admin Kullanıcı", "admin@fintransfer.com", "33333333333", baseTime.AddMinutes(20), UserRole.Admin);

        var handler = new GetCustomersQueryHandler(conn, NullLogger<GetCustomersQueryHandler>.Instance);

        // Act - 1. Sayfa (PageSize: 2)
        var page1 = await handler.Handle(new GetCustomersQuery(Search: null, PageNumber: 1, PageSize: 2), CancellationToken.None);

        // Assert - 1. Sayfa
        Assert.True(page1.IsSuccess);
        Assert.NotNull(page1.Data);
        Assert.Equal(3, page1.Data.TotalCount);
        Assert.Equal(1, page1.Data.PageNumber);
        Assert.Equal(2, page1.Data.PageSize);
        Assert.Equal(2, page1.Data.Items.Count);

        Assert.Equal(thirdId, page1.Data.Items[0].Id);
        Assert.Equal(nameof(UserRole.Admin), page1.Data.Items[0].Role);
        Assert.Equal(secondId, page1.Data.Items[1].Id);

        // Act - 2. Sayfa
        var page2 = await handler.Handle(new GetCustomersQuery(Search: null, PageNumber: 2, PageSize: 2), CancellationToken.None);

        // Assert - 2. Sayfa
        Assert.True(page2.IsSuccess);
        Assert.Single(page2.Data!.Items);
        Assert.Equal(firstId, page2.Data.Items[0].Id);
    }

    [Theory]
    [InlineData("  YILMAZ  ")]
    [InlineData("ahmet@fintransfer")]
    [InlineData("444555666")]
    public async Task Handle_WithSearchPattern_ShouldMatchFullNameEmailOrIdentityNumberCaseInsensitively(string searchTerm)
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var now = DateTime.UtcNow;
        var targetId = await InsertCustomer(conn, "Ahmet Yılmaz", "ahmet@fintransfer.com", "44455566677", now);
        await InsertCustomer(conn, "Zeynep Kaya", "zeynep@fintransfer.com", "99988877766", now.AddMinutes(-5));

        var handler = new GetCustomersQueryHandler(conn, NullLogger<GetCustomersQueryHandler>.Instance);
        var query = new GetCustomersQuery(Search: searchTerm, PageNumber: 1, PageSize: 20);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(1, result.Data.TotalCount);
        Assert.Single(result.Data.Items);
        Assert.Equal(targetId, result.Data.Items[0].Id);
        Assert.Equal("Ahmet Yılmaz", result.Data.Items[0].FullName);
    }

    [Fact]
    public async Task Handle_WhenNoCustomerMatchesSearch_ShouldReturnEmptyPagedResult()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await InsertCustomer(conn, "Mustafa Arslan", "mustafa@fintransfer.com", "12345678901", DateTime.UtcNow);

        var handler = new GetCustomersQueryHandler(conn, NullLogger<GetCustomersQueryHandler>.Instance);
        var query = new GetCustomersQuery(Search: "eslesmeyen-deger", PageNumber: 1, PageSize: 20);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(0, result.Data.TotalCount);
        Assert.Empty(result.Data.Items);
    }
}