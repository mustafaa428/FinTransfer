using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Constans;
using FinTransfer.Domain.Dtos.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace FinTransfer.WebAPI.Authentication;

public sealed class RedisSessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IRedisCacheService redisCache)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "RedisSession";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(SessionConstants.CookieName, out var sessionId)
            || string.IsNullOrWhiteSpace(sessionId))
        {
            return AuthenticateResult.NoResult();
        }

        var redisKey = RedisKeys.GetSessionKey(sessionId);
        var session = await redisCache.GetAsync<UserSessionDto>(redisKey);

        if (session is null)
        {
            Response.Cookies.Delete(SessionConstants.CookieName);
            return AuthenticateResult.Fail("Oturum süresi dolmuş veya geçersiz.");
        }

        await redisCache.ExpireAsync(redisKey, SessionConstants.SessionDuration);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, session.CustomerId.ToString()),
            new Claim(ClaimTypes.Name, session.FullName),
            new Claim(ClaimTypes.Email, session.Email),
            new Claim(ClaimTypes.Role, session.Role)
        };

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);

        return AuthenticateResult.Success(ticket);
    }
}