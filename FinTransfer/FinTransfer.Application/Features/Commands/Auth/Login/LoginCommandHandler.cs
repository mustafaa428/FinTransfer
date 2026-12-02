using System.Data;
using System.Security.Cryptography;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Rows;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Constans;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Auth;
using FinTransfer.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Commands.Auth.Login;

public sealed record LoginCommand(
    string Email,
    string Password) : IRequest<Result<CurrentUserDto>>;

public sealed class LoginCommandHandler(
    IDbConnection connection,
    IPasswordHasher passwordHasher,
    IRedisCacheService redisCache,
    ISessionCookieService sessionCookieService,
    ILogger<LoginCommandHandler> logger)
    : IRequestHandler<LoginCommand, Result<CurrentUserDto>>
{

    public async Task<Result<CurrentUserDto>> Handle(
        LoginCommand request,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim().ToLowerInvariant();

        logger.LogInformation("Login attempt started for Email: {Email}", email);

        const string sql = """
            SELECT 
                "Id",
                "FullName",
                "Email",
                "PasswordHash",
                "Role"
            FROM "Customers"
            WHERE "Email" = @Email;
            """;

        var customer = await connection.QueryFirstOrDefaultAsync<CustomerAuthRow>(
            new CommandDefinition(sql, new { Email = email }, cancellationToken: cancellationToken));

        if (customer is null || !passwordHasher.VerifyPassword(request.Password, customer.PasswordHash))
        {
            logger.LogWarning(
                "Login failed due to invalid credentials for Email: {Email}, CustomerFound: {CustomerFound}",
                email,
                customer is not null);

            return AppErrors.InvalidCredentials();
        }

        var sessionBytes = RandomNumberGenerator.GetBytes(32);
        var sessionId = Convert.ToHexString(sessionBytes).ToLowerInvariant();
        var roleName = customer.Role.ToString();

        var sessionPayload = new UserSessionDto(
            CustomerId: customer.Id,
            FullName: customer.FullName,
            Email: customer.Email,
            Role: roleName,
            CreatedAtUtc: DateTime.UtcNow);

        var saved = await redisCache.SetAsync(
            RedisKeys.SetSessionKey(sessionId),
            sessionPayload,
            SessionConstants.SessionDuration);

        if (!saved)
        {
            logger.LogError(
                "Failed to persist session in Redis during login. CustomerId: {CustomerId}, Email: {Email}",
                customer.Id,
                customer.Email);

            return AppErrors.SessionCreationFailed();
        }

        sessionCookieService.SetSessionCookie(sessionId);

        logger.LogInformation(
            "User logged in successfully. CustomerId: {CustomerId}, Email: {Email}, Role: {Role}",
            customer.Id,
            customer.Email,
            roleName);

        return Result.Success(new CurrentUserDto(
            CustomerId: customer.Id,
            FullName: customer.FullName,
            Email: customer.Email,
            Role: roleName));
    }
}