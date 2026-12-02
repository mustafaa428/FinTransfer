namespace FinTransfer.Domain.Dtos.Reports;

public sealed record PeriodicReportBucketDto(
    DateTime PeriodStartUtc,
    string Currency,
    int TotalTransactionCount,
    int CompletedCount,
    int FailedCount,
    int PendingCount,
    decimal TotalInflowAmount,
    decimal TotalOutflowAmount,
    decimal TotalTransferAmount);

public sealed record PeriodicTransactionReportDto(
    string Period,
    DateTime StartDateUtc,
    DateTime EndDateUtc,
    IReadOnlyList<PeriodicReportBucketDto> Buckets);