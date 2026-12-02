using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Deposit;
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

namespace FinTransfer.Test.Tests.Deposit;

[Collection("Pg")]
public class DepositCommandHandlerTests
{
    private readonly PostgresFixture _fixture;

    public DepositCommandHandlerTests(PostgresFixture fixture)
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
        string email = "mustafa@example.com",
        string? identityNumber = null,
        UserRole role = UserRole.Customer)
    {
        var id = Guid.CreateVersion7();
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
    public async Task Handle_ValidActiveAccount_ShouldDepositUpdateBalanceInsertLedgerAndPublishEvent()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn, "Ahmet Yılmaz", "ahmet@example.com");
        var accountId = await InsertAccount(conn, customerId, "TR1000000001", balance: 500m, currency: "TRY");

        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<DepositCommandHandler>.Instance);
        var command = new DepositCommand(accountId, 250m, "Maaş yatırma");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(250m, result.Data.Amount);
        Assert.Equal("TRY", result.Data.Currency);
        Assert.Null(result.Data.SourceBalanceAfter);
        Assert.Equal(750m, result.Data.TargetBalanceAfter);
        Assert.Equal(nameof(TransactionType.Deposit), result.Data.Type);
        Assert.Equal(nameof(TransactionStatus.Completed), result.Data.Status);
        Assert.StartsWith("DEP-", result.Data.ReferenceNumber);

        // 1. Account bakiyesi ve UpdatedAt alanı güncellendi mi?
        var accountRow = await conn.QueryFirstAsync<(decimal Balance, DateTime? UpdatedAt)>(
            """SELECT "Balance", "UpdatedAt" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = accountId });
        Assert.Equal(750m, accountRow.Balance);
        Assert.NotNull(accountRow.UpdatedAt);

        // 2. Transactions tablosuna kayıt atıldı mı?
        var txRow = await conn.QueryFirstOrDefaultAsync<(Guid? SourceAccountId, Guid? TargetAccountId, decimal Amount, string Type, string Status, string? Description, DateTime? CompletedAt)>(
            """
            SELECT "SourceAccountId", "TargetAccountId", "Amount", "Type", "Status", "Description", "CompletedAt"
            FROM "Transactions"
            WHERE "Id" = @Id;
            """,
            new { Id = result.Data.TransactionId });
        Assert.Null(txRow.SourceAccountId);
        Assert.Equal(accountId, txRow.TargetAccountId);
        Assert.Equal(250m, txRow.Amount);
        Assert.Equal(nameof(TransactionType.Deposit), txRow.Type);
        Assert.Equal(nameof(TransactionStatus.Completed), txRow.Status);
        Assert.Equal("Maaş yatırma", txRow.Description);
        Assert.NotNull(txRow.CompletedAt);

        // 3. LedgerEntries tablosuna Credit kaydı atıldı mı?
        var ledger = await conn.QueryFirstOrDefaultAsync<(Guid AccountId, string Direction, decimal Amount, decimal BalanceAfter)>(
            """SELECT "AccountId", "Direction", "Amount", "BalanceAfter" FROM "LedgerEntries" WHERE "TransactionId" = @TxId;""",
            new { TxId = result.Data.TransactionId });
        Assert.Equal(accountId, ledger.AccountId);
        Assert.Equal(nameof(EntryDirection.Credit), ledger.Direction);
        Assert.Equal(250m, ledger.Amount);
        Assert.Equal(750m, ledger.BalanceAfter);

        // 4. MassTransit IPublishEndpoint ile event fırlatıldı mı?
        publishEndpointMock.Verify(x => x.Publish(
            It.Is<TransactionCompletedEvent>(e =>
                e.TransactionId == result.Data.TransactionId &&
                e.ReferenceNumber == result.Data.ReferenceNumber &&
                e.TransactionType == nameof(TransactionType.Deposit) &&
                e.Amount == 250m &&
                e.Currency == "TRY" &&
                e.SourceAccountNumber == null &&
                e.TargetAccountNumber == "TR1000000001" &&
                e.TargetCustomerEmail == "ahmet@example.com" &&
                e.TargetCustomerName == "Ahmet Yılmaz" &&
                e.Description == "Maaş yatırma"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_NullDescription_ShouldCompleteDepositSuccessfully()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 100m);

        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<DepositCommandHandler>.Instance);
        var command = new DepositCommand(accountId, 50m, null);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(150m, result.Data!.TargetBalanceAfter);

        var dbDescription = await conn.ExecuteScalarAsync<string?>(
            """SELECT "Description" FROM "Transactions" WHERE "Id" = @Id;""",
            new { Id = result.Data.TransactionId });
        Assert.Null(dbDescription);
    }

    [Fact]
    public async Task Handle_ZeroBalanceAccount_ShouldSetBalanceToDepositedAmount()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 0m);

        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<DepositCommandHandler>.Instance);
        var command = new DepositCommand(accountId, 1250.75m, "İlk bakiye yükleme");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(1250.75m, result.Data!.TargetBalanceAfter);

        var updatedBalance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = accountId });
        Assert.Equal(1250.75m, updatedBalance);
    }

    [Fact]
    public async Task Handle_MultipleSequentialDeposits_ShouldAccumulateBalanceAndCreateSeparateLedgers()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 1000m);

        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<DepositCommandHandler>.Instance);

        // Act
        var firstResult = await handler.Handle(new DepositCommand(accountId, 300m, "1. Yatırma"), CancellationToken.None);
        var secondResult = await handler.Handle(new DepositCommand(accountId, 200m, "2. Yatırma"), CancellationToken.None);

        // Assert
        Assert.True(firstResult.IsSuccess);
        Assert.True(secondResult.IsSuccess);
        Assert.Equal(1300m, firstResult.Data!.TargetBalanceAfter);
        Assert.Equal(1500m, secondResult.Data!.TargetBalanceAfter);
        Assert.NotEqual(firstResult.Data.ReferenceNumber, secondResult.Data.ReferenceNumber);

        var finalBalance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = accountId });
        Assert.Equal(1500m, finalBalance);

        var txCount = await conn.ExecuteScalarAsync<int>(
            """SELECT COUNT(*) FROM "Transactions" WHERE "TargetAccountId" = @AccountId;""",
            new { AccountId = accountId });
        Assert.Equal(2, txCount);

        var ledgerBalances = (await conn.QueryAsync<decimal>(
            """SELECT "BalanceAfter" FROM "LedgerEntries" WHERE "AccountId" = @AccountId ORDER BY "CreatedAt" ASC;""",
            new { AccountId = accountId })).ToList();
        Assert.Equal([1300m, 1500m], ledgerBalances);

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Handle_ForeignCurrencyAccount_ShouldPreserveCurrencyInTransactionAndEvent()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, "TR2000000001", "USD Birikim", balance: 200m, currency: "USD");

        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<DepositCommandHandler>.Instance);
        var command = new DepositCommand(accountId, 50m, "Dolar yatırma");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("USD", result.Data!.Currency);
        Assert.Equal(250m, result.Data.TargetBalanceAfter);

        publishEndpointMock.Verify(x => x.Publish(
            It.Is<TransactionCompletedEvent>(e => e.Currency == "USD" && e.Amount == 50m),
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
        var accountId = await InsertAccount(conn, ownerId, balance: 500m);

        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(otherUserId),
            NullLogger<DepositCommandHandler>.Instance);

        // Act
        var result = await handler.Handle(new DepositCommand(accountId, 100m, "İzinsiz yatırma"), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);

        var balance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = accountId });
        Assert.Equal(500m, balance);

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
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

        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<DepositCommandHandler>.Instance);

        // Act
        var result = await handler.Handle(new DepositCommand(accountId, invalidAmount, "Geçersiz tutar"), CancellationToken.None);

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
        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<DepositCommandHandler>.Instance);
        var nonExistentAccountId = Guid.CreateVersion7();
        var command = new DepositCommand(nonExistentAccountId, 100m, "Test");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var txCount = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";""");
        var ledgerCount = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "LedgerEntries";""");
        Assert.Equal(0, txCount);
        Assert.Equal(0, ledgerCount);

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
        var accountId = await InsertAccount(conn, customerId, "TR1000000002", balance: 400m, status: AccountStatus.Passive);

        var handler = new DepositCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<DepositCommandHandler>.Instance);
        var command = new DepositCommand(accountId, 150m, "Pasif hesap testi");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var balance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = accountId });
        Assert.Equal(400m, balance);

        var txCount = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";""");
        var ledgerCount = await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "LedgerEntries";""");
        Assert.Equal(0, txCount);
        Assert.Equal(0, ledgerCount);

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}