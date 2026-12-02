using System.Data;
using Dapper;
using FinTransfer.Application.Features.Queries.Reports.GetDailySummaryReports;
using FinTransfer.Domain.Enums;
using FinTransfer.Test.Fakes;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace FinTransfer.Test.Tests.Reports;

[Collection("Pg")]
public class GetDailySummaryReportsQueryHandlerTests
{
    private readonly PostgresFixture _fixture;

    public GetDailySummaryReportsQueryHandlerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static async Task ResetDatabase(IDbConnection conn)
    {
        await conn.ExecuteAsync("""
            TRUNCATE TABLE "DailySummaryReports" CASCADE;
            """);
    }

    private static async Task<Guid> InsertDailyReport(
        IDbConnection conn,
        DateOnly reportDate,
        Currency currency,
        int totalTransactionCount = 6,
        decimal totalDepositAmount = 1000m,
        decimal totalWithdrawalAmount = 250m,
        decimal totalTransferAmount = 750m,
        bool isEmailSent = true,
        DateTime? createdAtUtc = null)
    {
        var id = Guid.CreateVersion7();
        var periodStartUtc = reportDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var periodEndUtc = reportDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        createdAtUtc ??= periodStartUtc.AddHours(23);

        await conn.ExecuteAsync("""
            INSERT INTO "DailySummaryReports" (
                "Id", "ReportDate", "Currency",
                "TotalTransactionCount",
                "TotalDepositAmount", "TotalWithdrawalAmount", "TotalTransferAmount",
                "PeriodStartUtc", "PeriodEndUtc", "IsEmailSent",
                "CreatedAt"
            )
            VALUES (
                @Id, @ReportDate, @Currency,
                @TotalTransactionCount,
                @TotalDepositAmount, @TotalWithdrawalAmount, @TotalTransferAmount,
                @PeriodStartUtc, @PeriodEndUtc, @IsEmailSent,
                @CreatedAt
            );
            """, new
        {
            Id = id,
            ReportDate = reportDate,
            Currency = currency.ToString(),
            TotalTransactionCount = totalTransactionCount,
            TotalDepositAmount = totalDepositAmount,
            TotalWithdrawalAmount = totalWithdrawalAmount,
            TotalTransferAmount = totalTransferAmount,
            PeriodStartUtc = periodStartUtc,
            PeriodEndUtc = periodEndUtc,
            IsEmailSent = isEmailSent,
            CreatedAt = createdAtUtc
        });

        return id;
    }

    [Fact]
    public async Task Handle_WithoutFiltersByAdmin_ShouldReturnReportsOrderedByReportDateDescThenCurrencyAscWithPagination()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var day1 = new DateOnly(2026, 12, 1);
        var day2 = new DateOnly(2026, 12, 2);

        var day1TryId = await InsertDailyReport(conn, day1, Currency.TRY, totalTransactionCount: 4, totalDepositAmount: 2000m);
        var day2UsdId = await InsertDailyReport(conn, day2, Currency.USD, totalTransactionCount: 1, totalDepositAmount: 500m);
        var day2EurId = await InsertDailyReport(conn, day2, Currency.EUR, totalTransactionCount: 2, totalDepositAmount: 800m);

        var handler = new GetDailySummaryReportsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(Guid.CreateVersion7()),
            NullLogger<GetDailySummaryReportsQueryHandler>.Instance);

        // Act - 1. Sayfa (PageSize: 2) -> Sıra: (2026-12-02, EUR), (2026-12-02, USD)
        var page1 = await handler.Handle(new GetDailySummaryReportsQuery(PageNumber: 1, PageSize: 2), CancellationToken.None);

        // Assert - 1. Sayfa
        Assert.True(page1.IsSuccess);
        Assert.NotNull(page1.Data);
        Assert.Equal(3, page1.Data.TotalCount);
        Assert.Equal(1, page1.Data.PageNumber);
        Assert.Equal(2, page1.Data.PageSize);
        Assert.Equal(2, page1.Data.Items.Count);

        Assert.Equal(day2EurId, page1.Data.Items[0].Id);
        Assert.Equal(day2, page1.Data.Items[0].ReportDate);
        Assert.Equal("EUR", page1.Data.Items[0].Currency);
        Assert.Equal(2, page1.Data.Items[0].TotalTransactionCount);
        Assert.Equal(800m, page1.Data.Items[0].TotalDepositAmount);

        Assert.Equal(day2UsdId, page1.Data.Items[1].Id);
        Assert.Equal(day2, page1.Data.Items[1].ReportDate);
        Assert.Equal("USD", page1.Data.Items[1].Currency);

        // Act - 2. Sayfa -> (2026-12-01, TRY)
        var page2 = await handler.Handle(new GetDailySummaryReportsQuery(PageNumber: 2, PageSize: 2), CancellationToken.None);

        // Assert - 2. Sayfa
        Assert.True(page2.IsSuccess);
        Assert.Single(page2.Data!.Items);
        Assert.Equal(day1TryId, page2.Data.Items[0].Id);
        Assert.Equal(day1, page2.Data.Items[0].ReportDate);
        Assert.Equal("TRY", page2.Data.Items[0].Currency);
    }

    [Fact]
    public async Task Handle_WithDateRangeAndCurrencyFilters_ShouldReturnOnlyMatchingReports()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var dec1 = new DateOnly(2026, 12, 1);
        var dec2 = new DateOnly(2026, 12, 2);
        var dec3 = new DateOnly(2026, 12, 3);

        await InsertDailyReport(conn, dec1, Currency.TRY);
        var targetId = await InsertDailyReport(
            conn,
            dec2,
            Currency.TRY,
            totalTransactionCount: 10,
            totalDepositAmount: 4500m,
            totalWithdrawalAmount: 900m,
            totalTransferAmount: 1600m,
            isEmailSent: true);
        await InsertDailyReport(conn, dec2, Currency.USD);
        await InsertDailyReport(conn, dec3, Currency.TRY);

        var handler = new GetDailySummaryReportsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(Guid.CreateVersion7()),
            NullLogger<GetDailySummaryReportsQueryHandler>.Instance);

        var query = new GetDailySummaryReportsQuery(
            StartDate: dec2,
            EndDate: dec2,
            Currency: Currency.TRY,
            PageNumber: 1,
            PageSize: 10);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(1, result.Data.TotalCount);
        Assert.Single(result.Data.Items);

        var item = result.Data.Items[0];
        Assert.Equal(targetId, item.Id);
        Assert.Equal(dec2, item.ReportDate);
        Assert.Equal("TRY", item.Currency);
        Assert.Equal(10, item.TotalTransactionCount);
        Assert.Equal(4500m, item.TotalDepositAmount);
        Assert.Equal(900m, item.TotalWithdrawalAmount);
        Assert.Equal(1600m, item.TotalTransferAmount);
        Assert.True(item.IsEmailSent);
        Assert.NotEqual(default, item.CreatedAtUtc);
    }

    [Fact]
    public async Task Handle_WhenNoReportsMatchFilters_ShouldReturnEmptyPagedResult()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        await InsertDailyReport(conn, new DateOnly(2026, 12, 1), Currency.TRY);

        var handler = new GetDailySummaryReportsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedAdmin(Guid.CreateVersion7()),
            NullLogger<GetDailySummaryReportsQueryHandler>.Instance);

        var query = new GetDailySummaryReportsQuery(
            StartDate: new DateOnly(2026, 12, 10),
            EndDate: new DateOnly(2026, 12, 15),
            Currency: Currency.EUR);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(0, result.Data.TotalCount);
        Assert.Empty(result.Data.Items);
    }

    [Fact]
    public async Task Handle_NonAdminUser_ShouldReturnUnauthorizedError()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var handler = new GetDailySummaryReportsQueryHandler(
            conn,
            FakeCurrentUserService.AuthenticatedCustomer(Guid.CreateVersion7()),
            NullLogger<GetDailySummaryReportsQueryHandler>.Instance);

        // Act
        var result = await handler.Handle(new GetDailySummaryReportsQuery(), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(403, result.Error.StatusCode);
    }
}