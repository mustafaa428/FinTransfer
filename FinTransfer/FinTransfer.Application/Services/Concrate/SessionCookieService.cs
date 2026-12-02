using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Constans;
using Microsoft.AspNetCore.Http;

namespace FinTransfer.WebAPI.Services.Concrate;

public sealed class SessionCookieService(IHttpContextAccessor httpContextAccessor) : ISessionCookieService
{
    public string? GetSessionId()
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null)
            return null;

        return context.Request.Cookies.TryGetValue(SessionConstants.CookieName, out var sessionId)
            ? sessionId
            : null;
    }

    public void SetSessionCookie(string sessionId)
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null)
            return;

        context.Response.Cookies.Append(SessionConstants.CookieName, sessionId, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true
        });
    }

    public void ClearSessionCookie()
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null)
            return;

        context.Response.Cookies.Delete(SessionConstants.CookieName, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/"
        });
    }
}