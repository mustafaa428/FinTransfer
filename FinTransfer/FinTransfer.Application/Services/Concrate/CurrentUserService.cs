using FinTransfer.Application.Services.Abstract;
using FinTransfer.Domain.Enums;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace FinTransfer.Application.Services.Concrate;

public sealed class CurrentUserService(IHttpContextAccessor httpContextAccessor) : ICurrentUserService
{
    private ClaimsPrincipal? User => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            var rawId = User?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(rawId, out var userId) ? userId : null;
        }
    }

    public bool IsAdmin => User?.IsInRole(nameof(UserRole.Admin)) == true;
}