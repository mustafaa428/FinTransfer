using FinTransfer.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Domain.Dtos.Deposit
{
    public sealed record AccountLockRow(
           Guid Id,
           Guid CustomerId,
           string AccountNumber,
           decimal Balance,
           string Currency,
           AccountStatus Status,
           string CustomerEmail,
           string CustomerFullName);
}
