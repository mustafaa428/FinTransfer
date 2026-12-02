using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Reports.GetSystemOverview;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Reports;

[Collection("Pg")]
public class GetSystemOverviewQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetSystemOverviewQueryHandlerTests(PostgresFixture fixture)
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
        string accountNumber,
        decimal balance,
        string currency,
        AccountStatus status = AccountStatus.Active)
    {
        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO "Accounts" ("Id", "CustomerId", "AccountNumber", "AccountName", "Balance", "Currency", "Status", "CreatedAt")
            VALUES (@Id, @CustomerId, @AccountNumber, 'Hesap', @Balance, @Currency, @Status, NOW());
            """, new
        {
            Id = id,
            CustomerId = customerId,
            AccountNumber = accountNumber,
            Balance = balance,
            Currency = currency,
            Status = status.ToString()
        });

        return id;
    }

    private static async Task InsertTransaction(
        IDbConnection conn,
        TransactionType type,
        TransactionStatus status,
        decimal amount,
        string currency)
    {
        var id = Guid.CreateVersion7();
        var refNumber = $"FT-{Guid.NewGuid():N}"[..16].ToUpperInvariant();

        await conn.ExecuteAsync("""
            INSERT INTO "Transactions" (
                "Id", "ReferenceNumber", "Type", "Status", "Amount", "Currency", "CreatedAt", "CompletedAt"
            )
            VALUES (
                @Id, @RefNumber, @Type, @Status, @Amount, @Currency, NOW(), @CompletedAt
            );
            """, new
        {
            Id = id,
            RefNumber = refNumber,
            Type = type.ToString(),
            Status = status.ToString(),
            Amount = amount,
            Currency = currency,
            CompletedAt = status == TransactionStatus.Completed ? DateTime.UtcNow : (DateTime?)null
        });
    }

    [Fact]
    public async Task Handle_PopulatedSystemByAdmin_ShouldReturnCustomerCountAndCurrencyAggregatesOrderedAlphabetically()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var c1 = await InsertCustomer(conn, "Admin", role: UserRole.Admin);
        var c2 = await InsertCustomer(conn, "Ahmet Yılmaz");
        var c3 = await InsertCustomer(conn, "Zeynep Kaya");

        // TRY hesapları: 2 Active (1500 + 2500), 1 Passive (100) -> Toplam bakiye: 4100
        await InsertAccount(conn, c1, "TR1000000001", 1500m, "TRY", AccountStatus.Active);
        await InsertAccount(conn, c2, "TR1000000002", 2500m, "TRY", AccountStatus.Active);
        await InsertAccount(conn, c3, "TR1000000003", 100m, "TRY", AccountStatus.Passive);

        // USD hesapları: 1 Active (800) -> Toplam bakiye: 800 (hiç işlemi yok -> LEFT JOIN ile 0 dönmeli)
        await InsertAccount(conn, c2, "TR2000000001", 800m, "USD", AccountStatus.Active);

        // EUR hesapları: 1 Passive (300) -> Toplam bakiye: 300
        await InsertAccount(conn, c3, "TR3000000001", 300m, "EUR", AccountStatus.Passive);

        // TRY işlemleri: 2 Completed (1000 + 450 = 1450), 1 Failed (9999 - hariç tutulmalı), 1 Pending (5000 - hariç tutulmalı)
        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Completed, 1000m, "TRY");
        await InsertTransaction(conn, TransactionType.Transfer, TransactionStatus.Completed, 450m, "TRY");
        await InsertTransaction(conn, TransactionType.Withdrawal, TransactionStatus.Failed, 9999m, "TRY");
        await InsertTransaction(conn, TransactionType.Transfer, TransactionStatus.Pending, 5000m, "TRY");

        // EUR işlemleri: 1 Completed (300)
        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Completed, 300m, "EUR");

        var handler = new GetSystemOverviewQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(c1),
            NullLogger<GetSystemOverviewQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetSystemOverviewQuery(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(3, result.Data.TotalCustomers);
        Assert.NotEqual(default, result.Data.GeneratedAtUtc);
        Assert.Equal(3, result.Data.Currencies.Count);

        // Alfabetik sıra: EUR, TRY, USD
        var eur = result.Data.Currencies[0];
        Assert.Equal("EUR", eur.Currency);
        Assert.Equal(0, eur.ActiveAccountCount);
        Assert.Equal(1, eur.PassiveAccountCount);
        Assert.Equal(300m, eur.TotalSystemBalance);
        Assert.Equal(1, eur.CompletedTransactionCount);
        Assert.Equal(300m, eur.TotalTransactionVolume);

        var tryOverview = result.Data.Currencies[1];
        Assert.Equal("TRY", tryOverview.Currency);
        Assert.Equal(2, tryOverview.ActiveAccountCount);
        Assert.Equal(1, tryOverview.PassiveAccountCount);
        Assert.Equal(4100m, tryOverview.TotalSystemBalance);
        Assert.Equal(2, tryOverview.CompletedTransactionCount);
        Assert.Equal(1450m, tryOverview.TotalTransactionVolume);

        var usd = result.Data.Currencies[2];
        Assert.Equal("USD", usd.Currency);
        Assert.Equal(1, usd.ActiveAccountCount);
        Assert.Equal(0, usd.PassiveAccountCount);
        Assert.Equal(800m, usd.TotalSystemBalance);
        Assert.Equal(0, usd.CompletedTransactionCount);
        Assert.Equal(0m, usd.TotalTransactionVolume);
    }

    [Fact]
    public async Task Handle_EmptyDatabaseByAdmin_ShouldReturnZeroCustomersAndEmptyCurrenciesList()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var handler = new GetSystemOverviewQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(Guid.CreateVersion7()),
            NullLogger<GetSystemOverviewQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetSystemOverviewQuery(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(0, result.Data.TotalCustomers);
        Assert.Empty(result.Data.Currencies);
    }

    [Fact]
    public async Task Handle_NonAdminUser_ShouldReturnUnauthorizedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var handler = new GetSystemOverviewQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(Guid.CreateVersion7()),
            NullLogger<GetSystemOverviewQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetSystemOverviewQuery(), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }
}