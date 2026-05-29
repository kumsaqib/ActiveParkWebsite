using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Services;

public sealed class SquareClient(HttpClient httpClient, IOptions<SquareOptions> options, ILogger<SquareClient> logger)
{
    private readonly SquareOptions _options = options.Value;

    public async Task<SquareSubscriptionResult> CreateSubscriptionFromCardTokenAsync(
        ParkingPackage package,
        SquareCardSubscriptionRequest request,
        CancellationToken cancellationToken)
    {
        EnsureConfigured(package);

        var customerId = await CreateCustomerAsync(package, request, cancellationToken);
        var cardId = await CreateCardAsync(customerId, request, cancellationToken);
        var subscription = await CreateSubscriptionAsync(package, customerId, cardId, cancellationToken);

        return subscription with
        {
            CustomerId = customerId,
            CardId = cardId
        };
    }

    private async Task<string> CreateCustomerAsync(
        ParkingPackage package,
        SquareCardSubscriptionRequest request,
        CancellationToken cancellationToken)
    {
        var name = SplitCustomerName(request.CustomerName);
        var payload = new Dictionary<string, object?>
        {
            ["idempotency_key"] = CreateIdempotencyKey("ap-cust"),
            ["given_name"] = name.GivenName,
            ["family_name"] = name.FamilyName,
            ["email_address"] = request.CustomerEmail.Trim(),
            ["reference_id"] = $"activepark-{package.Id}",
            ["note"] = $"ActivePark {package.Name} subscription customer"
        };

        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, "/v2/customers")
        {
            Content = JsonContent.Create(payload)
        };
        using var response = await SendSquareAsync(requestMessage, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSquareSuccess(response, content);

        using var document = JsonDocument.Parse(content);
        var root = document.RootElement;
        if (!root.TryGetProperty("customer", out var customer) ||
            !TryReadString(customer, "id", out var customerId))
        {
            throw new InvalidOperationException("Square created a customer but did not return a customer ID.");
        }

        logger.LogInformation(
            "Square customer created for custom subscription checkout. Package: {PackageId}. Customer: {CustomerId}",
            package.Id,
            customerId);

        return customerId;
    }

    private async Task<string> CreateCardAsync(
        string customerId,
        SquareCardSubscriptionRequest request,
        CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>
        {
            ["idempotency_key"] = CreateIdempotencyKey("ap-card"),
            ["source_id"] = request.SourceId.Trim(),
            ["card"] = new Dictionary<string, object?>
            {
                ["customer_id"] = customerId,
                ["cardholder_name"] = request.CustomerName.Trim()
            }
        };

        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, "/v2/cards")
        {
            Content = JsonContent.Create(payload)
        };
        using var response = await SendSquareAsync(requestMessage, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSquareSuccess(response, content);

        using var document = JsonDocument.Parse(content);
        var root = document.RootElement;
        if (!root.TryGetProperty("card", out var card) ||
            !TryReadString(card, "id", out var cardId))
        {
            throw new InvalidOperationException("Square stored the card but did not return a card ID.");
        }

        logger.LogInformation(
            "Square card on file created for custom subscription checkout. Customer: {CustomerId}. Card: {CardId}",
            customerId,
            cardId);

        return cardId;
    }

    private async Task<SquareSubscriptionResult> CreateSubscriptionAsync(
        ParkingPackage package,
        string customerId,
        string cardId,
        CancellationToken cancellationToken)
    {
        var planVariationId = _options.PlanVariationIds[package.Id].Trim();
        var payload = new Dictionary<string, object?>
        {
            ["idempotency_key"] = CreateIdempotencyKey("ap-sub"),
            ["location_id"] = _options.LocationId.Trim(),
            ["plan_variation_id"] = planVariationId,
            ["customer_id"] = customerId,
            ["card_id"] = cardId,
            ["source"] = new Dictionary<string, object?>
            {
                ["name"] = "ActivePark Website"
            }
        };

        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, "/v2/subscriptions")
        {
            Content = JsonContent.Create(payload)
        };
        using var response = await SendSquareAsync(requestMessage, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        EnsureSquareSuccess(response, content);

        using var document = JsonDocument.Parse(content);
        var root = document.RootElement;
        if (!root.TryGetProperty("subscription", out var subscription) ||
            !TryReadString(subscription, "id", out var subscriptionId))
        {
            throw new InvalidOperationException("Square created a subscription but did not return a subscription ID.");
        }

        var status = TryGetString(subscription, "status") ?? string.Empty;
        logger.LogInformation(
            "Square custom card subscription created. Package: {PackageId}. Customer: {CustomerId}. Subscription: {SubscriptionId}. Status: {Status}",
            package.Id,
            customerId,
            subscriptionId,
            DisplayValue(status));

        return new SquareSubscriptionResult(subscriptionId, customerId, cardId, planVariationId, status);
    }

    private async Task<HttpResponseMessage> SendSquareAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.AccessToken.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("ActiveParkWebsite/1.0");

        if (HasValue(_options.ApiVersion))
        {
            request.Headers.Add("Square-Version", _options.ApiVersion.Trim());
        }

        return await httpClient.SendAsync(request, cancellationToken);
    }

    private void EnsureConfigured(ParkingPackage package)
    {
        if (!HasValue(_options.AccessToken))
        {
            throw new InvalidOperationException("Square access token is required.");
        }

        if (!HasValue(_options.LocationId))
        {
            throw new InvalidOperationException("Square location ID is required.");
        }

        if (!_options.PlanVariationIds.TryGetValue(package.Id, out var planVariationId) ||
            !HasValue(planVariationId))
        {
            throw new InvalidOperationException($"Square subscription plan variation ID is required for package '{package.Id}'.");
        }
    }

    private static (string GivenName, string FamilyName) SplitCustomerName(string customerName)
    {
        var parts = customerName
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length == 0)
        {
            return (string.Empty, string.Empty);
        }

        if (parts.Length == 1)
        {
            return (parts[0], string.Empty);
        }

        return (parts[0], string.Join(' ', parts.Skip(1)));
    }

    private static string CreateIdempotencyKey(string prefix)
    {
        return $"{prefix}-{Guid.NewGuid():N}";
    }

    private static void EnsureSquareSuccess(HttpResponseMessage response, string content)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var message = "Square request failed.";
        try
        {
            using var document = JsonDocument.Parse(content);
            if (document.RootElement.TryGetProperty("errors", out var errors) &&
                errors.ValueKind == JsonValueKind.Array &&
                errors.GetArrayLength() > 0)
            {
                var error = errors[0];
                message = TryGetString(error, "detail") ?? TryGetString(error, "code") ?? message;

                var details = ExtractSquareErrorDetails(error);
                if (!string.IsNullOrWhiteSpace(details))
                {
                    message = $"{message} {details}";
                }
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

    private static string ExtractSquareErrorDetails(JsonElement error)
    {
        var parts = new List<string>();
        AddPart(parts, "Category", TryGetString(error, "category"));
        AddPart(parts, "Code", TryGetString(error, "code"));
        AddPart(parts, "Field", TryGetString(error, "field"));
        return string.Join(" ", parts);
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        return TryReadString(element, propertyName, out var value) ? value : null;
    }

    private static bool TryReadString(JsonElement element, string propertyName, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        value = property.GetString() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static void AddPart(List<string> parts, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parts.Add($"{label}: {value}");
        }
    }

    private static bool HasValue(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
               !value.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase) &&
               !value.StartsWith("SQUARE_", StringComparison.OrdinalIgnoreCase);
    }

    private static string DisplayValue(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "(empty)" : value.Trim();
    }
}

public sealed record SquareCardSubscriptionRequest(
    string PackageId,
    string CustomerName,
    string CustomerEmail,
    string SourceId);

public sealed record SquareSubscriptionResult(
    string SubscriptionId,
    string CustomerId,
    string CardId,
    string PlanVariationId,
    string Status);
