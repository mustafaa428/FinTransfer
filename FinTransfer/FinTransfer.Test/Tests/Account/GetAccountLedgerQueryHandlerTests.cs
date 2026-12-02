using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Accounts.GetAccountLedger;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Accounts;

[Collection("Pg")]
public class GetAccountLedgerQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetAccountLedgerQueryHandlerTests(PostgresFixture fixture)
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
        decimal balance = 1000m,
        string currency = "TRY",
        AccountStatus status = AccountStatus.Active)
    {
        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO "Accounts" ("Id", "CustomerId", "AccountNumber", "AccountName", "Balance", "Currency", "Status", "CreatedAt")
            VALUES (@Id, @CustomerId, @AccountNumber, 'Vadesiz Hesap', @Balance, @Currency, @Status, NOW());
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

    private static async Task<Guid> InsertTransactionAndLedgerEntry(
        IDbConnection conn,
        Guid accountId,
        TransactionType type,
        EntryDirection direction,
        decimal amount,
        decimal balanceAfter,
        DateTime createdAtUtc,
        string? description = null)
    {
        var txId = Guid.CreateVersion7();
        var ledgerId = Guid.CreateVersion7();
        var refNumber = $"FT-{Guid.NewGuid():N}"[..16].ToUpperInvariant();

        Guid? sourceAccountId = direction == EntryDirection.Debit ? accountId : null;
        Guid? targetAccountId = direction == EntryDirection.Credit ? accountId : null;

        await conn.ExecuteAsync("""
            INSERT INTO "Transactions" (
                "Id", "ReferenceNumber", "Type", "Status", "Amount", "Currency",
                "SourceAccountId", "TargetAccountId", "Description", "CreatedAt", "CompletedAt"
            )
            VALUES (
                @TxId, @RefNumber, @Type, 'Completed', @Amount, 'TRY',
                @SourceAccountId, @TargetAccountId, @Description, @CreatedAt, @CreatedAt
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
            Type = type.ToString(),
            Amount = amount,
            SourceAccountId = sourceAccountId,
            TargetAccountId = targetAccountId,
            Description = description,
            CreatedAt = createdAtUtc,
            AccountId = accountId,
            Direction = direction.ToString(),
            BalanceAfter = balanceAfter
        });

        return ledgerId;
    }

    [Fact]
    public async Task Handle_OwnerRequestsLedger_ShouldReturnEntriesWithComputedBalanceBefore()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 850m);
        var baseTime = DateTime.UtcNow.AddHours(-2);

        // 1. İşlem: +1000 Deposit -> BalanceBefore: 0, BalanceAfter: 1000
        var depositLedgerId = await InsertTransactionAndLedgerEntry(
            conn,
            accountId,
            TransactionType.Deposit,
            EntryDirection.Credit,
            amount: 1000m,
            balanceAfter: 1000m,
            createdAtUtc: baseTime,
            description: "İlk para yatırma");

        // 2. İşlem: -150 Withdrawal -> BalanceBefore: 1000, BalanceAfter: 850
        var withdrawLedgerId = await InsertTransactionAndLedgerEntry(
            conn,
            accountId,
            TransactionType.Withdrawal,
            EntryDirection.Debit,
            amount: 150m,
            balanceAfter: 850m,
            createdAtUtc: baseTime.AddMinutes(30),
            description: "ATM çekimi");

        var handler = new GetAccountLedgerQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetAccountLedgerQueryHandler>.Instance);

        var query = new GetAccountLedgerQuery(AccountId: accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(2, result.Data.TotalCount);
        Assert.Equal(2, result.Data.Items.Count);

        // Varsayılan sıralama: CreatedAt DESC
        var latest = result.Data.Items[0];
        Assert.Equal(withdrawLedgerId, latest.Id);
        Assert.Equal(nameof(TransactionType.Withdrawal), latest.TransactionType);
        Assert.Equal(nameof(EntryDirection.Debit), latest.Direction);
        Assert.Equal(150m, latest.Amount);
        Assert.Equal(1000m, latest.BalanceBefore);
        Assert.Equal(850m, latest.BalanceAfter);
        Assert.Equal("ATM çekimi", latest.Description);

        var oldest = result.Data.Items[1];
        Assert.Equal(depositLedgerId, oldest.Id);
        Assert.Equal(nameof(TransactionType.Deposit), oldest.TransactionType);
        Assert.Equal(nameof(EntryDirection.Credit), oldest.Direction);
        Assert.Equal(1000m, oldest.Amount);
        Assert.Equal(0m, oldest.BalanceBefore);
        Assert.Equal(1000m, oldest.BalanceAfter);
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

        var handler = new GetAccountLedgerQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<GetAccountLedgerQueryHandler>.Instance);

        var query = new GetAccountLedgerQuery(AccountId: accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }

    [Fact]
    public async Task Handle_AdminUserForAnotherCustomersAccount_ShouldReturnLedgerEntries()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var ownerId = await InsertCustomer(conn, "Müşteri");
        var adminId = await InsertCustomer(conn, "Admin", role: UserRole.Admin);
        var accountId = await InsertAccount(conn, ownerId, balance: 500m);

        await InsertTransactionAndLedgerEntry(
            conn,
            accountId,
            TransactionType.Deposit,
            EntryDirection.Credit,
            amount: 500m,
            balanceAfter: 500m,
            createdAtUtc: DateTime.UtcNow);

        var handler = new GetAccountLedgerQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetAccountLedgerQueryHandler>.Instance);

        var query = new GetAccountLedgerQuery(AccountId: accountId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!.Items);
    }

    [Fact]
    public async Task Handle_NonExistentAccount_ShouldReturnAccountNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var userId = await InsertCustomer(conn);
        var handler = new GetAccountLedgerQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(userId),
            NullLogger<GetAccountLedgerQueryHandler>.Instance);

        var query = new GetAccountLedgerQuery(AccountId: Guid.CreateVersion7());

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }

    [Fact]
    public async Task Handle_WithFiltersAndAmountSortingAndPagination_ShouldReturnFilteredPagedResult()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 2000m);
        var t0 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        await InsertTransactionAndLedgerEntry(conn, accountId, TransactionType.Deposit, EntryDirection.Credit, 500m, 500m, t0);
        var matchSmall = await InsertTransactionAndLedgerEntry(conn, accountId, TransactionType.Transfer, EntryDirection.Debit, 120m, 380m, t0.AddHours(1));
        var matchLarge = await InsertTransactionAndLedgerEntry(conn, accountId, TransactionType.Transfer, EntryDirection.Debit, 300m, 80m, t0.AddHours(2));
        // Tutar aralığı dışında (MinAmount = 100, MaxAmount = 400)
        await InsertTransactionAndLedgerEntry(conn, accountId, TransactionType.Transfer, EntryDirection.Debit, 50m, 30m, t0.AddHours(3));
        // Farklı yön (Credit)
        await InsertTransactionAndLedgerEntry(conn, accountId, TransactionType.Transfer, EntryDirection.Credit, 200m, 230m, t0.AddHours(4));

        var handler = new GetAccountLedgerQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetAccountLedgerQueryHandler>.Instance);

        var query = new GetAccountLedgerQuery(
            AccountId: accountId,
            StartDateUtc: t0,
            EndDateUtc: t0.AddHours(5),
            Type: TransactionType.Transfer,
            Direction: EntryDirection.Debit,
            MinAmount: 100m,
            MaxAmount: 400m,
            SortBy: "amount",
            SortDirection: "asc",
            PageNumber: 1,
            PageSize: 1);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Data!.TotalCount);
        Assert.Single(result.Data.Items);
        Assert.Equal(matchSmall, result.Data.Items[0].Id);
        Assert.Equal(120m, result.Data.Items[0].Amount);

        // 2. sayfa kontrolü
        var page2Result = await handler.Handle(query with { PageNumber = 2 }, CancellationToken.None);
        Assert.True(page2Result.IsSuccess);
        Assert.Single(page2Result.Data!.Items);
        Assert.Equal(matchLarge, page2Result.Data.Items[0].Id);
        Assert.Equal(300m, page2Result.Data.Items[0].Amount);
    }
}