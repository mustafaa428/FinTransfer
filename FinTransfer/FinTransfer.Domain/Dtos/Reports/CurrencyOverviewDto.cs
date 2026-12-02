using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Domain.Dtos.Reports
{
    public sealed record CurrencyOverviewDto(
        string Currency,
        int ActiveAccountCount,
        int PassiveAccountCount,
        decimal TotalSystemBalance,
        int CompletedTransactionCount,
        decimal TotalTransactionVolume);
}
