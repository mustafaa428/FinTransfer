using System;
using System.Collections.Generic;
using System.Text;

namespace FinTransfer.Application.Services.Abstract
{
    public interface IEmailSender
    {
        Task SendHtmlAsync(string toEmail, string toName, string subject, string htmlBody, CancellationToken cancellationToken = default);
    }
}
