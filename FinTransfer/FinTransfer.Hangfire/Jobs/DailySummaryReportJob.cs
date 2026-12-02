using System.Data;
using Dapper;
using FinTransfer.Application.Services.Abstract;
using FinTransfer.Domain.Enums;
using Hangfire;

namespace FinTransfer.Hangfire.Jobs;

public sealed class DailySummaryReportJob(
    IDbConnection connection,
    IEmailSender emailSender,
    ILogger<DailySummaryReportJob> logger)
{
    private sealed record SummaryRow(
        string Currency,
        long TotalCount,
        decimal TotalDeposit,
        decimal TotalWithdrawal,
        decimal TotalTransfer);

    [AutomaticRetry(Attempts = 3)]
    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = DateTime.UtcNow;
        var sinceUtc = nowUtc.AddDays(-1);

        const string sql = """
            SELECT
                "Currency",
                COUNT(*) AS "TotalCount",
                COALESCE(SUM(CASE WHEN "Type" = @DepositType THEN "Amount" ELSE 0 END), 0) AS "TotalDeposit",
                COALESCE(SUM(CASE WHEN "Type" = @WithdrawalType THEN "Amount" ELSE 0 END), 0) AS "TotalWithdrawal",
                COALESCE(SUM(CASE WHEN "Type" = @TransferType THEN "Amount" ELSE 0 END), 0) AS "TotalTransfer"
            FROM "Transactions"
            WHERE "CreatedAt" >= @SinceUtc
              AND "Status" = @CompletedStatus
            GROUP BY "Currency"
            ORDER BY "Currency";
            """;

        var rows = (await connection.QueryAsync<SummaryRow>(
            new CommandDefinition(sql, new
            {
                SinceUtc = sinceUtc,
                DepositType = nameof(TransactionType.Deposit),
                WithdrawalType = nameof(TransactionType.Withdrawal),
                TransferType = nameof(TransactionType.Transfer),
                CompletedStatus = nameof(TransactionStatus.Completed)
            }, cancellationToken: cancellationToken)))
            .ToList();

        var tableRows = rows.Count == 0
            ? "<tr><td colspan='5' style='padding:10px;text-align:center;color:#6b7280;'>Son 24 saatte işlem gerçekleşmedi.</td></tr>"
            : string.Join("", rows.Select(r => $"""
                <tr>
                    <td style="padding:8px;border-bottom:1px solid #e5e7eb;"><strong>{r.Currency}</strong></td>
                    <td style="padding:8px;border-bottom:1px solid #e5e7eb;">{r.TotalCount}</td>
                    <td style="padding:8px;border-bottom:1px solid #e5e7eb;color:#27AE60;">{r.TotalDeposit:N2}</td>
                    <td style="padding:8px;border-bottom:1px solid #e5e7eb;color:#C0392B;">{r.TotalWithdrawal:N2}</td>
                    <td style="padding:8px;border-bottom:1px solid #e5e7eb;color:#2563EB;">{r.TotalTransfer:N2}</td>
                </tr>
                """));

        var html = $"""
            <div style="font-family: Arial, sans-serif; max-width: 640px; margin: 0 auto; border: 1px solid #e5e7eb; border-radius: 8px; padding: 24px;">
                <h2 style="margin-top:0;color:#111827;">FinTransfer Günlük İşlem Özeti</h2>
                <p style="color:#4b5563;">Rapor Aralığı: <strong>{sinceUtc:dd.MM.yyyy HH:mm} - {nowUtc:dd.MM.yyyy HH:mm} (UTC)</strong></p>
                <table style="width:100%;border-collapse:collapse;margin-top:16px;font-size:14px;">
                    <thead>
                        <tr style="background-color:#f3f4f6;text-align:left;">
                            <th style="padding:8px;">Para Birimi</th>
                            <th style="padding:8px;">Adet</th>
                            <th style="padding:8px;">Yatırma</th>
                            <th style="padding:8px;">Çekme</th>
                            <th style="padding:8px;">Transfer</th>
                        </tr>
                    </thead>
                    <tbody>{tableRows}</tbody>
                </table>
            </div>
            """;

        await emailSender.SendHtmlAsync(
            toEmail: "admin@fintransfer.local",
            toName: "FinTransfer Sistem Yöneticisi",
            subject: $"[FinTransfer] Günlük Finansal Özet Raporu ({nowUtc:dd.MM.yyyy})",
            htmlBody: html,
            cancellationToken: cancellationToken);

        logger.LogInformation("Günlük özet raporu gönderildi.");
    }
}