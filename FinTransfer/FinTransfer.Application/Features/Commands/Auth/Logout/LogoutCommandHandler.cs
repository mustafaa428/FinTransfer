using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Constans;
using FinTransfer.Core.Results;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Commands.Auth.Logout;

public sealed record LogoutCommand : IRequest<Result>;

public sealed class LogoutCommandHandler(
    IRedisCacheService redisCache,
    ISessionCookieService sessionCookieService,
    ILogger<LogoutCommandHandler> logger)
    : IRequestHandler<LogoutCommand, Result>
{
    public async Task<Result> Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        var sessionId = sessionCookieService.GetSessionId();

        if (string.IsNullOrWhiteSpace(sessionId))
        {
            sessionCookieService.ClearSessionCookie();
            logger.LogInformation("Logout requested without an active session identifier.");
            return Result.Success();
        }

        await redisCache.RemoveAsync(RedisKeys.GetSessionKey(sessionId));
        sessionCookieService.ClearSessionCookie();

        logger.LogInformation(
            "User session terminated during logout. sessionId: {SessionId}",
            sessionId);

        return Result.Success();
    }
}