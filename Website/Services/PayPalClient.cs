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
}
