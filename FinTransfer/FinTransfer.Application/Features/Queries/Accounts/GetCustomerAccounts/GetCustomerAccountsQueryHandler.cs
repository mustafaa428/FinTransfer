using System.Data;
using Dapper;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Accounts;
using MediatR;

namespace FinTransfer.Application.Features.Queries.Accounts.GetCustomerAccounts;

public sealed record GetCustomerAccountsQuery(Guid CustomerId) : IRequest<Result<IReadOnlyList<AccountDto>>>;

public sealed class GetCustomerAccountsQueryHandler(IDbConnection connection)
    : IRequestHandler<GetCustomerAccountsQuery, Result<IReadOnlyList<AccountDto>>>
{
    public async Task<Result<IReadOnlyList<AccountDto>>> Handle(
        GetCustomerAccountsQuery request,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                a."Id",
                a."CustomerId",
                c."FullName" AS "CustomerFullName",
                a."AccountNumber",
                a."Balance",
                a."Currency",
                a."Status",
                a."CreatedAt",
                a."UpdatedAt"
            FROM "Accounts" a
            INNER JOIN "Customers" c ON c."Id" = a."CustomerId"
            WHERE a."CustomerId" = @CustomerId
            ORDER BY a."CreatedAt" ASC;
            """;

        var accounts = (await connection.QueryAsync<AccountDto>(
            new CommandDefinition(sql, new { request.CustomerId }, cancellationToken: cancellationToken)))
            .ToList();

        return accounts;
    }
}