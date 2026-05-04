namespace ActiveParkWebsite.Models;

public sealed record PayPalVaultSetupTokenRequest(
    string PackageId,
    string CustomerName,
    string CustomerEmail);

public sealed record PayPalTokenizedSubscriptionRequest(
    string PackageId,
    string CustomerName,
    string CustomerEmail,
    string VaultSetupToken);

public sealed record PayPalDirectCardSubscriptionRequest(
    string PackageId,
    string CustomerName,
    string CustomerEmail,
    DirectCardDetails Card,
    DirectBillingAddress BillingAddress);

public sealed record DirectCardDetails(
    string Name,
    string Number,
    string Expiry,
    string SecurityCode);

public sealed record DirectBillingAddress(
    string AddressLine1,
    string City,
    string State,
    string PostalCode,
    string? CountryCode);
