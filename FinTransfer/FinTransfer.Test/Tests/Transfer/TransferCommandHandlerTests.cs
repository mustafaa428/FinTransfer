using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Transfer;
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

namespace FinTransfer.Test.Tests.Transfer;

[Collection("Pg")]
public class TransferCommandHandlerTests
{
    private readonly PostgresFixture _fixture;

    public TransferCommandHandlerTests(PostgresFixture fixture)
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
    public async Task Handle_ValidTransfer_ShouldUpdateBothBalancesCreateDebitAndCreditLedgersAndPublishEvent()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn, "Ahmet Yılmaz", "ahmet@example.com");
        var receiverId = await InsertCustomer(conn, "Zeynep Kaya", "zeynep@example.com");

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 1500m, currency: "TRY");
        var targetAccountId = await InsertAccount(conn, receiverId, "TR1000000002", balance: 400m, currency: "TRY");

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, targetAccountId, 350m, "Kira ödemesi");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(350m, result.Data.Amount);
        Assert.Equal("TRY", result.Data.Currency);
        Assert.Equal(1150m, result.Data.SourceBalanceAfter);
        Assert.Equal(750m, result.Data.TargetBalanceAfter);
        Assert.Equal(nameof(TransactionType.Transfer), result.Data.Type);
        Assert.Equal(nameof(TransactionStatus.Completed), result.Data.Status);
        Assert.StartsWith("TRF-", result.Data.ReferenceNumber);

        // 1. Her iki hesabın bakiyesi ve UpdatedAt alanı güncellendi mi?
        var sourceRow = await conn.QueryFirstAsync<(decimal Balance, DateTime? UpdatedAt)>(
            """SELECT "Balance", "UpdatedAt" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = sourceAccountId });
        var targetRow = await conn.QueryFirstAsync<(decimal Balance, DateTime? UpdatedAt)>(
            """SELECT "Balance", "UpdatedAt" FROM "Accounts" WHERE "Id" = @Id;""",
            new { Id = targetAccountId });

        Assert.Equal(1150m, sourceRow.Balance);
        Assert.NotNull(sourceRow.UpdatedAt);
        Assert.Equal(750m, targetRow.Balance);
        Assert.NotNull(targetRow.UpdatedAt);

        // 2. Transactions tablosuna kayıt atıldı mı?
        var txRow = await conn.QueryFirstOrDefaultAsync<(Guid? SourceAccountId, Guid? TargetAccountId, decimal Amount, string Currency, string Type, string Status, string? Description, DateTime? CompletedAt)>(
            """
            SELECT "SourceAccountId", "TargetAccountId", "Amount", "Currency", "Type", "Status", "Description", "CompletedAt"
            FROM "Transactions"
            WHERE "Id" = @Id;
            """,
            new { Id = result.Data.TransactionId });

        Assert.Equal(sourceAccountId, txRow.SourceAccountId);
        Assert.Equal(targetAccountId, txRow.TargetAccountId);
        Assert.Equal(350m, txRow.Amount);
        Assert.Equal("TRY", txRow.Currency);
        Assert.Equal(nameof(TransactionType.Transfer), txRow.Type);
        Assert.Equal(nameof(TransactionStatus.Completed), txRow.Status);
        Assert.Equal("Kira ödemesi", txRow.Description);
        Assert.NotNull(txRow.CompletedAt);

        // 3. LedgerEntries tablosuna hem Debit hem Credit kaydı atıldı mı?
        var ledgers = (await conn.QueryAsync<(Guid AccountId, string Direction, decimal Amount, decimal BalanceAfter)>(
            """SELECT "AccountId", "Direction", "Amount", "BalanceAfter" FROM "LedgerEntries" WHERE "TransactionId" = @TxId;""",
            new { TxId = result.Data.TransactionId })).ToList();

        Assert.Equal(2, ledgers.Count);

        var debitEntry = ledgers.Single(l => l.AccountId == sourceAccountId);
        Assert.Equal(nameof(EntryDirection.Debit), debitEntry.Direction);
        Assert.Equal(350m, debitEntry.Amount);
        Assert.Equal(1150m, debitEntry.BalanceAfter);

        var creditEntry = ledgers.Single(l => l.AccountId == targetAccountId);
        Assert.Equal(nameof(EntryDirection.Credit), creditEntry.Direction);
        Assert.Equal(350m, creditEntry.Amount);
        Assert.Equal(750m, creditEntry.BalanceAfter);

        // 4. MassTransit IPublishEndpoint ile event fırlatıldı mı?
        publishEndpointMock.Verify(x => x.Publish(
            It.Is<TransactionCompletedEvent>(e =>
                e.TransactionId == result.Data.TransactionId &&
                e.ReferenceNumber == result.Data.ReferenceNumber &&
                e.TransactionType == nameof(TransactionType.Transfer) &&
                e.Amount == 350m &&
                e.Currency == "TRY" &&
                e.SourceAccountNumber == "TR1000000001" &&
                e.SourceCustomerEmail == "ahmet@example.com" &&
                e.SourceCustomerName == "Ahmet Yılmaz" &&
                e.TargetAccountNumber == "TR1000000002" &&
                e.TargetCustomerEmail == "zeynep@example.com" &&
                e.TargetCustomerName == "Zeynep Kaya" &&
                e.Description == "Kira ödemesi"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ExactFullBalanceTransfer_ShouldZeroOutSourceAccount()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn);
        var receiverId = await InsertCustomer(conn);

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 800m);
        var targetAccountId = await InsertAccount(conn, receiverId, "TR1000000002", balance: 200m);

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, targetAccountId, 800m, null);

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(0m, result.Data!.SourceBalanceAfter);
        Assert.Equal(1000m, result.Data.TargetBalanceAfter);

        var sourceBalance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = sourceAccountId });
        var targetBalance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = targetAccountId });

        Assert.Equal(0m, sourceBalance);
        Assert.Equal(1000m, targetBalance);
    }

    [Fact]
    public async Task Handle_TransferBetweenSameCustomersAccounts_ShouldSucceed()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn, "Ahmet Yılmaz", "ahmet@example.com");
        var sourceAccountId = await InsertAccount(conn, customerId, "TR1000000001", "Ana Hesap", balance: 2000m);
        var targetAccountId = await InsertAccount(conn, customerId, "TR1000000002", "Birikim Hesabı", balance: 500m);

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, targetAccountId, 600m, "Kendi hesabıma aktarım");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(1400m, result.Data!.SourceBalanceAfter);
        Assert.Equal(1100m, result.Data.TargetBalanceAfter);
    }

    [Fact]
    public async Task Handle_NonOwnerWithoutAdminRole_ShouldReturnUnauthorizedErrorAndNotChangeBalances()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn, "Hesap Sahibi");
        var receiverId = await InsertCustomer(conn, "Alıcı");
        var intruderId = await InsertCustomer(conn, "Yetkisiz Kullanıcı");

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 1000m);
        var targetAccountId = await InsertAccount(conn, receiverId, "TR1000000002", balance: 500m);

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(intruderId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, targetAccountId, 250m, "İzinsiz transfer");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);

        Assert.Equal(1000m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = sourceAccountId }));
        Assert.Equal(500m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = targetAccountId }));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_SameSourceAndTargetAccount_ShouldReturnSameAccountTransferError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, "TR1000000001", balance: 1000m);

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(accountId, accountId, 100m, "Aynı hesaba transfer");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        Assert.Equal(1000m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = accountId }));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_SourceAccountNotFound_ShouldReturnErrorAndNotAffectTargetBalance()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var receiverId = await InsertCustomer(conn);
        var targetAccountId = await InsertAccount(conn, receiverId, "TR1000000002", balance: 500m);

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(receiverId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(Guid.CreateVersion7(), targetAccountId, 100m, "Test");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var targetBalance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = targetAccountId });
        Assert.Equal(500m, targetBalance);

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "LedgerEntries";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_TargetAccountNotFound_ShouldReturnErrorAndNotAffectSourceBalance()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn);
        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 1000m);

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, Guid.CreateVersion7(), 100m, "Test");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        var sourceBalance = await conn.ExecuteScalarAsync<decimal>(
            """SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = sourceAccountId });
        Assert.Equal(1000m, sourceBalance);

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "LedgerEntries";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_SourceAccountInactive_ShouldReturnAccountInactiveErrorAndNotChangeBalances()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn);
        var receiverId = await InsertCustomer(conn);

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 1000m, status: AccountStatus.Passive);
        var targetAccountId = await InsertAccount(conn, receiverId, "TR1000000002", balance: 500m, status: AccountStatus.Active);

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, targetAccountId, 200m, "Pasif kaynak testi");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        Assert.Equal(1000m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = sourceAccountId }));
        Assert.Equal(500m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = targetAccountId }));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_TargetAccountInactive_ShouldReturnAccountInactiveErrorAndNotChangeBalances()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn);
        var receiverId = await InsertCustomer(conn);

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 1000m, status: AccountStatus.Active);
        var targetAccountId = await InsertAccount(conn, receiverId, "TR1000000002", balance: 500m, status: AccountStatus.Passive);

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, targetAccountId, 200m, "Pasif hedef testi");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        Assert.Equal(1000m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = sourceAccountId }));
        Assert.Equal(500m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = targetAccountId }));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_CurrencyMismatch_ShouldReturnCurrencyMismatchErrorAndNotChangeBalances()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn);
        var receiverId = await InsertCustomer(conn);

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 1000m, currency: "TRY");
        var targetAccountId = await InsertAccount(conn, receiverId, "TR2000000001", balance: 500m, currency: "USD");

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, targetAccountId, 100m, "Farklı döviz testi");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        Assert.Equal(1000m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = sourceAccountId }));
        Assert.Equal(500m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = targetAccountId }));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_InsufficientBalance_ShouldReturnInsufficientBalanceErrorAndNotChangeBalances()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn);
        var receiverId = await InsertCustomer(conn);

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 250m, currency: "TRY");
        var targetAccountId = await InsertAccount(conn, receiverId, "TR1000000002", balance: 500m, currency: "TRY");

        var handler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<TransferCommandHandler>.Instance);

        var command = new TransferCommand(sourceAccountId, targetAccountId, 250.01m, "Yetersiz bakiye testi");

        // Act
        var result = await handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);

        Assert.Equal(250m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = sourceAccountId }));
        Assert.Equal(500m, await conn.ExecuteScalarAsync<decimal>("""SELECT "Balance" FROM "Accounts" WHERE "Id" = @Id;""", new { Id = targetAccountId }));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "Transactions";"""));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""SELECT COUNT(*) FROM "LedgerEntries";"""));

        publishEndpointMock.Verify(x => x.Publish(
            It.IsAny<TransactionCompletedEvent>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}