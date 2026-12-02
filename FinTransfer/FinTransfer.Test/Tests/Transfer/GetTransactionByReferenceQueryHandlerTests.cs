using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Transactions.GetTransactionByReference;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Transactions;

[Collection("Pg")]
public class GetTransactionByReferenceQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetTransactionByReferenceQueryHandlerTests(PostgresFixture fixture)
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
        decimal balance = 1000m,
        string currency = "TRY")
    {
        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("""
            INSERT INTO "Accounts" ("Id", "CustomerId", "AccountNumber", "AccountName", "Balance", "Currency", "Status", "CreatedAt")
            VALUES (@Id, @CustomerId, @AccountNumber, 'Vadesiz Hesap', @Balance, @Currency, 'Active', NOW());
            """, new
        {
            Id = id,
            CustomerId = customerId,
            AccountNumber = accountNumber,
            Balance = balance,
            Currency = currency
        });

        return id;
    }

    private static async Task<Guid> InsertTransaction(
        IDbConnection conn,
        string referenceNumber,
        TransactionType type,
        TransactionStatus status,
        decimal amount,
        string currency,
        Guid? sourceAccountId,
        Guid? targetAccountId,
        string? description = null,
        string? failureReason = null)
    {
        var id = Guid.CreateVersion7();
        var now = DateTime.UtcNow;
        DateTime? completedAt = status == TransactionStatus.Completed ? now : null;

        await conn.ExecuteAsync("""
            INSERT INTO "Transactions" (
                "Id", "ReferenceNumber", "Type", "Status", "Amount", "Currency",
                "SourceAccountId", "TargetAccountId", "Description", "FailureReason",
                "CreatedAt", "CompletedAt"
            )
            VALUES (
                @Id, @ReferenceNumber, @Type, @Status, @Amount, @Currency,
                @SourceAccountId, @TargetAccountId, @Description, @FailureReason,
                @CreatedAt, @CompletedAt
            );
            """, new
        {
            Id = id,
            ReferenceNumber = referenceNumber,
            Type = type.ToString(),
            Status = status.ToString(),
            Amount = amount,
            Currency = currency,
            SourceAccountId = sourceAccountId,
            TargetAccountId = targetAccountId,
            Description = description,
            FailureReason = failureReason,
            CreatedAt = now,
            CompletedAt = completedAt
        });

        return id;
    }

    [Fact]
    public async Task Handle_LowercaseAndPaddedReferenceByParticipant_ShouldNormalizeAndReturnTransactionDetailDto()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var senderId = await InsertCustomer(conn, "Ahmet Yılmaz");
        var receiverId = await InsertCustomer(conn, "Zeynep Kaya");

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001");
        var targetAccountId = await InsertAccount(conn, receiverId, "TR2000000001");

        var txId = await InsertTransaction(
            conn,
            referenceNumber: "TRF-20261202-ABCD1234EF56",
            type: TransactionType.Transfer,
            status: TransactionStatus.Completed,
            amount: 825.50m,
            currency: "TRY",
            sourceAccountId: sourceAccountId,
            targetAccountId: targetAccountId,
            description: "Fatura ödemesi");

        var handler = new GetTransactionByReferenceQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(senderId),
            NullLogger<GetTransactionByReferenceQueryHandler>.Instance);

        // Act - Küçük harf ve boşluklu referans numarası ile gönderici sorguluyor
        var result = await handler.Handle(
            new GetTransactionByReferenceQuery("  trf-20261202-abcd1234ef56  "),
            CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(txId, result.Data.Id);
        Assert.Equal("TRF-20261202-ABCD1234EF56", result.Data.ReferenceNumber);
        Assert.Equal(nameof(TransactionType.Transfer), result.Data.Type);
        Assert.Equal(nameof(TransactionStatus.Completed), result.Data.Status);
        Assert.Equal(825.50m, result.Data.Amount);
        Assert.Equal("TRY", result.Data.Currency);
        Assert.Equal(sourceAccountId, result.Data.SourceAccountId);
        Assert.Equal("TR1000000001", result.Data.SourceAccountNumber);
        Assert.Equal("Ahmet Yılmaz", result.Data.SourceCustomerName);
        Assert.Equal(targetAccountId, result.Data.TargetAccountId);
        Assert.Equal("TR2000000001", result.Data.TargetAccountNumber);
        Assert.Equal("Zeynep Kaya", result.Data.TargetCustomerName);
        Assert.Equal("Fatura ödemesi", result.Data.Description);
        Assert.Null(result.Data.FailureReason);
        Assert.NotNull(result.Data.CompletedAtUtc);
    }

    [Fact]
    public async Task Handle_AdminRequestsAnotherCustomersTransactionByReference_ShouldSucceed()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var customerId = await InsertCustomer(conn, "Mustafa Arslan");
        var adminId = await InsertCustomer(conn, "Sistem Yöneticisi", role: UserRole.Admin);
        var accountId = await InsertAccount(conn, customerId, "TR3000000001", currency: "EUR");

        var txId = await InsertTransaction(
            conn,
            referenceNumber: "DEP-20261202-999988887777",
            type: TransactionType.Deposit,
            status: TransactionStatus.Completed,
            amount: 1500m,
            currency: "EUR",
            sourceAccountId: null,
            targetAccountId: accountId,
            description: "EUR yatırım");

        var handler = new GetTransactionByReferenceQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetTransactionByReferenceQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(
            new GetTransactionByReferenceQuery("dep-20261202-999988887777"),
            CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(txId, result.Data!.Id);
        Assert.Null(result.Data.SourceAccountId);
        Assert.Null(result.Data.SourceAccountNumber);
        Assert.Null(result.Data.SourceCustomerName);
        Assert.Equal(accountId, result.Data.TargetAccountId);
        Assert.Equal("TR3000000001", result.Data.TargetAccountNumber);
        Assert.Equal("Mustafa Arslan", result.Data.TargetCustomerName);
    }

    [Fact]
    public async Task Handle_NonParticipantWithoutAdminRole_ShouldReturnUnauthorizedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var senderId = await InsertCustomer(conn, "Gönderici");
        var receiverId = await InsertCustomer(conn, "Alıcı");
        var intruderId = await InsertCustomer(conn, "Yetkisiz Kullanıcı");

        var sourceAccountId = await InsertAccount(conn, senderId, "TR1000000001");
        var targetAccountId = await InsertAccount(conn, receiverId, "TR2000000001");

        await InsertTransaction(
            conn,
            referenceNumber: "TRF-20261202-SECRET123456",
            type: TransactionType.Transfer,
            status: TransactionStatus.Completed,
            amount: 250m,
            currency: "TRY",
            sourceAccountId: sourceAccountId,
            targetAccountId: targetAccountId);

        var handler = new GetTransactionByReferenceQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(intruderId),
            NullLogger<GetTransactionByReferenceQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(
            new GetTransactionByReferenceQuery("TRF-20261202-SECRET123456"),
            CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }

    [Fact]
    public async Task Handle_NonExistentReferenceNumber_ShouldReturnNotFoundError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var adminId = await InsertCustomer(conn, role: UserRole.Admin);
        var handler = new GetTransactionByReferenceQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(adminId),
            NullLogger<GetTransactionByReferenceQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(
            new GetTransactionByReferenceQuery("TRF-20261202-NONEXISTENT1"),
            CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(404, result.Error.StatusCode);
    }
}