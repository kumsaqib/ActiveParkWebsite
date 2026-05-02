using System.Net;
using System.Net.Mail;
using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Services;

public sealed class SmtpEmailSender(IOptions<SupportEmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly SupportEmailOptions _options = options.Value;

    public async Task SendSupportRequestAsync(SupportRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.SmtpHost) ||
            string.IsNullOrWhiteSpace(_options.ToEmail) ||
            string.IsNullOrWhiteSpace(_options.FromEmail))
        {
            logger.LogWarning("Support email is not configured. Request from {Email}: {Notes}", request.Email, request.Notes);
            return;
        }

        using var message = new MailMessage
        {
            From = new MailAddress(_options.FromEmail, _options.FromName),
            Subject = $"ActivePark support request from {request.FullName}",
            Body = $"""
                   Name: {request.FullName}
                   Email: {request.Email}

                   Notes:
                   {request.Notes}
                   """,
            IsBodyHtml = false
        };

        message.To.Add(_options.ToEmail);
        message.ReplyToList.Add(new MailAddress(request.Email, request.FullName));

        using var client = new SmtpClient(_options.SmtpHost, _options.SmtpPort)
        {
            EnableSsl = _options.UseSsl
        };

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            client.Credentials = new NetworkCredential(_options.Username, _options.Password);
        }

        await client.SendMailAsync(message, cancellationToken);
    }
}
