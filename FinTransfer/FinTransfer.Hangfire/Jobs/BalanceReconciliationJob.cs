using System.Data;
using Dapper;
using Hangfire;

namespace FinTransfer.Hangfire.Jobs;

public sealed class BalanceReconciliationJob(
    IDbConnection connection,
    ILogger<BalanceReconciliationJob> logger)
{
    private sealed record DiscrepancyRow(
        Guid AccountId,
        string AccountNumber,
        decimal AccountBalance,
        decimal LedgerBalance,
        decimal Difference);

    [AutomaticRetry(Attempts = 2)]
    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                a."Id" AS "AccountId",
                a."AccountNumber",
                a."Balance" AS "AccountBalance",
                COALESCE(SUM(
                    CASE le."Direction"
                        WHEN 'Credit' THEN le."Amount"
                        WHEN 'Debit' THEN -le."Amount"
                        ELSE 0
                    END
                ), 0) AS "LedgerBalance",
                a."Balance" - COALESCE(SUM(
                    CASE le."Direction"
                        WHEN 'Credit' THEN le."Amount"
                        WHEN 'Debit' THEN -le."Amount"
                        ELSE 0
                    END
                ), 0) AS "Difference"
            FROM "Accounts" a
            LEFT JOIN "LedgerEntries" le ON le."AccountId" = a."Id"
            GROUP BY a."Id", a."AccountNumber", a."Balance"
            HAVING a."Balance" <> COALESCE(SUM(
                CASE le."Direction"
                    WHEN 'Credit' THEN le."Amount"
                    WHEN 'Debit' THEN -le."Amount"
                    ELSE 0
                END
            ), 0);
            """;

        var discrepancies = (await connection.QueryAsync<DiscrepancyRow>(
            new CommandDefinition(sql, cancellationToken: cancellationToken)))
            .ToList();

        if (discrepancies.Count == 0)
        {
            logger.LogInformation("Bakiye mutabakatı tamamlandı: Tüm hesap bakiyeleri defter kayıtlarıyla birebir uyumlu.");
            return;
        }

        foreach (var item in discrepancies)
        {
            logger.LogCritical(
                "MUTABAKAT UYUŞMAZLIĞI! Hesap: {AccountNumber} ({AccountId}) | Hesap Bakiyesi: {AccountBalance} | Defter Bakiyesi: {LedgerBalance} | Fark: {Difference}",
                item.AccountNumber,
                item.AccountId,
                item.AccountBalance,
                item.LedgerBalance,
                item.Difference);
        }
    }
}