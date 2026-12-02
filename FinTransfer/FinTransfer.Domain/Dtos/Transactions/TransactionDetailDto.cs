using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Domain.Dtos.Transactions
{
    public sealed record TransactionDetailDto(
        Guid Id,
        string ReferenceNumber,
        string Type,
        string Status,
        decimal Amount,
        string Currency,
        Guid? SourceAccountId,
        string? SourceAccountNumber,
        string? SourceCustomerName,
        Guid? TargetAccountId,
        string? TargetAccountNumber,
        string? TargetCustomerName,
        string? Description,
        string? FailureReason,
        DateTime CreatedAtUtc,
        DateTime? CompletedAtUtc);
}
