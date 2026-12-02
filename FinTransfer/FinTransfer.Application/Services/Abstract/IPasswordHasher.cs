using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Application.Services.Abstract
{
    public interface IPasswordHasher
    {
        string HashPassword(string password);
        bool VerifyPassword(string password, string encodedHash);
    }
}
