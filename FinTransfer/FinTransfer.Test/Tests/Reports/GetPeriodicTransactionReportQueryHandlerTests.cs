using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Reports.GetPeriodicTransactionReport;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Reports;

[Collection("Pg")]
public class GetPeriodicTransactionReportQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetPeriodicTransactionReportQueryHandlerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static async Task ResetDatabase(IDbConnection conn)
    {
        await conn.ExecuteAsync("""
            TRUNCATE TABLE "LedgerEntries", "Transactions", "Accounts", "Customers" CASCADE;
            """);
    }

    private static async Task InsertTransaction(
        IDbConnection conn,
        TransactionType type,
        TransactionStatus status,
        decimal amount,
        string currency,
        DateTime createdAtUtc)
    {
        var id = Guid.CreateVersion7();
        var refNumber = $"FT-{Guid.NewGuid():N}"[..16].ToUpperInvariant();

        await conn.ExecuteAsync("""
            INSERT INTO "Transactions" (
                "Id", "ReferenceNumber", "Type", "Status", "Amount", "Currency", "CreatedAt", "CompletedAt"
            )
            VALUES (
                @Id, @RefNumber, @Type, @Status, @Amount, @Currency, @CreatedAt, @CompletedAt
            );
            """, new
        {
            Id = id,
            RefNumber = refNumber,
            Type = type.ToString(),
            Status = status.ToString(),
            Amount = amount,
            Currency = currency,
            CreatedAt = createdAtUtc,
            CompletedAt = status == TransactionStatus.Completed ? createdAtUtc : (DateTime?)null
        });
    }

    [Fact]
    public async Task Handle_DailyPeriodWithMixedStatusesAndTypesByAdmin_ShouldGroupByDayAndSumOnlyCompletedAmounts()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var day1Morning = new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc);
        var day1Evening = new DateTime(2026, 12, 1, 21, 15, 0, DateTimeKind.Utc);
        var day2Noon = new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

        // 1 Aralık TRY işlemleri
        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Completed, 1000m, "TRY", day1Morning);
        await InsertTransaction(conn, TransactionType.Withdrawal, TransactionStatus.Completed, 250m, "TRY", day1Evening);
        await InsertTransaction(conn, TransactionType.Transfer, TransactionStatus.Completed, 400m, "TRY", day1Evening);
        // Failed ve Pending tutarları toplam tutarlara dahil edilmemeli, sayaca dahil edilmeli
        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Failed, 5000m, "TRY", day1Evening);
        await InsertTransaction(conn, TransactionType.Transfer, TransactionStatus.Pending, 3000m, "TRY", day1Evening);

        // 2 Aralık TRY işlemi
        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Completed, 600m, "TRY", day2Noon);

        var startUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var endUtc = new DateTime(2026, 12, 2, 23, 59, 59, DateTimeKind.Utc);

        var handler = new GetPeriodicTransactionReportQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(Guid.CreateVersion7()),
            NullLogger<GetPeriodicTransactionReportQueryHandler>.Instance);

        var query = new GetPeriodicTransactionReportQuery(
            Period: ReportPeriod.Daily,
            StartDateUtc: startUtc,
            EndDateUtc: endUtc,
            Currency: Currency.TRY);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(nameof(ReportPeriod.Daily), result.Data.Period);
        Assert.Equal(startUtc, result.Data.StartDateUtc);
        Assert.Equal(endUtc, result.Data.EndDateUtc);
        Assert.Equal(2, result.Data.Buckets.Count);

        // En yeni gün önce (2 Aralık)
        var dec2Bucket = result.Data.Buckets[0];
        Assert.Equal(new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc), dec2Bucket.PeriodStartUtc);
        Assert.Equal("TRY", dec2Bucket.Currency);
        Assert.Equal(1, dec2Bucket.TotalTransactionCount);
        Assert.Equal(1, dec2Bucket.CompletedCount);
        Assert.Equal(0, dec2Bucket.FailedCount);
        Assert.Equal(0, dec2Bucket.PendingCount);
        Assert.Equal(600m, dec2Bucket.TotalInflowAmount);
        Assert.Equal(0m, dec2Bucket.TotalOutflowAmount);
        Assert.Equal(0m, dec2Bucket.TotalTransferAmount);

        // 1 Aralık
        var dec1Bucket = result.Data.Buckets[1];
        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), dec1Bucket.PeriodStartUtc);
        Assert.Equal("TRY", dec1Bucket.Currency);
        Assert.Equal(5, dec1Bucket.TotalTransactionCount);
        Assert.Equal(3, dec1Bucket.CompletedCount);
        Assert.Equal(1, dec1Bucket.FailedCount);
        Assert.Equal(1, dec1Bucket.PendingCount);
        Assert.Equal(1000m, dec1Bucket.TotalInflowAmount);
        Assert.Equal(250m, dec1Bucket.TotalOutflowAmount);
        Assert.Equal(400m, dec1Bucket.TotalTransferAmount);
    }

    [Fact]
    public async Task Handle_WeeklyPeriodAcrossMultipleCurrencies_ShouldBucketByWeekAndOrderByPeriodDescThenCurrencyAsc()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        // 2026-12-01 Salı ve 2026-12-03 Perşembe -> PostgreSQL DATE_TRUNC('week') ikisini de 2026-11-30 Pazartesi haftasına toplar
        var tuesday = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var thursday = new DateTime(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc);

        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Completed, 300m, "USD", tuesday);
        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Completed, 700m, "USD", thursday);
        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Completed, 500m, "EUR", thursday);

        var startUtc = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
        var endUtc = new DateTime(2026, 12, 6, 23, 59, 59, DateTimeKind.Utc);

        var handler = new GetPeriodicTransactionReportQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(Guid.CreateVersion7()),
            NullLogger<GetPeriodicTransactionReportQueryHandler>.Instance);

        var query = new GetPeriodicTransactionReportQuery(
            Period: ReportPeriod.Weekly,
            StartDateUtc: startUtc,
            EndDateUtc: endUtc,
            Currency: null);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(nameof(ReportPeriod.Weekly), result.Data!.Period);
        Assert.Equal(2, result.Data.Buckets.Count);

        // Aynı hafta içinde alfabetik Currency sırası: EUR önce, USD sonra
        Assert.Equal("EUR", result.Data.Buckets[0].Currency);
        Assert.Equal(500m, result.Data.Buckets[0].TotalInflowAmount);

        Assert.Equal("USD", result.Data.Buckets[1].Currency);
        Assert.Equal(2, result.Data.Buckets[1].CompletedCount);
        Assert.Equal(1000m, result.Data.Buckets[1].TotalInflowAmount);
    }

    [Fact]
    public async Task Handle_MonthlyPeriodWithDefaultDates_ShouldGroupByMonthAndExcludeOutOfRangeTransactions()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var now = DateTime.UtcNow;
        var currentMonthDate = new DateTime(now.Year, now.Month, 1, 12, 0, 0, DateTimeKind.Utc);
        var expectedMonthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var twoYearsAgo = now.AddMonths(-24);

        await InsertTransaction(conn, TransactionType.Transfer, TransactionStatus.Completed, 950m, "TRY", currentMonthDate);
        // Varsayılan 12 aylık pencere dışında kalmalı
        await InsertTransaction(conn, TransactionType.Deposit, TransactionStatus.Completed, 9999m, "TRY", twoYearsAgo);

        var handler = new GetPeriodicTransactionReportQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(Guid.CreateVersion7()),
            NullLogger<GetPeriodicTransactionReportQueryHandler>.Instance);

        var query = new GetPeriodicTransactionReportQuery(Period: ReportPeriod.Monthly);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(nameof(ReportPeriod.Monthly), result.Data!.Period);
        Assert.Single(result.Data.Buckets);
        Assert.Equal(expectedMonthStart, result.Data.Buckets[0].PeriodStartUtc);
        Assert.Equal(950m, result.Data.Buckets[0].TotalTransferAmount);
    }

    [Fact]
    public async Task Handle_NonAdminUser_ShouldReturnUnauthorizedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var handler = new GetPeriodicTransactionReportQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(Guid.CreateVersion7()),
            NullLogger<GetPeriodicTransactionReportQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetPeriodicTransactionReportQuery(Period: ReportPeriod.Daily), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }
}