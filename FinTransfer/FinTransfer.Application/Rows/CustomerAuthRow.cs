using FinTransfer.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Application.Rows
{
    public sealed record CustomerAuthRow(
        Guid Id,
        string FullName,
        string Email,
        string PasswordHash,
        UserRole Role);
}
