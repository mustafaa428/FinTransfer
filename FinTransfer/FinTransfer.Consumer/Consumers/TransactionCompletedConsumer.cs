using FinTransfer.Application.Services.Abstract;
using FinTransfer.Domain.Events;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace FinTransfer.Consumer.Consumers;

public sealed class TransactionCompletedConsumer(
    IEmailSender emailSender,
    ILogger<TransactionCompletedConsumer> logger)
    : IConsumer<TransactionCompletedEvent>
{
    public async Task Consume(ConsumeContext<TransactionCompletedEvent> context)
    {
        var msg = context.Message;

        if (!string.IsNullOrWhiteSpace(msg.SourceCustomerEmail))
        {
            var subject = $"[FinTransfer] İşlem Dekontu - {msg.ReferenceNumber}";
            var html = BuildReceiptHtml(
                customerName: msg.SourceCustomerName ?? "Değerli Müşterimiz",
                title: msg.TransactionType == "Transfer" ? "Giden Para Transferi Dekontu" : "Para Çekme Dekontu",
                amountText: $"-{msg.Amount:N2} {msg.Currency}",
                amountColor: "#C0392B",
                msg: msg);

            await emailSender.SendHtmlAsync(
                msg.SourceCustomerEmail,
                msg.SourceCustomerName ?? msg.SourceCustomerEmail,
                subject,
                html,
                context.CancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(msg.TargetCustomerEmail))
        {
            var subject = $"[FinTransfer] Hesabınıza Para Girişi - {msg.ReferenceNumber}";
            var html = BuildReceiptHtml(
                customerName: msg.TargetCustomerName ?? "Değerli Müşterimiz",
                title: msg.TransactionType == "Transfer" ? "Gelen Para Transferi Dekontu" : "Para Yatırma Dekontu",
                amountText: $"+{msg.Amount:N2} {msg.Currency}",
                amountColor: "#27AE60",
                msg: msg);

            await emailSender.SendHtmlAsync(
                msg.TargetCustomerEmail,
                msg.TargetCustomerName ?? msg.TargetCustomerEmail,
                subject,
                html,
                context.CancellationToken);
        }

        logger.LogInformation("İşlem dekontu gönderildi. Ref: {ReferenceNumber}, MessageId: {MessageId}",
            msg.ReferenceNumber, context.MessageId);
    }

    private static string BuildReceiptHtml(
        string customerName,
        string title,
        string amountText,
        string amountColor,
        TransactionCompletedEvent msg)
    {
        return $"""
            <div style="font-family: Arial, sans-serif; max-width: 560px; margin: 0 auto; border: 1px solid #e5e7eb; border-radius: 8px; padding: 24px; background-color: #ffffff;">
                <h2 style="margin-top: 0; color: #111827;">{title}</h2>
                <p style="color: #4b5563;">Merhaba <strong>{customerName}</strong>,</p>
                <p style="color: #4b5563;">FinTransfer üzerinden gerçekleştirilen işleminizin detayları aşağıdadır:</p>
                
                <div style="background-color: #f9fafb; border-radius: 6px; padding: 16px; margin: 16px 0;">
                    <p style="margin: 4px 0;"><strong>Referans No:</strong> {msg.ReferenceNumber}</p>
                    <p style="margin: 4px 0;"><strong>İşlem Türü:</strong> {msg.TransactionType}</p>
                    <p style="margin: 4px 0;"><strong>Tutar:</strong> <span style="color: {amountColor}; font-weight: bold;">{amountText}</span></p>
                    {(msg.SourceAccountNumber is not null ? $"<p style=\"margin: 4px 0;\"><strong>Gönderici Hesap:</strong> {msg.SourceAccountNumber}</p>" : "")}
                    {(msg.TargetAccountNumber is not null ? $"<p style=\"margin: 4px 0;\"><strong>Alıcı Hesap:</strong> {msg.TargetAccountNumber}</p>" : "")}
                    {(!string.IsNullOrWhiteSpace(msg.Description) ? $"<p style=\"margin: 4px 0;\"><strong>Açıklama:</strong> {msg.Description}</p>" : "")}
                    <p style="margin: 4px 0;"><strong>Tarih (UTC):</strong> {msg.OccurredAtUtc:dd.MM.yyyy HH:mm:ss}</p>
                </div>

                <p style="font-size: 12px; color: #9ca3af; margin-bottom: 0;">Bu e-posta FinTransfer bildirim servisi tarafından otomatik olarak oluşturulmuştur.</p>
            </div>
            """;
    }
}