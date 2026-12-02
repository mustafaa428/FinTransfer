using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Withdraw;
using FinTransfer.Domain.Enums;
using FinTransfer.Domain.Events;
using FinTransfer.Infrastructure.Context;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

namespace FinTransfer.Test.Tests.Withdraw;

[Collection("Pg")]
public class WithdrawCommandHandlerTests
{
    private readonly PostgresFixture _fixture;

    public WithdrawCommandHandlerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static AppDbContext CreateDbContextWithConnection(NpgsqlConnection connection)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connection)
            .Options;

        return new AppDbContext(options);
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
        string accountName = "Vadesiz Hesap",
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

    [Fact]
    public async Task Handle_ValidWithdrawal_ShouldDecreaseBalanceCreateDebitLedgerAndPublishEvent()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn, "Ahmet Yılmaz", "ahmet@example.com");
        var accountId = await InsertAccount(conn, customerId, "TR1000000001", balance: 1200m, currency: "TRY");

        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<WithdrawCommandHandler>.Instance);

        var command = new WithdrawCommand(accountId, 450m, "ATM nakit çekim");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(450m, result.Data.Amount);
        Assert.Equal("TRY", result.Data.Currency);
        Assert.Equal(750m, result.Data.SourceBalanceAfter);
        Assert.Null(result.Data.TargetBalanceAfter);
        Assert.Equal(nameof(TransactionType.Withdrawal), result.Data.Type);
        Assert.Equal(nameof(TransactionStatus.Completed), result.Data.Status);
        Assert.StartsWith("WDR-", result.Data.ReferenceNumber);

        // 1. Account bakiyesi ve UpdatedAt güncellendi mi?
        var accountRow = await conn.QueryFirstAsync<(decimal Balance, DateTime? UpdatedAt)>(
            """SELECT "Balance", "UpdatedAt" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = accountId });
        Assert.Equal(750m, accountRow.Balance);
        Assert.NotNull(accountRow.UpdatedAt);

        // 2. Transactions tablosuna kayıt atıldı mı?
        var txRow = await conn.QueryFirstOrDefaultAsync<(Guid? SourceAccountId, Guid? TargetAccountId, decimal Amount, string Currency, string Type, string Status, string? Description, DateTime? CompletedAt)>(
            """
            SELECT "SourceAccountId", "TargetAccountId", "Amount", "Currency", "Type", "Status", "Description", "CompletedAt"
            FROM "Transactions"
            WHERE "Id" = @Id;
            """,
            new { Id = result.Data.TransactionId });

        Assert.Equal(accountId, txRow.SourceAccountId);
        Assert.Null(txRow.TargetAccountId);
        Assert.Equal(450m, txRow.Amount);
        Assert.Equal("TRY", txRow.Currency);
        Assert.Equal(nameof(TransactionType.Withdrawal), txRow.Type);
        Assert.Equal(nameof(TransactionStatus.Completed), txRow.Status);
        Assert.Equal("ATM nakit çekim", txRow.Description);
        Assert.NotNull(txRow.CompletedAt);

        // 3. LedgerEntries tablosuna Debit kaydı atıldı mı?
        var ledger = await conn.QueryFirstOrDefaultAsync<(Guid AccountId, string Direction, decimal Amount, decimal BalanceAfter)>(
            """SELECT "AccountId", "Direction", "Amount", "BalanceAfter" FROM "LedgerEntries" WHERE "TransactionId" = @TxId;""",
            new { TxId = result.Data.TransactionId });

        Assert.Equal(accountId, ledger.AccountId);
        Assert.Equal(nameof(EntryDirection.Debit), ledger.Direction);
        Assert.Equal(450m, ledger.Amount);
        Assert.Equal(750m, ledger.BalanceAfter);

        // 4. MassTransit IPublishEndpoint ile event fırlatıldı mı?
        publishEndpointMock.Verify(x => x.Publish(
            It.Is<TransactionCompletedEvent>(e =>
                e.TransactionId == result.Data.TransactionId &&
                e.ReferenceNumber == result.Data.ReferenceNumber &&
                e.TransactionType == nameof(TransactionType.Withdrawal) &&
                e.Amount == 450m &&
                e.Currency == "TRY" &&
                e.SourceAccountNumber == "TR1000000001" &&
                e.SourceCustomerEmail == "ahmet@example.com" &&
                e.SourceCustomerName == "Ahmet Yılmaz" &&
                e.TargetAccountNumber == null &&
                e.TargetCustomerEmail == null &&
                e.Description == "ATM nakit çekim"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ExactFullBalanceWithdrawal_ShouldZeroOutAccount()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 600m);

        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<WithdrawCommandHandler>.Instance);

        var command = new WithdrawCommand(accountId, 600m, null);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(0m, result.Data!.SourceBalanceAfter);

        var balance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = accountId });
        Assert.Equal(0m, balance);
    }

    [Fact]
    public async Task Handle_MultipleSequentialWithdrawals_ShouldDecreaseBalanceAndCreateSeparateLedgers()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 1000m);

        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<WithdrawCommandHandler>.Instance);

        // Act
        var first = await handler.Handle(new WithdrawCommand(accountId, 300m, "1. Çekim"), CancellationToken.None);
        var second = await handler.Handle(new WithdrawCommand(accountId, 250m, "2. Çekim"), CancellationToken.None);

        // Assert
        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(700m, first.Data!.SourceBalanceAfter);
        Assert.Equal(450m, second.Data!.SourceBalanceAfter);
        Assert.NotEqual(first.Data.ReferenceNumber, second.Data.ReferenceNumber);

        var ledgerBalances = (await conn.QueryAsync<decimal>(
            """SELECT "BalanceAfter" FROM "LedgerEntries" WHERE "AccountId" = @AccountId ORDER BY "CreatedAt" ASC;""",
            new { AccountId = accountId })).ToList();
        Assert.Equal([700m, 450m], ledgerBalances);

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Handle_ForeignCurrencyWithdrawal_ShouldPreserveCurrency()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, "TR3000000001", "EUR Hesap", balance: 500m, currency: "EUR");

        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<WithdrawCommandHandler>.Instance);

        var command = new WithdrawCommand(accountId, 120m, "EUR çekim");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("EUR", result.Data!.Currency);
        Assert.Equal(380m, result.Data.SourceBalanceAfter);

        publishEndpointMock.Verify(x => x.Publish(
            It.Is<TransactionCompletedEvent>(e => e.Currency == "EUR" && e.Amount == 120m),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_NonOwnerWithoutAdminRole_ShouldReturnUnauthorizedErrorAndNotChangeBalance()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var ownerId = await InsertCustomer(conn, "Hesap Sahibi", "owner@example.com");
        var otherUserId = await InsertCustomer(conn, "Yetkisiz Kullanıcı", "other@example.com");
        var accountId = await InsertAccount(conn, ownerId, balance: 800m);

        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<WithdrawCommandHandler>.Instance);

        // Act
        var result = await handler.Handle(new WithdrawCommand(accountId, 200m, "İzinsiz çekim"), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);

        var balance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = accountId });
        Assert.Equal(800m, balance);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-75)]
    public async Task Handle_NonPositiveAmount_ShouldReturnInvalidAmountError(decimal invalidAmount)
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 500m);

        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<WithdrawCommandHandler>.Instance);

        // Act
        var result = await handler.Handle(new WithdrawCommand(accountId, invalidAmount, "Geçersiz tutar"), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_AccountNotFound_ShouldReturnAccountNotFoundErrorAndWriteNothing()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<WithdrawCommandHandler>.Instance);

        var command = new WithdrawCommand(Guid.CreateVersion7(), 100m, "Test");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "LedgerEntries";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_InactiveAccount_ShouldReturnAccountInactiveErrorAndNotChangeBalance()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 800m, status: AccountStatus.Passive);

        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<WithdrawCommandHandler>.Instance);

        var command = new WithdrawCommand(accountId, 200m, "Pasif hesap çekim testi");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var balance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = accountId });
        Assert.Equal(800m, balance);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_InsufficientBalance_ShouldReturnInsufficientBalanceErrorAndNotChangeBalance()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 300m, currency: "TRY");

        var handler = new WithdrawCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<WithdrawCommandHandler>.Instance);

        var command = new WithdrawCommand(accountId, 300.01m, "Yetersiz bakiye testi");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var balance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = accountId });
        Assert.Equal(300m, balance);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "LedgerEntries";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}