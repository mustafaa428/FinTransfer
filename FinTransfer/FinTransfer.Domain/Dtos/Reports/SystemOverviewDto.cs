using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Domain.Dtos.Reports
{
    public sealed record SystemOverviewDto(
        int TotalCustomers,
        IReadOnlyList<CurrencyOverviewDto> Currencies,
        DateTime GeneratedAtUtc);
}
