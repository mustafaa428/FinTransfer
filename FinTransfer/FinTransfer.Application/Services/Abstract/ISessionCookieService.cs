using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Application.Services.Abstract
{
    public interface ISessionCookieService
    {
        string? GetSessionId();
        void SetSessionCookie(string sessionId);
        void ClearSessionCookie();
    }
}
