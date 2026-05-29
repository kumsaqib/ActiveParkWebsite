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
        if (!IsConfigured())
        {
            logger.LogWarning("Support email is not configured. Request from {Email}: {Notes}", request.Email, request.Notes);
            return;
        }

        using var client = CreateClient();

        using var supportMessage = new MailMessage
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

        supportMessage.To.Add(_options.ToEmail);
        supportMessage.ReplyToList.Add(new MailAddress(request.Email, request.FullName));

        using var customerMessage = new MailMessage
        {
            From = new MailAddress(_options.FromEmail, _options.FromName),
            Subject = "We received your Active Park support request",
            Body = $"""
                   Hi {request.FullName},

                   Thanks for contacting Active Park support. We received your message and our team will get back to you shortly.

                   Your message:
                   {request.Notes}

                   Regards,
                   Active Park Support
                   """,
            IsBodyHtml = false
        };

        customerMessage.To.Add(new MailAddress(request.Email, request.FullName));
        customerMessage.ReplyToList.Add(new MailAddress(_options.ToEmail, _options.FromName));

        await client.SendMailAsync(supportMessage, cancellationToken);
        await client.SendMailAsync(customerMessage, cancellationToken);
    }

    public async Task SendPaymentInvoiceAsync(PaymentInvoice invoice, CancellationToken cancellationToken)
    {
        if (!IsConfigured())
        {
            logger.LogWarning("Payment invoice email is not configured. Invoice {InvoiceNumber} for {Email}", invoice.InvoiceNumber, invoice.CustomerEmail);
            return;
        }

        using var client = CreateClient();
        using var message = new MailMessage
        {
            From = new MailAddress(_options.FromEmail, _options.FromName),
            Subject = $"ActivePark invoice {invoice.InvoiceNumber}",
            Body = $"""
                   <div style="font-family:Segoe UI,Arial,sans-serif;color:#1f2d3a;line-height:1.6;max-width:640px">
                     <h2 style="margin:0 0 12px;color:#224259">Payment received</h2>
                     <p>Hi {WebUtility.HtmlEncode(invoice.CustomerName)},</p>
                     <p>Thank you for your ActivePark payment. Your invoice PDF is attached for your records.</p>
                     <table style="border-collapse:collapse;width:100%;margin:18px 0">
                       <tr><td style="padding:8px;border-bottom:1px solid #dbe5ec"><strong>Invoice</strong></td><td style="padding:8px;border-bottom:1px solid #dbe5ec">{WebUtility.HtmlEncode(invoice.InvoiceNumber)}</td></tr>
                       <tr><td style="padding:8px;border-bottom:1px solid #dbe5ec"><strong>Package</strong></td><td style="padding:8px;border-bottom:1px solid #dbe5ec">{WebUtility.HtmlEncode(invoice.PackageName)}</td></tr>
                       <tr><td style="padding:8px;border-bottom:1px solid #dbe5ec"><strong>Amount</strong></td><td style="padding:8px;border-bottom:1px solid #dbe5ec">{invoice.Currency} {invoice.Amount:0.00}</td></tr>
                       <tr><td style="padding:8px;border-bottom:1px solid #dbe5ec"><strong>Payment Reference</strong></td><td style="padding:8px;border-bottom:1px solid #dbe5ec">{WebUtility.HtmlEncode(invoice.OrderId)}</td></tr>
                     </table>
                     <p>If you have any billing questions, reply to this email and our support team will help.</p>
                     <p style="margin-top:22px">Regards,<br />ActivePark Support</p>
                   </div>
                   """,
            IsBodyHtml = true
        };

        message.To.Add(new MailAddress(invoice.CustomerEmail, invoice.CustomerName));
        message.ReplyToList.Add(new MailAddress(_options.ToEmail, _options.FromName));

        var pdf = InvoicePdfGenerator.Create(invoice);
        var stream = new MemoryStream(pdf);
        var attachment = new Attachment(stream, $"ActivePark-Invoice-{invoice.InvoiceNumber}.pdf", "application/pdf");
        message.Attachments.Add(attachment);

        await client.SendMailAsync(message, cancellationToken);
    }

    private bool IsConfigured()
    {
        return !string.IsNullOrWhiteSpace(_options.SmtpHost) &&
               !string.IsNullOrWhiteSpace(_options.ToEmail) &&
               !string.IsNullOrWhiteSpace(_options.FromEmail);
    }

    private SmtpClient CreateClient()
    {
        var client = new SmtpClient(_options.SmtpHost, _options.SmtpPort)
        {
            EnableSsl = _options.UseSsl
        };

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            client.Credentials = new NetworkCredential(_options.Username, _options.Password);
        }

        return client;
    }
}
