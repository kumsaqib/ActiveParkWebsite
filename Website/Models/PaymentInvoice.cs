namespace ActiveParkWebsite.Models;

public sealed class PaymentInvoice
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string TransactionId { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public string PackageName { get; set; } = string.Empty;
    public string PackageDescription { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public DateTimeOffset PaidAt { get; set; } = DateTimeOffset.UtcNow;
    public string BillingAddress { get; set; } = string.Empty;
}
