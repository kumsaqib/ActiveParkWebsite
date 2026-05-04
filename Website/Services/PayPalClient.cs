using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Services;

public sealed class PayPalClient(HttpClient httpClient, IOptions<PayPalOptions> options)
{
    private readonly PayPalOptions _options = options.Value;

    public async Task<string> GenerateClientTokenAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/identity/generate-token");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);

        using var document = JsonDocument.Parse(content);
        return document.RootElement.GetProperty("client_token").GetString()
               ?? throw new InvalidOperationException("PayPal did not return a client token.");
    }

    public async Task<JsonElement> CreateOrderAsync(ParkingPackage package, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v2/checkout/orders");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));
        request.Headers.Add("PayPal-Request-Id", $"activepark-{package.Id}-{Guid.NewGuid():N}");
        request.Headers.Add("Prefer", "return=representation");
        request.Content = JsonContent.Create(new
        {
            intent = "CAPTURE",
            purchase_units = new[]
            {
                new
                {
                    reference_id = package.Id,
                    description = package.Description,
                    custom_id = package.Id,
                    amount = new
                    {
                        currency_code = package.Currency,
                        value = package.Price.ToString("0.00", CultureInfo.InvariantCulture)
                    }
                }
            }
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    public async Task<JsonElement> CaptureOrderAsync(string orderId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/v2/checkout/orders/{Uri.EscapeDataString(orderId)}/capture");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));
        request.Headers.Add("PayPal-Request-Id", $"activepark-capture-{orderId}-{Guid.NewGuid():N}");
        request.Headers.Add("Prefer", "return=representation");
        request.Content = JsonContent.Create(new { });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    public async Task<JsonElement> CreateSubscriptionAsync(
        ParkingPackage package,
        string customerName,
        string customerEmail,
        string returnUrl,
        string cancelUrl,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(package.SubscriptionPlanId))
        {
            throw new InvalidOperationException($"PayPal subscription plan id is not configured for {package.Name}.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/billing/subscriptions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));
        request.Headers.Add("PayPal-Request-Id", $"activepark-subscription-{package.Id}-{Guid.NewGuid():N}");
        request.Headers.Add("Prefer", "return=representation");
        request.Content = JsonContent.Create(new
        {
            plan_id = package.SubscriptionPlanId,
            custom_id = package.Id,
            subscriber = new
            {
                name = new
                {
                    given_name = customerName.Trim()
                },
                email_address = customerEmail.Trim()
            },
            application_context = new
            {
                brand_name = "ActivePark",
                locale = "en-US",
                shipping_preference = "NO_SHIPPING",
                user_action = "SUBSCRIBE_NOW",
                return_url = returnUrl,
                cancel_url = cancelUrl
            }
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    public async Task<JsonElement> CreateVaultSetupTokenAsync(
        PayPalVaultSetupTokenRequest setupTokenRequest,
        string returnUrl,
        string cancelUrl,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v3/vault/setup-tokens");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));
        request.Headers.Add("PayPal-Request-Id", $"activepark-setup-token-{Guid.NewGuid():N}");
        request.Content = JsonContent.Create(new
        {
            payment_source = new
            {
                card = new
                {
                    verification_method = "SCA_WHEN_REQUIRED",
                    experience_context = new
                    {
                        brand_name = "ActivePark",
                        locale = "en-US",
                        return_url = returnUrl,
                        cancel_url = cancelUrl
                    }
                }
            }
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    public async Task<JsonElement> CreateCardSubscriptionAsync(
        ParkingPackage package,
        PayPalDirectCardSubscriptionRequest subscriptionRequest,
        string returnUrl,
        string cancelUrl,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(package.SubscriptionPlanId))
        {
            throw new InvalidOperationException($"PayPal subscription plan id is not configured for {package.Name}.");
        }

        var name = SplitName(subscriptionRequest.CustomerName);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/billing/subscriptions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));
        request.Headers.Add("PayPal-Request-Id", $"activepark-card-subscription-{package.Id}-{Guid.NewGuid():N}");
        request.Headers.Add("Prefer", "return=representation");
        request.Content = JsonContent.Create(new
        {
            plan_id = package.SubscriptionPlanId,
            custom_id = $"activepark-{package.Id}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}",
            subscriber = new
            {
                name = new
                {
                    given_name = name.GivenName,
                    surname = name.Surname
                },
                email_address = subscriptionRequest.CustomerEmail.Trim(),
                payment_source = new
                {
                    card = new
                    {
                        name = subscriptionRequest.Card.Name.Trim(),
                        number = OnlyDigits(subscriptionRequest.Card.Number),
                        security_code = OnlyDigits(subscriptionRequest.Card.SecurityCode),
                        expiry = subscriptionRequest.Card.Expiry.Trim(),
                        billing_address = new
                        {
                            address_line_1 = subscriptionRequest.BillingAddress.AddressLine1.Trim(),
                            admin_area_2 = subscriptionRequest.BillingAddress.City.Trim(),
                            admin_area_1 = subscriptionRequest.BillingAddress.State.Trim(),
                            postal_code = subscriptionRequest.BillingAddress.PostalCode.Trim(),
                            country_code = GetCountryCode(subscriptionRequest.BillingAddress.CountryCode)
                        },
                        attributes = new
                        {
                            verification = new
                            {
                                method = "SCA_WHEN_REQUIRED"
                            }
                        }
                    }
                }
            },
            application_context = new
            {
                brand_name = "ActivePark",
                locale = "en-US",
                shipping_preference = "NO_SHIPPING",
                user_action = "SUBSCRIBE_NOW",
                return_url = returnUrl,
                cancel_url = cancelUrl
            }
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    public async Task<JsonElement> CreatePaymentTokenFromSetupTokenAsync(
        string vaultSetupToken,
        string customerEmail,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v3/vault/payment-tokens");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));
        request.Headers.Add("PayPal-Request-Id", $"activepark-payment-token-{Guid.NewGuid():N}");
        request.Content = JsonContent.Create(new
        {
            payment_source = new
            {
                token = new
                {
                    id = vaultSetupToken.Trim(),
                    type = "SETUP_TOKEN"
                }
            }
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    public async Task<JsonElement> GetSubscriptionAsync(
        string subscriptionId,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/billing/subscriptions/{Uri.EscapeDataString(subscriptionId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    public async Task<JsonElement> CreateTokenizedCardSubscriptionAsync(
        ParkingPackage package,
        PayPalTokenizedSubscriptionRequest subscriptionRequest,
        string paymentTokenId,
        string returnUrl,
        string cancelUrl,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(package.SubscriptionPlanId))
        {
            throw new InvalidOperationException($"PayPal subscription plan id is not configured for {package.Name}.");
        }

        var name = SplitName(subscriptionRequest.CustomerName);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/billing/subscriptions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));
        request.Headers.Add("PayPal-Request-Id", $"activepark-token-subscription-{package.Id}-{Guid.NewGuid():N}");
        request.Headers.Add("Prefer", "return=representation");
        request.Content = JsonContent.Create(new
        {
            plan_id = package.SubscriptionPlanId,
            custom_id = $"activepark-{package.Id}-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}",
            subscriber = new
            {
                name = new
                {
                    given_name = name.GivenName,
                    surname = name.Surname
                },
                email_address = subscriptionRequest.CustomerEmail.Trim(),
                payment_source = new
                {
                    token = new
                    {
                        id = paymentTokenId.Trim(),
                        type = "PAYMENT_METHOD_TOKEN"
                    }
                }
            },
            application_context = new
            {
                brand_name = "ActivePark",
                locale = "en-US",
                shipping_preference = "NO_SHIPPING",
                user_action = "SUBSCRIBE_NOW",
                return_url = returnUrl,
                cancel_url = cancelUrl
            }
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);
        return JsonDocument.Parse(content).RootElement.Clone();
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ClientId) ||
            string.IsNullOrWhiteSpace(_options.ClientSecret) ||
            _options.ClientId.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("PayPal sandbox credentials are not configured in appsettings.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/oauth2/token");
        var credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_options.ClientId}:{_options.ClientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials"
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsurePayPalSuccess(response, content);

        using var document = JsonDocument.Parse(content);
        return document.RootElement.GetProperty("access_token").GetString()
               ?? throw new InvalidOperationException("PayPal did not return an access token.");
    }

    private static void EnsurePayPalSuccess(HttpResponseMessage response, string content)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var message = "PayPal request failed.";
        try
        {
            using var document = JsonDocument.Parse(content);
            if (document.RootElement.TryGetProperty("message", out var messageElement))
            {
                message = messageElement.GetString() ?? message;
            }
            else if (document.RootElement.TryGetProperty("error_description", out var errorElement))
            {
                message = errorElement.GetString() ?? message;
            }

            if (document.RootElement.TryGetProperty("details", out var detailsElement) &&
                detailsElement.ValueKind == JsonValueKind.Array &&
                detailsElement.GetArrayLength() > 0)
            {
                var detail = detailsElement[0];
                if (detail.TryGetProperty("issue", out var issueElement))
                {
                    message = $"{message} Issue: {issueElement.GetString()}";
                }

                if (detail.TryGetProperty("description", out var descriptionElement))
                {
                    message = $"{message} - {descriptionElement.GetString()}";
                }
            }

            if (document.RootElement.TryGetProperty("debug_id", out var debugIdElement))
            {
                message = $"{message} Debug ID: {debugIdElement.GetString()}";
            }
        }
        catch (JsonException)
        {
            if (!string.IsNullOrWhiteSpace(content))
            {
                message = content;
            }
        }

        throw new HttpRequestException($"{message} Status: {(int)response.StatusCode} {response.ReasonPhrase}");
    }

    private static (string GivenName, string Surname) SplitName(string fullName)
    {
        var parts = fullName.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length switch
        {
            0 => (string.Empty, string.Empty),
            1 => (parts[0], string.Empty),
            _ => (parts[0], parts[1])
        };
    }

    private static string OnlyDigits(string value)
    {
        return new string(value.Where(char.IsDigit).ToArray());
    }

    private static string GetCountryCode(string? countryCode)
    {
        return string.IsNullOrWhiteSpace(countryCode)
            ? "US"
            : countryCode.Trim().ToUpperInvariant();
    }
}
