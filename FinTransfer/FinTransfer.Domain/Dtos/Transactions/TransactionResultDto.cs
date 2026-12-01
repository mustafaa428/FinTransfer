using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Domain.Dtos.Transactions
{
    public sealed record TransactionResultDto(
        Guid TransactionId,
        string ReferenceNumber,
        string Type,
        string Status,
        decimal Amount,
        string Currency,
        decimal? SourceBalanceAfter,
        decimal? TargetBalanceAfter,
        DateTime CreatedAtUtc);
}
