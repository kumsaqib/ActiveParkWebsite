using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Pages;

public class CheckoutModel(
    IOptions<List<ParkingPackage>> packageOptions,
    IOptions<PayPalOptions> payPalOptions) : PageModel
{
    private readonly PayPalOptions _payPalOptions = payPalOptions.Value;

    public ParkingPackage? SelectedPackage { get; private set; }
    public string? PayPalSetupError { get; private set; }
    public string? SubscriptionStatus { get; private set; }
    public string PayPalClientId => _payPalOptions.ClientId;
    public string Currency => _payPalOptions.Currency;
    public bool IsPayPalConfigured => HasValue(_payPalOptions.ClientId) &&
                                      HasValue(_payPalOptions.ClientSecret) &&
                                      !string.IsNullOrWhiteSpace(SelectedPackage?.SubscriptionPlanId);

    public IActionResult OnGet(string packageId, string? subscriptionStatus = null)
    {
        SelectedPackage = packageOptions.Value.FirstOrDefault(item => item.Id == packageId && !item.IsCustom);
        if (SelectedPackage is null)
        {
            return RedirectToPage("/Index", null, null, "pricing");
        }

        SubscriptionStatus = subscriptionStatus;

        if (!HasValue(_payPalOptions.ClientId) || !HasValue(_payPalOptions.ClientSecret))
        {
            PayPalSetupError = "PayPal sandbox client id and secret are required in appsettings.json.";
            return Page();
        }

        if (string.IsNullOrWhiteSpace(SelectedPackage.SubscriptionPlanId))
        {
            PayPalSetupError = "PayPal subscription plan id is required for this package in appsettings.json.";
        }

        return Page();
    }

    private static bool HasValue(string value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               !value.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase);
    }
}
