using FinTransfer.Domain.Dtos.Customers;
using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Domain.Dtos.Customers
{
    public record CustomerDto(
        Guid Id,
        string FullName,
        string Email,
        string IdentityNumber,
        string Role,
        DateTime CreatedAtUtc
    );

}