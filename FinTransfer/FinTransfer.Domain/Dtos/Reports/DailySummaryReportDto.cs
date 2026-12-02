namespace FinTransfer.Domain.Dtos.Reports;

public sealed record DailySummaryReportDto(
    Guid Id,
    DateOnly ReportDate,
    string Currency,
    int TotalTransactionCount,
    decimal TotalDepositAmount,
    decimal TotalWithdrawalAmount,
    decimal TotalTransferAmount,
    DateTime PeriodStartUtc,
    DateTime PeriodEndUtc,
    bool IsEmailSent,
    DateTime CreatedAtUtc);