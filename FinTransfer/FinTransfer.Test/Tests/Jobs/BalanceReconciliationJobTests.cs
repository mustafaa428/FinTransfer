using System.Data;
using Dapper;
using FinTransfer.Domain.Enums;
using FinTransfer.Hangfire.Jobs;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FinTransfer.Test.Tests.Jobs;

[Collection("Pg")]
public class BalanceReconciliationJobTests
{
    private readonly PostgresFixture _fixture;

    public BalanceReconciliationJobTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }

    private static async Task ResetDatabase(IDbConnection conn)
    {
        await conn.ExecuteAsync("""
            TRUNCATE TABLE "LedgerEntries", "Transactions", "Accounts", "Customers" CASCADE;
            """);
    }

    private static async Task<Guid> InsertCustomer(IDbConnection conn)
    {
        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO "Customers" ("Id", "FullName", "Email", "IdentityNumber", "PasswordHash", "Role", "CreatedAt")
            VALUES (@Id, 'Test Müşteri', @Email, @IdentityNumber, 'hash', 0, NOW());
            """, new
        {
            Id = id,
            Email = $"user_{id:N}@example.com",
            IdentityNumber = Random.Shared.NextInt64(10000000000, 99999999999).ToString()
        });
        return id;
    }

    private static async Task<Guid> InsertAccount(
        IDbConnection conn,
        Guid customerId,
        string accountNumber,
        decimal balance)
    {
        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO "Accounts" ("Id", "CustomerId", "AccountNumber", "AccountName", "Balance", "Currency", "Status", "CreatedAt")
            VALUES (@Id, @CustomerId, @AccountNumber, 'Vadesiz Hesap', @Balance, 'TRY', 'Active', NOW());
            """, new
        {
            Id = id,
            CustomerId = customerId,
            AccountNumber = accountNumber,
            Balance = balance
        });
        return id;
    }

    private static async Task<Guid> InsertTransaction(IDbConnection conn, decimal amount)
    {
        var id = Guid.CreateVersion7();
        var refNumber = $"FT-{Guid.NewGuid():N}"[..16].ToUpperInvariant();

        await conn.ExecuteAsync("""
            INSERT INTO "Transactions" ("Id", "ReferenceNumber", "Type", "Status", "Amount", "Currency", "CreatedAt", "CompletedAt")
            VALUES (@Id, @RefNumber, 'Deposit', 'Completed', @Amount, 'TRY', NOW(), NOW());
            """, new
        {
            Id = id,
            RefNumber = refNumber,
            Amount = amount
        });
        return id;
    }

    private static async Task InsertLedgerEntry(
        IDbConnection conn,
        Guid transactionId,
        Guid accountId,
        EntryDirection direction,
        decimal amount,
        decimal balanceAfter)
    {
        await conn.ExecuteAsync("""
            INSERT INTO "LedgerEntries" ("Id", "TransactionId", "AccountId", "Direction", "Amount", "BalanceAfter", "CreatedAt")
            VALUES (@Id, @TransactionId, @AccountId, @Direction, @Amount, @BalanceAfter, NOW());
            """, new
        {
            Id = Guid.CreateVersion7(),
            TransactionId = transactionId,
            AccountId = accountId,
            Direction = direction.ToString(),
            Amount = amount,
            BalanceAfter = balanceAfter
        });
    }

    [Fact]
    public async Task ExecuteAsync_WhenAllAccountBalancesMatchLedgerEntries_ShouldLogInformationAndNoCriticalErrors()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);

        // Hesap 1: +1000 Credit, -250 Debit => Net Defter Bakiyesi = 750
        var acc1 = await InsertAccount(conn, customerId, "TR1000000001", balance: 750m);
        var tx1 = await InsertTransaction(conn, 1000m);
        var tx2 = await InsertTransaction(conn, 250m);
        await InsertLedgerEntry(conn, tx1, acc1, EntryDirection.Credit, 1000m, 1000m);
        await InsertLedgerEntry(conn, tx2, acc1, EntryDirection.Debit, 250m, 750m);

        // Hesap 2: Hiç ledger kaydı yok ve bakiye 0 => Uyumlu
        await InsertAccount(conn, customerId, "TR1000000002", balance: 0m);

        var logger = new CapturingLogger<BalanceReconciliationJob>();
        var job = new BalanceReconciliationJob(conn, logger);

        // Act
        await job.ExecuteAsync(CancellationToken.None);

        // Assert
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Critical);
        Assert.Contains(logger.Entries, e =>
            e.Level == LogLevel.Information &&
            e.Message.Contains("Bakiye mutabakatı tamamlandı"));
    }

    [Fact]
    public async Task ExecuteAsync_WhenAccountBalancesDivergeFromLedger_ShouldLogCriticalForEachDiscrepancy()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);

        // Uyumlu hesap (loglanmamalı)
        var consistentAcc = await InsertAccount(conn, customerId, "TR1000000001", balance: 500m);
        var tx1 = await InsertTransaction(conn, 500m);
        await InsertLedgerEntry(conn, tx1, consistentAcc, EntryDirection.Credit, 500m, 500m);

        // Uyuşmazlık 1: Defter +1000 - 200 = 800 ama Account.Balance = 950 (Fark: 150)
        var discrepantAcc1 = await InsertAccount(conn, customerId, "TR2000000001", balance: 950m);
        var tx2 = await InsertTransaction(conn, 1000m);
        var tx3 = await InsertTransaction(conn, 200m);
        await InsertLedgerEntry(conn, tx2, discrepantAcc1, EntryDirection.Credit, 1000m, 1000m);
        await InsertLedgerEntry(conn, tx3, discrepantAcc1, EntryDirection.Debit, 200m, 800m);

        // Uyuşmazlık 2: Hiç ledger kaydı yok (0) ama Account.Balance = 300 (Fark: 300)
        var discrepantAcc2 = await InsertAccount(conn, customerId, "TR3000000001", balance: 300m);

        var logger = new CapturingLogger<BalanceReconciliationJob>();
        var job = new BalanceReconciliationJob(conn, logger);

        // Act
        await job.ExecuteAsync(CancellationToken.None);

        // Assert
        var criticalLogs = logger.Entries.Where(e => e.Level == LogLevel.Critical).ToList();
        Assert.Equal(2, criticalLogs.Count);

        var acc1Log = Assert.Single(criticalLogs, l => l.Message.Contains("TR2000000001"));
        Assert.Contains(discrepantAcc1.ToString(), acc1Log.Message);
        Assert.Contains("950", acc1Log.Message);
        Assert.Contains("800", acc1Log.Message);
        Assert.Contains("150", acc1Log.Message);

        var acc2Log = Assert.Single(criticalLogs, l => l.Message.Contains("TR3000000001"));
        Assert.Contains(discrepantAcc2.ToString(), acc2Log.Message);
        Assert.Contains("300", acc2Log.Message);

        Assert.DoesNotContain(criticalLogs, l => l.Message.Contains("TR1000000001"));
    }

    [Fact]
    public async Task ExecuteAsync_WhenDatabaseHasNoAccounts_ShouldCompleteWithInformationLog()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var logger = new CapturingLogger<BalanceReconciliationJob>();
        var job = new BalanceReconciliationJob(conn, logger);

        // Act
        await job.ExecuteAsync(CancellationToken.None);

        // Assert
        Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, logger.Entries[0].Level);
    }
}