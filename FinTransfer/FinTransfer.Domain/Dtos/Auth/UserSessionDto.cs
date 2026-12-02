using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Domain.Dtos.Auth
{
    public sealed record UserSessionDto(
        Guid CustomerId,
        string FullName,
        string Email,
        string Role,
        DateTime CreatedAtUtc);
}
