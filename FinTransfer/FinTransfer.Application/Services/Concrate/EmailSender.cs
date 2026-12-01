using System.Net.Mail;
using FinTransfer.Application.Services.Abstract;
using Microsoft.Extensions.Configuration;

namespace FinTransfer.Application.Services.Concrate;


public sealed class EmailSender(IConfiguration configuration) : IEmailSender
{
    public async Task SendHtmlAsync(
        string toEmail,
        string toName,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken = default)
    {
        var host = configuration["SMTP_HOST"] ?? configuration["Smtp:Host"] ?? "localhost";
        var port = int.TryParse(configuration["SMTP_PORT"] ?? configuration["Smtp:Port"], out var parsedPort) ? parsedPort : 1025;
        var fromEmail = configuration["SMTP_FROM_EMAIL"] ?? configuration["Smtp:FromEmail"] ?? "noreply@fintransfer.local";
        var fromName = configuration["SMTP_FROM_NAME"] ?? configuration["Smtp:FromName"] ?? "FinTransfer Bildirim";

        using var message = new MailMessage
        {
            From = new MailAddress(fromEmail, fromName),
            Subject = subject,
            Body = htmlBody,
            IsBodyHtml = true
        };

        message.To.Add(new MailAddress(toEmail, toName));

        using var client = new SmtpClient(host, port)
        {
            EnableSsl = false,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };

        await client.SendMailAsync(message, cancellationToken);
    }
}