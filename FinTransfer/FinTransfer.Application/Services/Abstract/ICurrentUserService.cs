namespace FinTransfer.Application.Services.Abstract;

public interface ICurrentUserService
{
    Guid? UserId { get; }
    bool IsAdmin { get; }
    bool IsAuthenticated { get; }
}