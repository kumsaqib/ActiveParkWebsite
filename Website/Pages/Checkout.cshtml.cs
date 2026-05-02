using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using ActiveParkWebsite.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Pages;

public class CheckoutModel(
    IOptions<List<ParkingPackage>> packageOptions,
    IOptions<PayPalOptions> payPalOptions,
    PayPalClient payPalClient) : PageModel
{
    private readonly PayPalOptions _payPalOptions = payPalOptions.Value;

    public ParkingPackage? SelectedPackage { get; private set; }
    public string? PayPalClientToken { get; private set; }
    public string? PayPalSetupError { get; private set; }
    public string PayPalClientId => _payPalOptions.ClientId;
    public string Currency => _payPalOptions.Currency;
    public bool IsPayPalConfigured => HasValue(_payPalOptions.ClientId) &&
                                      HasValue(_payPalOptions.ClientSecret) &&
                                      !string.IsNullOrWhiteSpace(PayPalClientToken);

    public async Task<IActionResult> OnGetAsync(string packageId, CancellationToken cancellationToken)
    {
        SelectedPackage = packageOptions.Value.FirstOrDefault(item => item.Id == packageId && !item.IsCustom);
        if (SelectedPackage is null)
        {
            return RedirectToPage("/Index", null, null, "pricing");
        }

        if (!HasValue(_payPalOptions.ClientId) || !HasValue(_payPalOptions.ClientSecret))
        {
            PayPalSetupError = "PayPal sandbox client id and secret are required in appsettings.json.";
            return Page();
        }

        try
        {
            PayPalClientToken = await payPalClient.GenerateClientTokenAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            PayPalSetupError = ex.Message;
        }

        return Page();
    }

    private static bool HasValue(string value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               !value.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase);
    }
}
