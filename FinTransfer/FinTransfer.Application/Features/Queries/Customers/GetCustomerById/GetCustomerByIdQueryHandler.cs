using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Customers;
using FinTransfer.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Customers.GetCustomerById;

public sealed record GetCustomerByIdQuery(Guid CustomerId) : IRequest<Result<CustomerDto>>;

public sealed class GetCustomerByIdQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetCustomerByIdQueryHandler> logger)
    : IRequestHandler<GetCustomerByIdQuery, Result<CustomerDto>>
{
    public async Task<Result<CustomerDto>> Handle(
        GetCustomerByIdQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;

        logger.LogDebug(
            "Fetching customer details. TargetCustomerId: {CustomerId}, RequestingUserId: {RequestingUserId}, IsAdmin: {IsAdmin}",
            request.CustomerId,
            requestingUserId,
            isAdmin);

        if (!isAdmin && request.CustomerId != requestingUserId)
        {
            logger.LogWarning(
                "Unauthorized customer profile access attempt. TargetCustomerId: {CustomerId}, RequestingUserId: {RequestingUserId}",
                request.CustomerId,
                requestingUserId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        const string sql = """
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

        var customer = await connection.QueryFirstOrDefaultAsync<CustomerDto>(
            new CommandDefinition(sql, new
            {
                request.CustomerId,
                AdminRole = (int)UserRole.Admin,
                AdminRoleName = nameof(UserRole.Admin),
                CustomerRoleName = nameof(UserRole.Customer)
            }, cancellationToken: cancellationToken));

        if (customer is null)
        {
            logger.LogWarning(
                "Customer lookup failed because customer was not found. CustomerId: {CustomerId}",
                request.CustomerId);

            return AppErrors.CustomerNotFound(request.CustomerId);
        }

        logger.LogDebug(
            "Customer details retrieved successfully. CustomerId: {CustomerId}, Email: {Email}, Role: {Role}",
            customer.Id,
            customer.Email,
            customer.Role);

        return Result.Success(customer);
    }
}