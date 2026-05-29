using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Pages;

public class CheckoutModel(
    IOptions<List<ParkingPackage>> packageOptions,
    IOptions<SquareOptions> squareOptions) : PageModel
{
    private readonly SquareOptions _squareOptions = squareOptions.Value;

    public ParkingPackage? SelectedPackage { get; private set; }
    public string? SquareSetupError { get; private set; }
    public string? CheckoutStatus { get; private set; }
    public string? SquareSubscriptionId { get; private set; }
    public string SquareApplicationId => _squareOptions.ApplicationId;
    public string SquareLocationId => _squareOptions.LocationId;
    public string SquareWebPaymentsSdkUrl => _squareOptions.WebPaymentsSdkUrl;
    public string Currency => _squareOptions.Currency;

    public bool IsCheckoutConfigured => GetSquareSetupError() is null;

    public IActionResult OnGet(string packageId, string? square, string? subscription_id)
    {
        SelectedPackage = packageOptions.Value.FirstOrDefault(item => item.Id == packageId && !item.IsCustom);
        if (SelectedPackage is null)
        {
            return RedirectToPage("/Index", null, null, "pricing");
        }

        CheckoutStatus = square;
        SquareSubscriptionId = subscription_id;
        SquareSetupError = GetSquareSetupError();

        return Page();
    }

    private string? GetSquareSetupError()
    {
        if (SelectedPackage is null)
        {
            return "Select a valid software package before checkout.";
        }

        if (!HasValue(_squareOptions.AccessToken))
        {
            return "Square access token is required. Set Square:AccessToken with a sandbox or production token.";
        }

        if (!HasValue(_squareOptions.ApplicationId))
        {
            return "Square application ID is required for the Web Payments card form.";
        }

        if (!HasValue(_squareOptions.LocationId))
        {
            return "Square location ID is required. Set Square:LocationId from the matching Square environment.";
        }

        if (!_squareOptions.PlanVariationIds.TryGetValue(SelectedPackage.Id, out var planVariationId) ||
            !HasValue(planVariationId))
        {
            return $"Square subscription plan variation ID is required for the {SelectedPackage.Name} package.";
        }

        return null;
    }

    private static bool HasValue(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               !value.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase) &&
               !value.StartsWith("SQUARE_", StringComparison.OrdinalIgnoreCase);
    }
}
