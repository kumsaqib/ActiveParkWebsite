using ActiveParkWebsite.Models;

namespace ActiveParkWebsite.Services;

public interface IEmailSender
{
    Task SendSupportRequestAsync(SupportRequest request, CancellationToken cancellationToken);
    Task SendPaymentInvoiceAsync(PaymentInvoice invoice, CancellationToken cancellationToken);
}
