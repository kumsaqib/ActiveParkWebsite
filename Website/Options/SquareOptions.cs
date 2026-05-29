namespace ActiveParkWebsite.Options;

public sealed class SquareOptions
{
    public string Environment { get; set; } = "Sandbox";
    public string BaseUrl { get; set; } = "https://connect.squareupsandbox.com";
    public string WebPaymentsSdkUrl { get; set; } = "https://sandbox.web.squarecdn.com/v1/square.js";
    public string ApplicationId { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string LocationId { get; set; } = string.Empty;
    public string ApiVersion { get; set; } = "2026-05-20";
    public string Currency { get; set; } = "USD";
    public string ProductNamePrefix { get; set; } = "ActivePark";
    public string MerchantSupportEmail { get; set; } = string.Empty;
    public bool EnableCoupon { get; set; }
    public Dictionary<string, string> PlanVariationIds { get; set; } = [];
}
