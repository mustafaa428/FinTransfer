using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Domain.Events
{
    public sealed record TransactionCompletedEvent(
        Guid TransactionId,
        string ReferenceNumber,
        string TransactionType,
        decimal Amount,
        string Currency,
        string? SourceAccountNumber,
        string? SourceCustomerEmail,
        string? SourceCustomerName,
        string? TargetAccountNumber,
        string? TargetCustomerEmail,
        string? TargetCustomerName,
        string? Description,
        DateTime OccurredAtUtc);
}
