using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Core.Helpers;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Common;
using FinTransfer.Domain.Dtos.Customers;
using FinTransfer.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Application.Features.Queries.Customers.GetCustomers;

public sealed record GetCustomersQuery(
    string? Search = null,
    int PageNumber = 1,
    int PageSize = 20) : IRequest<Result<PagedResultDto<CustomerDto>>>;

public sealed class GetCustomersQueryHandler(
    IDbConnection connection,
    ICurrentUserService currentUser,
    ILogger<GetCustomersQueryHandler> logger)
    : IRequestHandler<GetCustomersQuery, Result<PagedResultDto<CustomerDto>>>
{
    public async Task<Result<PagedResultDto<CustomerDto>>> Handle(
        GetCustomersQuery request,
        CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || !currentUser.IsAdmin)
            return AppErrors.UnauthorizedAccountAccess();

        var hasSearchFilter = !string.IsNullOrWhiteSpace(request.Search);
        var searchPattern = hasSearchFilter
            ? $"%{EscapeLikePattern(TurkishTextHelper.NormalizeCase(request.Search!.Trim()))}%"
            : null;

        logger.LogDebug(
            "Fetching customer list. HasSearchFilter: {HasSearchFilter}, PageNumber: {PageNumber}, PageSize: {PageSize}",
            hasSearchFilter,
            request.PageNumber,
            request.PageSize);

        var offset = (request.PageNumber - 1) * request.PageSize;

        const string sql = """
            SELECT COUNT(*)::int
            FROM "Customers"
            WHERE (@Search::text IS NULL
                OR TRANSLATE(LOWER("FullName"), 'İIı', 'iii') LIKE @Search::text ESCAPE '\'
                OR TRANSLATE(LOWER("Email"), 'İIı', 'iii') LIKE @Search::text ESCAPE '\'
                OR "IdentityNumber" LIKE @Search::text ESCAPE '\');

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
            WHERE (@Search::text IS NULL
                OR TRANSLATE(LOWER("FullName"), 'İIı', 'iii') LIKE @Search::text ESCAPE '\'
                OR TRANSLATE(LOWER("Email"), 'İIı', 'iii') LIKE @Search::text ESCAPE '\'
                OR "IdentityNumber" LIKE @Search::text ESCAPE '\')
            ORDER BY "CreatedAt" DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        await using var multi = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, new
            {
                Search = searchPattern,
                Offset = offset,
                request.PageSize,
                AdminRole = (int)UserRole.Admin,
                AdminRoleName = nameof(UserRole.Admin),
                CustomerRoleName = nameof(UserRole.Customer)
            }, cancellationToken: cancellationToken));

        var totalCount = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<CustomerDto>()).ToList();

        logger.LogDebug(
            "Customer list retrieved successfully. TotalCount: {TotalCount}, ReturnedCount: {ReturnedCount}, PageNumber: {PageNumber}",
            totalCount,
            items.Count,
            request.PageNumber);

        return Result.Success(new PagedResultDto<CustomerDto>(
            Items: items,
            TotalCount: totalCount,
            PageNumber: request.PageNumber,
            PageSize: request.PageSize));
    }

    private static string EscapeLikePattern(string input) =>
        input
            .Replace(@"\", @"\\")
            .Replace("%", @"\%")
            .Replace("_", @"\_");
}