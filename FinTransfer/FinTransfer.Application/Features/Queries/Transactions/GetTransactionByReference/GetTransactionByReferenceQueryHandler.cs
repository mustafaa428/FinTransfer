using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Transactions;
using FinTransfer.Infrastructure.Extensions;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Transactions.GetTransactionByReference;

public sealed record GetTransactionByReferenceQuery(string ReferenceNumber)
    : IRequest<Result<TransactionDetailDto>>;

public sealed class GetTransactionByReferenceQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetTransactionByReferenceQueryHandler> logger)
    : IRequestHandler<GetTransactionByReferenceQuery, Result<TransactionDetailDto>>
{
    public async Task<Result<TransactionDetailDto>> Handle(
        GetTransactionByReferenceQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
            return AppErrors.UnauthorizedAccountAccess();

        var requestingUserId = currentUser.UserId.Value;
        var isAdmin = currentUser.IsAdmin;
        var refNum = request.ReferenceNumber.Trim().ToUpperInvariant();

        logger.LogDebug(
            "Fetching transaction details by reference. ReferenceNumber: {ReferenceNumber}, RequestingUserId: {RequestingUserId}, IsAdmin: {IsAdmin}",
            refNum,
            requestingUserId,
            isAdmin);

        await connection.EnsureOpenAsync(cancellationToken);

        const string participantSql = """
            SELECT
                sa."CustomerId" AS "SourceCustomerId",
                ta."CustomerId" AS "TargetCustomerId"
            FROM "Transactions" t
            LEFT JOIN "Accounts" sa ON sa."Id" = t."SourceAccountId"
            LEFT JOIN "Accounts" ta ON ta."Id" = t."TargetAccountId"
            WHERE t."ReferenceNumber" = @ReferenceNumber;
            """;

        var participant = await connection.QueryFirstOrDefaultAsync<(Guid? SourceCustomerId, Guid? TargetCustomerId)?>(
            new CommandDefinition(participantSql, new { ReferenceNumber = refNum }, cancellationToken: cancellationToken));

        if (participant is null)
        {
            logger.LogWarning(
                "Transaction lookup by reference failed because transaction was not found. ReferenceNumber: {ReferenceNumber}, RequestingUserId: {RequestingUserId}",
                refNum,
                requestingUserId);

            return new Error("Transaction.NotFound", $"İşlem bulunamadı: {refNum}", 404);
        }

        var isParticipant =
            participant.Value.SourceCustomerId == requestingUserId ||
            participant.Value.TargetCustomerId == requestingUserId;

        if (!isAdmin && !isParticipant)
        {
            logger.LogWarning(
                "Unauthorized transaction detail access attempt by reference. ReferenceNumber: {ReferenceNumber}, RequestingUserId: {RequestingUserId}",
                refNum,
                requestingUserId);

            return AppErrors.UnauthorizedAccountAccess();
        }

        const string detailSql = """
            SELECT
                t."Id",
                t."ReferenceNumber",
                t."Type",
                t."Status",
                t."Amount",
                t."Currency",
                t."SourceAccountId",
                sa."AccountNumber" AS "SourceAccountNumber",
                sc."FullName" AS "SourceCustomerName",
                t."TargetAccountId",
                ta."AccountNumber" AS "TargetAccountNumber",
                tc."FullName" AS "TargetCustomerName",
                t."Description",
                t."FailureReason",
                t."CreatedAt" AS "CreatedAtUtc",
                t."CompletedAt" AS "CompletedAtUtc"
            FROM "Transactions" t
            LEFT JOIN "Accounts" sa ON sa."Id" = t."SourceAccountId"
            LEFT JOIN "Customers" sc ON sc."Id" = sa."CustomerId"
            LEFT JOIN "Accounts" ta ON ta."Id" = t."TargetAccountId"
            LEFT JOIN "Customers" tc ON tc."Id" = ta."CustomerId"
            WHERE t."ReferenceNumber" = @ReferenceNumber;
            """;

        var detail = await connection.QueryFirstOrDefaultAsync<TransactionDetailDto>(
            new CommandDefinition(detailSql, new { ReferenceNumber = refNum }, cancellationToken: cancellationToken));

        if (detail is null)
            return new Error("Transaction.NotFound", $"İşlem bulunamadı: {refNum}", 404);

        logger.LogDebug(
            "Transaction details retrieved successfully by reference. TransactionId: {TransactionId}, ReferenceNumber: {ReferenceNumber}, Type: {Type}, Status: {Status}",
            detail.Id,
            detail.ReferenceNumber,
            detail.Type,
            detail.Status);

        return Result.Success(detail);
    }
}