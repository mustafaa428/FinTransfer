using System.Data;
using Dapper;
using FinTransfer.Application.Features.Commands.Deposit;
using FinTransfer.Application.Features.Commands.Transfer;
using FinTransfer.Application.Features.Commands.Withdraw;
using FinTransfer.Application.Features.Queries.Accounts.GetAccountLedger;
using FinTransfer.Domain.Enums;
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
public class TransferLedgerFlowTests
{
    private readonly PostgresFixture _fixture;

    public TransferLedgerFlowTests(PostgresFixture fixture)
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
    public async Task Handle_AccountWithDepositWithdrawAndOutgoingTransfer_ShouldReturnOrderedEntriesWithAccurateBalances()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customer1 = await InsertCustomer(conn, "Ahmet Yılmaz");
        var customer2 = await InsertCustomer(conn, "Zeynep Kaya");

        var mainAccountId = await InsertAccount(conn, customer1, "TR1000000001", balance: 1000m);
        var counterpartyAccountId = await InsertAccount(conn, customer2, "TR2000000001", balance: 500m);

        var currentUser1 = FakeCurrentUserService.AuthenticatedCustomer(customer1);

        var depositHandler = new DepositCommandHandler(conn, dbContext, publishEndpointMock.Object, currentUser1, NullLogger<DepositCommandHandler>.Instance);
        var withdrawHandler = new WithdrawCommandHandler(conn, dbContext, publishEndpointMock.Object, currentUser1, NullLogger<WithdrawCommandHandler>.Instance);
        var transferHandler = new TransferCommandHandler(conn, dbContext, publishEndpointMock.Object, currentUser1, NullLogger<TransferCommandHandler>.Instance);

        // 1) Deposit: 1000 -> 1500
        var depRes = await depositHandler.Handle(new DepositCommand(mainAccountId, 500m, "Para yatırma"), CancellationToken.None);
        Assert.True(depRes.IsSuccess);

        // 2) Withdraw: 1500 -> 1300
        var wdrRes = await withdrawHandler.Handle(new WithdrawCommand(mainAccountId, 200m, "Nakit çekim"), CancellationToken.None);
        Assert.True(wdrRes.IsSuccess);

        // 3) Outgoing Transfer: 1300 -> 900
        var trfRes = await transferHandler.Handle(new TransferCommand(mainAccountId, counterpartyAccountId, 400m, "Kira transferi"), CancellationToken.None);
        Assert.True(trfRes.IsSuccess);

        var queryHandler = new GetAccountLedgerQueryHandler(conn, currentUser1, NullLogger<GetAccountLedgerQueryHandler>.Instance);

        // Act
        var result = await queryHandler.Handle(new GetAccountLedgerQuery(mainAccountId, PageNumber: 1, PageSize: 20), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(3, result.Data.TotalCount);
        Assert.Equal(1, result.Data.PageNumber);
        Assert.Equal(20, result.Data.PageSize);
        Assert.Equal(3, result.Data.Items.Count);

        // Sıralama CreatedAt DESC olduğu için en son işlem (Transfer) ilk sırada gelir
        var latestTransfer = result.Data.Items[0];
        Assert.Equal(trfRes.Data!.TransactionId, latestTransfer.TransactionId);
        Assert.Equal(trfRes.Data.ReferenceNumber, latestTransfer.ReferenceNumber);
        Assert.Equal(nameof(TransactionType.Transfer), latestTransfer.TransactionType);
        Assert.Equal(nameof(EntryDirection.Debit), latestTransfer.Direction);
        Assert.Equal(400m, latestTransfer.Amount);
        Assert.Equal(1300m, latestTransfer.BalanceBefore);
        Assert.Equal(900m, latestTransfer.BalanceAfter);
        Assert.Equal("Kira transferi", latestTransfer.Description);

        // İkinci sırada Withdraw
        var secondWithdraw = result.Data.Items[1];
        Assert.Equal(wdrRes.Data!.TransactionId, secondWithdraw.TransactionId);
        Assert.Equal(nameof(TransactionType.Withdrawal), secondWithdraw.TransactionType);
        Assert.Equal(nameof(EntryDirection.Debit), secondWithdraw.Direction);
        Assert.Equal(200m, secondWithdraw.Amount);
        Assert.Equal(1500m, secondWithdraw.BalanceBefore);
        Assert.Equal(1300m, secondWithdraw.BalanceAfter);
        Assert.Equal("Nakit çekim", secondWithdraw.Description);

        // Üçüncü sırada Deposit
        var oldestDeposit = result.Data.Items[2];
        Assert.Equal(depRes.Data!.TransactionId, oldestDeposit.TransactionId);
        Assert.Equal(nameof(TransactionType.Deposit), oldestDeposit.TransactionType);
        Assert.Equal(nameof(EntryDirection.Credit), oldestDeposit.Direction);
        Assert.Equal(500m, oldestDeposit.Amount);
        Assert.Equal(1000m, oldestDeposit.BalanceBefore);
        Assert.Equal(1500m, oldestDeposit.BalanceAfter);
        Assert.Equal("Para yatırma", oldestDeposit.Description);
    }

    [Fact]
    public async Task Handle_IncomingTransfer_ShouldReturnCreditEntryWithUpdatedBalanceForReceiver()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var senderId = await InsertCustomer(conn, "Ahmet Yılmaz");
        var receiverId = await InsertCustomer(conn, "Zeynep Kaya");

        var senderAccountId = await InsertAccount(conn, senderId, "TR1000000001", balance: 2000m);
        var receiverAccountId = await InsertAccount(conn, receiverId, "TR2000000001", balance: 300m);

        var transferHandler = new TransferCommandHandler(
            conn,
            dbContext,
            publishEndpointMock.Object,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<TransferCommandHandler>.Instance);

        var trfRes = await transferHandler.Handle(
            new TransferCommand(senderAccountId, receiverAccountId, 750m, "Gelen havale"),
            CancellationToken.None);
        Assert.True(trfRes.IsSuccess);

        var queryHandler = new GetAccountLedgerQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(receiverId),
            NullLogger<GetAccountLedgerQueryHandler>.Instance);

        // Act
        var result = await queryHandler.Handle(new GetAccountLedgerQuery(receiverAccountId), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!.Items);

        var entry = result.Data.Items[0];
        Assert.Equal(nameof(TransactionType.Transfer), entry.TransactionType);
        Assert.Equal(nameof(EntryDirection.Credit), entry.Direction);
        Assert.Equal(750m, entry.Amount);
        Assert.Equal(300m, entry.BalanceBefore);
        Assert.Equal(1050m, entry.BalanceAfter);
        Assert.Equal("Gelen havale", entry.Description);
    }

    [Fact]
    public async Task Handle_PaginationParameters_ShouldReturnRequestedSliceAndTotalCount()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await using var dbContext = CreateDbContextWithConnection(conn);
        var publishEndpointMock = new Mock<IPublishEndpoint>();

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 0m);
        var currentUser = FakeCurrentUserService.AuthenticatedCustomer(customerId);

        var depositHandler = new DepositCommandHandler(conn, dbContext, publishEndpointMock.Object, currentUser, NullLogger<DepositCommandHandler>.Instance);
        for (int i = 1; i <= 5; i++)
        {
            var res = await depositHandler.Handle(new DepositCommand(accountId, i * 100m, $"İşlem {i}"), CancellationToken.None);
            Assert.True(res.IsSuccess);
        }

        var queryHandler = new GetAccountLedgerQueryHandler(conn, currentUser, NullLogger<GetAccountLedgerQueryHandler>.Instance);

        // Act
        var page1 = await queryHandler.Handle(new GetAccountLedgerQuery(accountId, PageNumber: 1, PageSize: 2), CancellationToken.None);
        var page2 = await queryHandler.Handle(new GetAccountLedgerQuery(accountId, PageNumber: 2, PageSize: 2), CancellationToken.None);

        // Assert
        Assert.True(page1.IsSuccess);
        Assert.Equal(5, page1.Data!.TotalCount);
        Assert.Equal(1, page1.Data.PageNumber);
        Assert.Equal(2, page1.Data.PageSize);
        Assert.Equal(2, page1.Data.Items.Count);
        Assert.Equal("İşlem 5", page1.Data.Items[0].Description);
        Assert.Equal("İşlem 4", page1.Data.Items[1].Description);

        Assert.True(page2.IsSuccess);
        Assert.Equal(5, page2.Data!.TotalCount);
        Assert.Equal(2, page2.Data.PageNumber);
        Assert.Equal(2, page2.Data.Items.Count);
        Assert.Equal("İşlem 3", page2.Data.Items[0].Description);
        Assert.Equal("İşlem 2", page2.Data.Items[1].Description);
    }

    [Fact]
    public async Task Handle_AccountWithNoTransactions_ShouldReturnEmptyPagedResult()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn);
        var accountId = await InsertAccount(conn, customerId, balance: 500m);

        var queryHandler = new GetAccountLedgerQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(customerId),
            NullLogger<GetAccountLedgerQueryHandler>.Instance);

        // Act
        var result = await queryHandler.Handle(new GetAccountLedgerQuery(accountId), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(0, result.Data.TotalCount);
        Assert.Empty(result.Data.Items);
    }

    [Fact]
    public async Task Handle_NonExistentAccountId_ShouldReturnAccountNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var adminId = await InsertCustomer(conn, role: UserRole.Admin);
        var queryHandler = new GetAccountLedgerQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetAccountLedgerQueryHandler>.Instance);

        // Act
        var result = await queryHandler.Handle(new GetAccountLedgerQuery(Guid.CreateVersion7()), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }
}