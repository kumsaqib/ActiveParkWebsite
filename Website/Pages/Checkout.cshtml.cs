using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Pages;

public class CheckoutModel(IOptions<List<ParkingPackage>> packageOptions, IOptions<PayPalOptions> payPalOptions) : PageModel
{
    public ParkingPackage? SelectedPackage { get; private set; }
    public string PayPalClientId => payPalOptions.Value.ClientId;
    public string Currency => payPalOptions.Value.Currency;
    public bool IsPayPalConfigured => !string.IsNullOrWhiteSpace(PayPalClientId) &&
                                      !PayPalClientId.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase);

    public IActionResult OnGet(string packageId)
    {
        SelectedPackage = packageOptions.Value.FirstOrDefault(item => item.Id == packageId && !item.IsCustom);
        return SelectedPackage is null ? RedirectToPage("/Index", null, null, "pricing") : Page();
    }
}
