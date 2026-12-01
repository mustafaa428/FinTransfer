using FinTransfer.Domain.Entities.Base;

namespace FinTransfer.Domain.Entities;

public sealed class DailySummaryReport : BaseEntity
{
    public DateOnly ReportDate { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public int TotalTransactionCount { get; private set; }
    public decimal TotalDepositAmount { get; private set; }
    public decimal TotalWithdrawalAmount { get; private set; }
    public decimal TotalTransferAmount { get; private set; }
    public DateTime PeriodStartUtc { get; private set; }
    public DateTime PeriodEndUtc { get; private set; }
    public bool IsEmailSent { get; private set; }

    private DailySummaryReport() { }

    private DailySummaryReport(
        DateOnly reportDate,
        string currency,
        int totalTransactionCount,
        decimal totalDepositAmount,
        decimal totalWithdrawalAmount,
        decimal totalTransferAmount,
        DateTime periodStartUtc,
        DateTime periodEndUtc)
    {
        Id = Guid.CreateVersion7();
        ReportDate = reportDate;
        Currency = currency.Trim().ToUpperInvariant();
        TotalTransactionCount = totalTransactionCount;
        TotalDepositAmount = totalDepositAmount;
        TotalWithdrawalAmount = totalWithdrawalAmount;
        TotalTransferAmount = totalTransferAmount;
        PeriodStartUtc = periodStartUtc;
        PeriodEndUtc = periodEndUtc;
        IsEmailSent = false;
        CreatedAt = DateTime.UtcNow;
    }

    public static DailySummaryReport Create(
        DateOnly reportDate,
        string currency,
        int totalTransactionCount,
        decimal totalDepositAmount,
        decimal totalWithdrawalAmount,
        decimal totalTransferAmount,
        DateTime periodStartUtc,
        DateTime periodEndUtc)
    {
        return new DailySummaryReport(
            reportDate,
            currency,
            totalTransactionCount,
            totalDepositAmount,
            totalWithdrawalAmount,
            totalTransferAmount,
            periodStartUtc,
            periodEndUtc);
    }

    public void UpdateMetrics(
        int totalTransactionCount,
        decimal totalDepositAmount,
        decimal totalWithdrawalAmount,
        decimal totalTransferAmount,
        DateTime periodStartUtc,
        DateTime periodEndUtc)
    {
        TotalTransactionCount = totalTransactionCount;
        TotalDepositAmount = totalDepositAmount;
        TotalWithdrawalAmount = totalWithdrawalAmount;
        TotalTransferAmount = totalTransferAmount;
        PeriodStartUtc = periodStartUtc;
        PeriodEndUtc = periodEndUtc;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkEmailSent()
    {
        if (IsEmailSent)
            return;

        IsEmailSent = true;
        UpdatedAt = DateTime.UtcNow;
    }
}