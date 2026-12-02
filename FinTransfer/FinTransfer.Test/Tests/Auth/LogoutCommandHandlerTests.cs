using FinTransfer.Application.Features.Commands.Auth.Logout;
using FinTransfer.Core.Constans;
using FinTransfer.Domain.Dtos.Auth;
using FinTransfer.Test.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinTransfer.Test.Tests.Auth;

public class LogoutCommandHandlerTests
{
    [Fact]
    public async Task Handle_ValidSessionInCookie_ShouldRemoveSessionFromRedisClearCookieAndReturnSuccess()
    {
        // Arrange
        var fakeRedis = new FakeRedisCacheService();
        var fakeCookie = new FakeSessionCookieService();
        var sessionId = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
        var sessionKey = RedisKeys.GetSessionKey(sessionId);

        fakeCookie.SetSessionCookie(sessionId);

        await fakeRedis.SetAsync(
            sessionKey,
            new UserSessionDto(
                CustomerId: Guid.CreateVersion7(),
                FullName: "Mustafa Arslan",
                Email: "mustafa@fintransfer.com",
                Role: "Admin",
                CreatedAtUtc: DateTime.UtcNow),
            SessionConstants.SessionDuration);

        Assert.True(await fakeRedis.ExistsAsync(sessionKey));

        var handler = new LogoutCommandHandler(
            fakeRedis,
            fakeCookie,
            NullLogger<LogoutCommandHandler>.Instance);

        // Act
        var result = await handler.Handle(new LogoutCommand(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(await fakeRedis.ExistsAsync(sessionKey));
        Assert.Equal(1, fakeCookie.ClearCallCount);
        Assert.Null(fakeCookie.CurrentSessionId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handle_NullOrWhitespaceSessionInCookie_ShouldClearCookieAndReturnSuccessWithoutTouchingExistingSessions(string? sessionId)
    {
        // Arrange
        var fakeRedis = new FakeRedisCacheService();
        var fakeCookie = new FakeSessionCookieService { CurrentSessionId = sessionId };
        var activeSessionKey = RedisKeys.GetSessionKey("active-session-id");
        await fakeRedis.SetAsync(activeSessionKey, "active", TimeSpan.FromMinutes(30));

        var handler = new LogoutCommandHandler(
            fakeRedis,
            fakeCookie,
            NullLogger<LogoutCommandHandler>.Instance);

        // Act
        var result = await handler.Handle(new LogoutCommand(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.True(await fakeRedis.ExistsAsync(activeSessionKey));
        Assert.Equal(1, fakeCookie.ClearCallCount);
        Assert.Null(fakeCookie.CurrentSessionId);
    }

    [Fact]
    public async Task Handle_NonExistentSessionIdInCookie_ShouldClearCookieAndReturnSuccessIdempotently()
    {
        // Arrange
        var fakeRedis = new FakeRedisCacheService();
        var fakeCookie = new FakeSessionCookieService();
        fakeCookie.SetSessionCookie("non-existent-session-token");

        var handler = new LogoutCommandHandler(
            fakeRedis,
            fakeCookie,
            NullLogger<LogoutCommandHandler>.Instance);

        // Act
        var result = await handler.Handle(new LogoutCommand(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(1, fakeCookie.ClearCallCount);
        Assert.Null(fakeCookie.CurrentSessionId);
    }
}