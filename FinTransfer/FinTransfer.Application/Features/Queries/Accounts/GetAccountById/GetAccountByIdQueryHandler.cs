using System.Data;
using Dapper;
using FinTransfer.Application.Errors;
using FinTransfer.Core.Results;
using FinTransfer.Domain.Dtos.Accounts;
using MediatR;

namespace FinTransfer.Application.Features.Queries.Accounts.GetAccountById;

public sealed record GetAccountByIdQuery(Guid AccountId) : IRequest<Result<AccountDto>>;

public sealed class GetAccountByIdQueryHandler(IDbConnection connection)
    : IRequestHandler<GetAccountByIdQuery, Result<AccountDto>>
{
    public async Task<Result<AccountDto>> Handle(
        GetAccountByIdQuery request,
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
            WHERE a."Id" = @AccountId;
            """;

        var account = await connection.QueryFirstOrDefaultAsync<AccountDto>(
            new CommandDefinition(sql, new { request.AccountId }, cancellationToken: cancellationToken));

        if (account is null)
            return AppErrors.AccountNotFound(request.AccountId);

        return account;
    }
}