using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Customers;
using FinTransfer.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FinTransfer.Application.Features.Commands.Customers.UpdateCustomer;

public sealed record UpdateCustomerCommand(
    Guid CustomerId,
    string FullName,
    string Email) : IRequest<Result<CustomerDto>>;

public sealed class UpdateCustomerCommandHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<UpdateCustomerCommandHandler> logger)
    : IRequestHandler<UpdateCustomerCommand, Result<CustomerDto>>
{
    public async Task<Result<CustomerDto>> Handle(
        UpdateCustomerCommand request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;

        logger.LogInformation(
            "Updating customer profile. TargetCustomerId: {CustomerId}, RequestingUserId: {RequestingUserId}, IsAdmin: {IsAdmin}",
            request.CustomerId,
            requestingUserId,
            isAdmin);

        if (!isAdmin && request.CustomerId != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized customer profile update attempt. TargetCustomerId: {CustomerId}, RequestingUserId: {RequestingUserId}",
                request.CustomerId,
                requestingUserId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        const string getCustomerSql = """
            SELECT 
                "Id",
                "FullName",
                "Email",
                "IdentityNumber",
                CASE "Role"
                    WHEN @AdminRole THEN @AdminRoleName
                    ELSE @CustomerRoleName
                END AS "Role",
                "CreatedAt" AS "CreatedAtUtc"
            FROM "Customers"
            WHERE "Id" = @CustomerId;
            """;

        var existing = await connection.QueryFirstOrDefaultAsync<CustomerDto>(
            new CommandDefinition(getCustomerSql, new
            {
                request.CustomerId,
                AdminRole = (int)UserRole.Admin,
                AdminRoleName = nameof(UserRole.Admin),
                CustomerRoleName = nameof(UserRole.Customer)
            }, cancellationToken: cancellationToken));

        if (existing is null)
        {
            logger.LogWarning(
                "Customer profile update failed because customer was not found. CustomerId: {CustomerId}",
                request.CustomerId);

            return AppErrors.CustomerNotFound(request.CustomerId);
        }

        var fullName = request.FullName.Trim();
        var email = request.Email.Trim().ToLowerInvariant();
        var fullNameChanged = !string.Equals(existing.FullName, fullName, StringComparison.Ordinal);
        var emailChanged = !string.Equals(existing.Email, email, StringComparison.OrdinalIgnoreCase);

        if (!fullNameChanged && !emailChanged)
        {
            logger.LogDebug(
                "Customer profile update skipped (no changes detected). CustomerId: {CustomerId}",
                existing.Id);

            return Result.Success(existing);
        }

        if (emailChanged)
        {
            const string emailExistsSql = """
                SELECT EXISTS(
                    SELECT 1 FROM "Customers" 
                    WHERE "Email" = @Email AND "Id" <> @CustomerId
                );
                """;

            var emailTaken = await connection.ExecuteScalarAsync<bool>(
                new CommandDefinition(emailExistsSql, new { Email = email, request.CustomerId }, cancellationToken: cancellationToken));

            if (emailTaken)
            {
                logger.LogWarning(
                    "Customer profile update rejected due to duplicate email. CustomerId: {CustomerId}, NewEmail: {NewEmail}",
                    request.CustomerId,
                    email);

                return AppErrors.DuplicateEmail(email);
            }
        }

        var now = DateTime.UtcNow;

        const string updateSql = """
            UPDATE "Customers"
            SET "FullName" = @FullName,
                "Email" = @Email,
                "UpdatedAt" = @UpdatedAt
            WHERE "Id" = @CustomerId;
            """;

        try
        {
            await connection.ExecuteAsync(
                new CommandDefinition(updateSql, new
                {
                    FullName = fullName,
                    Email = email,
                    UpdatedAt = now,
                    request.CustomerId
                }, cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            logger.LogWarning(
                ex,
                "Customer profile update failed due to database unique constraint violation. CustomerId: {CustomerId}, NewEmail: {NewEmail}",
                request.CustomerId,
                email);

            return AppErrors.DuplicateEmail(email);
        }

        logger.LogInformation(
            "Customer profile updated successfully. CustomerId: {CustomerId}, EmailChanged: {EmailChanged}, UpdatedBy: {RequestingUserId}",
            existing.Id,
            emailChanged,
            requestingUserId);

        return Result.Success(existing with
        {
            FullName = fullName,
            Email = email
        });
    }
}