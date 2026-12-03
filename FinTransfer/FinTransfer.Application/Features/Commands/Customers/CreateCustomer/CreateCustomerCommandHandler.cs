using System.Data;
using System.Data.Common;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Customers;
using FinTransfer.Domain.Enums;
using FinTransfer.Infrastructure.Extensions;
using MediatR;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FinTransfer.Application.Features.Commands.Customers.CreateCustomer;

public sealed record CreateCustomerCommand(
    string FullName,
    string Email,
    string IdentityNumber,
    string Password) : IRequest<Result<CustomerDto>>;

public sealed class CreateCustomerCommandHandler(
    IDbConnection connection,
    IPasswordHasher passwordHasher,
    ILogger<CreateCustomerCommandHandler> logger)
    : IRequestHandler<CreateCustomerCommand, Result<CustomerDto>>
{
    public async Task<Result<CustomerDto>> Handle(
        CreateCustomerCommand request,
        CancellationToken cancellationToken)
    {
        var fullName = request.FullName.Trim();
        var email = request.Email.Trim().ToLowerInvariant();
        var identityNumber = request.IdentityNumber.Trim();

        logger.LogInformation("Creating new customer account. Email: {Email}", email);

        await connection.EnsureOpenAsync(cancellationToken);

        await using var tx = connection is DbConnection asyncConn
            ? await asyncConn.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : (DbTransaction)connection.BeginTransaction(IsolationLevel.ReadCommitted);

        const string checkExistsSql = """
            SELECT 
                EXISTS(SELECT 1 FROM "Customers" WHERE "Email" = @Email) AS "EmailExists",
                EXISTS(SELECT 1 FROM "Customers" WHERE "IdentityNumber" = @IdentityNumber) AS "IdentityExists";
            """;

        var exists = await connection.QuerySingleAsync<(bool EmailExists, bool IdentityExists)>(
            new CommandDefinition(
                checkExistsSql,
                new { Email = email, IdentityNumber = identityNumber },
                transaction: tx,
                cancellationToken: cancellationToken));

        if (exists.EmailExists)
        {
            logger.LogWarning(
                "Customer creation rejected due to duplicate email. Email: {Email}",
                email);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.DuplicateEmail(email);
        }

        if (exists.IdentityExists)
        {
            logger.LogWarning(
                "Customer creation rejected due to duplicate identity number. Email: {Email}",
                email);

            await tx.RollbackAsync(cancellationToken);
            return AppErrors.DuplicateIdentityNumber(identityNumber);
        }

        var customerId = Guid.CreateVersion7();
        var passwordHash = passwordHasher.HashPassword(request.Password);
        var role = UserRole.Customer;
        var now = DateTime.UtcNow;

        const string insertCustomerSql = """
            INSERT INTO "Customers"
                ("Id", "FullName", "Email", "IdentityNumber", "PasswordHash", "Role", "CreatedAt")
            VALUES
                (@Id, @FullName, @Email, @IdentityNumber, @PasswordHash, @Role, @CreatedAt);
            """;

        try
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    insertCustomerSql,
                    new
                    {
                        Id = customerId,
                        FullName = fullName,
                        Email = email,
                        IdentityNumber = identityNumber,
                        PasswordHash = passwordHash,
                        Role = (int)role,
                        CreatedAt = now
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await tx.RollbackAsync(cancellationToken);

            logger.LogWarning(
                ex,
                "Customer creation failed due to concurrent unique constraint violation. Email: {Email}, Constraint: {Constraint}",
                email,
                ex.ConstraintName);

            return ex.ConstraintName?.Contains("IdentityNumber", StringComparison.OrdinalIgnoreCase) == true
                ? AppErrors.DuplicateIdentityNumber(identityNumber)
                : AppErrors.DuplicateEmail(email);
        }

        await tx.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Customer created successfully. CustomerId: {CustomerId}, Email: {Email}, Role: {Role}",
            customerId,
            email,
            role);

        return Result.Success(new CustomerDto(
            Id: customerId,
            FullName: fullName,
            Email: email,
            IdentityNumber: identityNumber,
            Role: role.ToString(),
            CreatedAtUtc: now));
    }
}