using System.Data;
using System.Globalization;
using Dapper;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Domain.Enums;
using FinTransfer.Hangfire.Jobs;
using FinTransfer.Test.Fixture;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

namespace FinTransfer.Test.Tests.Jobs;

[Collection("Pg")]
public class DailySummaryReportJobTests
{
    private readonly PostgresFixture _fixture;

    public DailySummaryReportJobTests(PostgresFixture fixture)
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
                @Id, @RefNumber, @Type, 'Completed', @Amount, @Currency, @CreatedAt, @CreatedAt
            );
            """, new
        {
            Id = id,
            RefNumber = refNumber,
            Type = type.ToString(),
            Amount = amount,
            Currency = currency,
            CreatedAt = createdAtUtc
        });
    }

    [Fact]
    public async Task ExecuteAsync_WithTransactionsInLast24Hours_ShouldAggregateByCurrencyAndSendHtmlReport()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        var now = DateTime.UtcNow;

        // Son 24 saat içindeki TRY işlemleri: 2 Deposit (1000 + 500 = 1500), 1 Withdrawal (300), 1 Transfer (200) -> Toplam 4 adet
        await InsertTransaction(conn, TransactionType.Deposit, 1000m, "TRY", now.AddHours(-2));
        await InsertTransaction(conn, TransactionType.Deposit, 500m, "TRY", now.AddHours(-5));
        await InsertTransaction(conn, TransactionType.Withdrawal, 300m, "TRY", now.AddHours(-10));
        await InsertTransaction(conn, TransactionType.Transfer, 200m, "TRY", now.AddHours(-20));

        // Son 24 saat içindeki USD işlemi: 1 Transfer (750)
        await InsertTransaction(conn, TransactionType.Transfer, 750m, "USD", now.AddHours(-1));

        // 24 saatten eski işlemler (rapora dahil edilmemeli)
        await InsertTransaction(conn, TransactionType.Deposit, 9999m, "TRY", now.AddHours(-25));
        await InsertTransaction(conn, TransactionType.Deposit, 8888m, "EUR", now.AddDays(-2));

        var emailSenderMock = new Mock<IEmailSender>();
        string? capturedHtml = null;

        emailSenderMock
            .Setup(x => x.SendHtmlAsync(
                "admin@fintransfer.local",
                "FinTransfer Sistem Yöneticisi",
                It.Is<string>(s => s.StartsWith("[FinTransfer] Günlük Finansal Özet Raporu")),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, string, CancellationToken>((_, _, _, html, _) => capturedHtml = html)
            .Returns(Task.CompletedTask);

        var job = new DailySummaryReportJob(
            conn,
            emailSenderMock.Object,
            NullLogger<DailySummaryReportJob>.Instance);

        // Act
        await job.ExecuteAsync(CancellationToken.None);

        // Assert
        emailSenderMock.Verify(x => x.SendHtmlAsync(
            "admin@fintransfer.local",
            "FinTransfer Sistem Yöneticisi",
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Once);

        Assert.NotNull(capturedHtml);
        Assert.Contains("<strong>TRY</strong>", capturedHtml);
        Assert.Contains("<strong>USD</strong>", capturedHtml);
        Assert.DoesNotContain("<strong>EUR</strong>", capturedHtml);
        Assert.DoesNotContain("Son 24 saatte işlem gerçekleşmedi.", capturedHtml);

        Assert.Contains(1500m.ToString("N2", CultureInfo.CurrentCulture), capturedHtml);
        Assert.Contains(300m.ToString("N2", CultureInfo.CurrentCulture), capturedHtml);
        Assert.Contains(200m.ToString("N2", CultureInfo.CurrentCulture), capturedHtml);
        Assert.Contains(750m.ToString("N2", CultureInfo.CurrentCulture), capturedHtml);
    }

    [Fact]
    public async Task ExecuteAsync_WhenNoTransactionsInLast24Hours_ShouldSendEmptyStateHtmlReport()
    {
        // Arrange
        await using var conn = (NpgsqlConnection)_fixture.CreateConnection();
        await conn.OpenAsync();
        await ResetDatabase(conn);

        // Sadece 24 saatten eski kayıt ekle
        await InsertTransaction(conn, TransactionType.Deposit, 1000m, "TRY", DateTime.UtcNow.AddHours(-26));

        var emailSenderMock = new Mock<IEmailSender>();
        string? capturedHtml = null;

        emailSenderMock
            .Setup(x => x.SendHtmlAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, string, CancellationToken>((_, _, _, html, _) => capturedHtml = html)
            .Returns(Task.CompletedTask);

        var job = new DailySummaryReportJob(
            conn,
            emailSenderMock.Object,
            NullLogger<DailySummaryReportJob>.Instance);

        // Act
        await job.ExecuteAsync(CancellationToken.None);

        // Assert
        emailSenderMock.Verify(x => x.SendHtmlAsync(
            "admin@fintransfer.local",
            "FinTransfer Sistem Yöneticisi",
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Once);

        Assert.NotNull(capturedHtml);
        Assert.Contains("Son 24 saatte işlem gerçekleşmedi.", capturedHtml);
    }
}