namespace FinTransfer.Domain.Dtos.Reports;

public sealed record AccountFinancialSummaryDto(
    Guid AccountId,
    string AccountNumber,
    string AccountName,
    string Currency,
    string Status,
    decimal CurrentBalance,
    int TotalEntryCount,
    int CreditCount,
    decimal TotalCreditAmount,
    int DebitCount,
    decimal TotalDebitAmount,
    decimal NetChangeAmount,
    DateTime? StartDateUtc,
    DateTime? EndDateUtc);