namespace ActiveParkWebsite.Options;

public sealed class PayPalOptions
{
    public string Environment { get; set; } = "Sandbox";
    public string BaseUrl { get; set; } = "https://api-m.sandbox.paypal.com";
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string Currency { get; set; } = "USD";
}
