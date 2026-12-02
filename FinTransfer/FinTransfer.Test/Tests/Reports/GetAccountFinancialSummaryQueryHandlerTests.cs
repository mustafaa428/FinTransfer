using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Reports.GetAccountFinancialSummary;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Reports;

[Collection("Pg")]
public class GetAccountFinancialSummaryQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetAccountFinancialSummaryQueryHandlerTests(PostgresFixture fixture)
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
        string accountName = "Ana Vadesiz Hesap",
        decimal balance = 1000m,
        string currency = "TRY",
        AccountStatus status = AccountStatus.Active)
    {
        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO "Accounts" ("Id", "CustomerId", "AccountNumber", "AccountName", "Balance", "Currency", "Status", "CreatedAt")
            VALUES (@Id, @CustomerId, @AccountNumber, @AccountName, @Balance, @Currency, @Status, NOW());
            """, new
        {
            Id = id,
            CustomerId = customerId,
            AccountNumber = accountNumber,
            AccountName = accountName,
            Balance = balance,
            Currency = currency,
            Status = status.ToString()
        });

        return id;
    }

    private static async Task InsertLedgerMovement(
        IDbConnection conn,
        Guid accountId,
        TransactionType txType,
        EntryDirection direction,
        decimal amount,
        decimal balanceAfter,
        DateTime createdAtUtc)
    {
        var txId = Guid.CreateVersion7();
        var ledgerId = Guid.CreateVersion7();
        var refNumber = $"FT-{Guid.NewGuid():N}"[..16].ToUpperInvariant();

        await conn.ExecuteAsync("""
            INSERT INTO "Transactions" (
                "Id", "ReferenceNumber", "Type", "Status", "Amount", "Currency",
                "SourceAccountId", "TargetAccountId", "CreatedAt", "CompletedAt"
            )
            VALUES (
                @TxId, @RefNumber, @Type, 'Completed', @Amount, 'TRY',
                @SourceAccountId, @TargetAccountId, @CreatedAt, @CreatedAt
            );

            INSERT INTO "LedgerEntries" (
                "Id", "AccountId", "TransactionId", "Direction", "Amount", "BalanceAfter", "CreatedAt"
            )
            VALUES (
                @LedgerId, @AccountId, @TxId, @Direction, @Amount, @BalanceAfter, @CreatedAt
            );
            """, new
        {
            TxId = txId,
            LedgerId = ledgerId,
            RefNumber = refNumber,
            Type = txType.ToString(),
            Amount = amount,
            SourceAccountId = direction == EntryDirection.Debit ? accountId : (Guid?)null,
            TargetAccountId = direction == EntryDirection.Credit ? accountId : (Guid?)null,
            CreatedAt = createdAtUtc,
            AccountId = accountId,
            Direction = direction.ToString(),
            BalanceAfter = balanceAfter
        });
    }

    [Fact]
    public async Task Handle_OwnerRequestsSummaryWithoutDateFilter_ShouldReturnAggregatedCreditDebitAndNetChange()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Ahmet Yılmaz");
        var accountId = await InsertAccount(
            conn,
            customerId,
            accountNumber: "TR1000000001",
            accountName: "Maaş Hesabı",
            balance: 1650m,
            currency: "TRY",
            status: AccountStatus.Active);

        var t0 = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        await InsertLedgerMovement(conn, accountId, TransactionType.Deposit, EntryDirection.Credit, 1500m, 1500m, t0);
        await InsertLedgerMovement(conn, accountId, TransactionType.Deposit, EntryDirection.Credit, 500m, 2000m, t0.AddHours(1));
        await InsertLedgerMovement(conn, accountId, TransactionType.Withdrawal, EntryDirection.Debit, 350m, 1650m, t0.AddHours(2));

        var handler = new GetAccountFinancialSummaryQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetAccountFinancialSummaryQueryHandler>.Instance);

        var query = new GetAccountFinancialSummaryQuery(AccountId: accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(accountId, result.Data.AccountId);
        Assert.Equal("TR1000000001", result.Data.AccountNumber);
        Assert.Equal("Maaş Hesabı", result.Data.AccountName);
        Assert.Equal("TRY", result.Data.Currency);
        Assert.Equal(nameof(AccountStatus.Active), result.Data.Status);
        Assert.Equal(1650m, result.Data.CurrentBalance);
        Assert.Equal(3, result.Data.TotalEntryCount);
        Assert.Equal(2, result.Data.CreditCount);
        Assert.Equal(2000m, result.Data.TotalCreditAmount);
        Assert.Equal(1, result.Data.DebitCount);
        Assert.Equal(350m, result.Data.TotalDebitAmount);
        Assert.Equal(1650m, result.Data.NetChangeAmount);
        Assert.Null(result.Data.StartDateUtc);
        Assert.Null(result.Data.EndDateUtc);
    }

    [Fact]
    public async Task Handle_WithDateRangeFilter_ShouldAggregateOnlyEntriesInsideWindow()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 900m);

        var day1 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var day2 = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        var day3 = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);

        // Pencere dışı (önce)
        await InsertLedgerMovement(conn, accountId, TransactionType.Deposit, EntryDirection.Credit, 1000m, 1000m, day1);
        // Pencere içi
        await InsertLedgerMovement(conn, accountId, TransactionType.Transfer, EntryDirection.Debit, 300m, 700m, day2);
        // Pencere dışı (sonra)
        await InsertLedgerMovement(conn, accountId, TransactionType.Deposit, EntryDirection.Credit, 200m, 900m, day3);

        var startUtc = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
        var endUtc = new DateTime(2026, 12, 2, 23, 59, 59, DateTimeKind.Utc);

        var handler = new GetAccountFinancialSummaryQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetAccountFinancialSummaryQueryHandler>.Instance);

        var query = new GetAccountFinancialSummaryQuery(
            AccountId: accountId,
            StartDateUtc: startUtc,
            EndDateUtc: endUtc);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Data!.TotalEntryCount);
        Assert.Equal(0, result.Data.CreditCount);
        Assert.Equal(0m, result.Data.TotalCreditAmount);
        Assert.Equal(1, result.Data.DebitCount);
        Assert.Equal(300m, result.Data.TotalDebitAmount);
        Assert.Equal(-300m, result.Data.NetChangeAmount);
        Assert.Equal(startUtc, result.Data.StartDateUtc);
        Assert.Equal(endUtc, result.Data.EndDateUtc);
    }

    [Fact]
    public async Task Handle_AccountWithNoLedgerEntries_ShouldReturnZeroCountsAndZeroAmounts()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 0m);

        var handler = new GetAccountFinancialSummaryQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetAccountFinancialSummaryQueryHandler>.Instance);

        var query = new GetAccountFinancialSummaryQuery(accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Data!.TotalEntryCount);
        Assert.Equal(0, result.Data.CreditCount);
        Assert.Equal(0m, result.Data.TotalCreditAmount);
        Assert.Equal(0, result.Data.DebitCount);
        Assert.Equal(0m, result.Data.TotalDebitAmount);
        Assert.Equal(0m, result.Data.NetChangeAmount);
    }

    [Fact]
    public async Task Handle_AdminRequestsAnotherCustomersAccountSummary_ShouldSucceed()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var ownerId = await InsertCustomer(conn, "Müşteri");
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);
        var accountId = await InsertAccount(conn, ownerId, balance: 250m);

        var handler = new GetAccountFinancialSummaryQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetAccountFinancialSummaryQueryHandler>.Instance);

        var query = new GetAccountFinancialSummaryQuery(accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(accountId, result.Data!.AccountId);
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
        var accountId = await InsertAccount(conn, ownerId);

        var handler = new GetAccountFinancialSummaryQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<GetAccountFinancialSummaryQueryHandler>.Instance);

        var query = new GetAccountFinancialSummaryQuery(accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }

    [Fact]
    public async Task Handle_NonExistentAccount_ShouldReturnAccountNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var userId = await InsertCustomer(conn);
        var handler = new GetAccountFinancialSummaryQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(userId),
            NullLogger<GetAccountFinancialSummaryQueryHandler>.Instance);

        var query = new GetAccountFinancialSummaryQuery(Guid.CreateVersion7());

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }
}