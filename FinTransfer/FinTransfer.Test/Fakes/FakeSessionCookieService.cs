using FinTransfer.Application.Services.Abstract;

namespace FinTransfer.Test.Fakes;

public sealed class FakeSessionCookieService : ISessionCookieService
{
    public string? CurrentSessionId { get; set; }
    public int SetCallCount { get; private set; }
    public int ClearCallCount { get; private set; }

    public string? GetSessionId() => CurrentSessionId;

    public void SetSessionCookie(string sessionId)
    {
        CurrentSessionId = sessionId;
        SetCallCount++;
    }

    public void ClearSessionCookie()
    {
        CurrentSessionId = null;
        ClearCallCount++;
    }
}