using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using ActiveParkWebsite.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Net.Mail;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();
builder.Services.Configure<SupportEmailOptions>(builder.Configuration.GetSection("SupportEmail"));
builder.Services.Configure<PayPalOptions>(builder.Configuration.GetSection("PayPal"));
builder.Services.Configure<List<ParkingPackage>>(builder.Configuration.GetSection("ParkingPackages"));
builder.Services.AddTransient<IEmailSender, SmtpEmailSender>();
builder.Services.AddHttpClient<PayPalClient>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<PayPalOptions>>().Value;
    client.BaseAddress = new Uri(options.BaseUrl);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    UseProxy = false
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
	app.UseExceptionHandler("/Error");
	// The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
	app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();

app.MapPost("/api/paypal/create-order", async (
    [FromBody] PayPalOrderRequest request,
    IOptions<List<ParkingPackage>> packageOptions,
    PayPalClient payPalClient,
    CancellationToken cancellationToken) =>
{
    var package = packageOptions.Value.FirstOrDefault(item => item.Id == request.PackageId);
    if (package is null || package.IsCustom)
    {
        return Results.BadRequest(new { message = "Invalid package selected." });
    }

    try
    {
        return Results.Json(await payPalClient.CreateOrderAsync(package, cancellationToken));
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/paypal/capture-order", async (
    [FromBody] PayPalCaptureRequest request,
    IOptions<List<ParkingPackage>> packageOptions,
    PayPalClient payPalClient,
    IEmailSender emailSender,
    ILoggerFactory loggerFactory,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.OrderId))
    {
        return Results.BadRequest(new { message = "Order id is required." });
    }

    var package = packageOptions.Value.FirstOrDefault(item => item.Id == request.PackageId);
    if (package is null || package.IsCustom)
    {
        return Results.BadRequest(new { message = "Invalid package selected." });
    }

    if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.CustomerEmail))
    {
        return Results.BadRequest(new { message = "Customer name and email are required for the invoice." });
    }

    if (!MailAddress.TryCreate(request.CustomerEmail, out _))
    {
        return Results.BadRequest(new { message = "Enter a valid customer email for the invoice." });
    }

    try
    {
        var details = await payPalClient.CaptureOrderAsync(request.OrderId, cancellationToken);
        var invoice = new PaymentInvoice
        {
            InvoiceNumber = $"AP-{DateTimeOffset.UtcNow:yyyyMMdd}-{request.OrderId[^Math.Min(6, request.OrderId.Length)..]}",
            OrderId = request.OrderId,
            TransactionId = ExtractCaptureId(details),
            CustomerName = request.CustomerName.Trim(),
            CustomerEmail = request.CustomerEmail.Trim(),
            PackageName = package.Name,
            PackageDescription = package.Description,
            Amount = package.Price,
            Currency = package.Currency,
            PaidAt = DateTimeOffset.UtcNow,
            BillingAddress = request.BillingAddress?.Trim() ?? string.Empty
        };

        var invoiceEmailSent = true;
        try
        {
            await emailSender.SendPaymentInvoiceAsync(invoice, cancellationToken);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or IOException)
        {
            invoiceEmailSent = false;
            loggerFactory.CreateLogger("PaymentInvoice")
                .LogError(ex, "Invoice email failed for PayPal order {OrderId}", request.OrderId);
        }

        return Results.Json(new
        {
            payment = details,
            invoiceNumber = invoice.InvoiceNumber,
            invoiceEmailSent
        });
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/paypal/create-subscription", async (
    [FromBody] PayPalSubscriptionRequest request,
    HttpContext httpContext,
    IOptions<List<ParkingPackage>> packageOptions,
    PayPalClient payPalClient,
    CancellationToken cancellationToken) =>
{
    var package = packageOptions.Value.FirstOrDefault(item => item.Id == request.PackageId);
    if (package is null || package.IsCustom)
    {
        return Results.BadRequest(new { message = "Invalid package selected." });
    }

    if (string.IsNullOrWhiteSpace(package.SubscriptionPlanId))
    {
        return Results.BadRequest(new { message = "PayPal subscription plan id is not configured for this package." });
    }

    if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.CustomerEmail))
    {
        return Results.BadRequest(new { message = "Customer name and email are required for the subscription." });
    }

    if (!MailAddress.TryCreate(request.CustomerEmail, out _))
    {
        return Results.BadRequest(new { message = "Enter a valid customer email for the subscription." });
    }

    var requestBaseUrl = $"{httpContext.Request.Scheme}://{httpContext.Request.Host}";
    var escapedPackageId = Uri.EscapeDataString(package.Id);
    var returnUrl = $"{requestBaseUrl}/Checkout?packageId={escapedPackageId}&subscriptionStatus=success";
    var cancelUrl = $"{requestBaseUrl}/Checkout?packageId={escapedPackageId}&subscriptionStatus=cancelled";

    try
    {
        var subscription = await payPalClient.CreateSubscriptionAsync(
            package,
            request.CustomerName,
            request.CustomerEmail,
            returnUrl,
            cancelUrl,
            cancellationToken);

        var approvalUrl = ExtractLink(subscription, "approve");
        if (string.IsNullOrWhiteSpace(approvalUrl))
        {
            return Results.Problem("PayPal did not return a subscription approval link.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Json(new
        {
            subscriptionId = subscription.GetProperty("id").GetString(),
            approvalUrl
        });
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/paypal/create-card-subscription", async (
    [FromBody] PayPalDirectCardSubscriptionRequest request,
    HttpContext httpContext,
    IWebHostEnvironment environment,
    IOptions<List<ParkingPackage>> packageOptions,
    PayPalClient payPalClient,
    IEmailSender emailSender,
    ILoggerFactory loggerFactory,
    CancellationToken cancellationToken) =>
{
    if (!environment.IsDevelopment() && !httpContext.Request.IsHttps)
    {
        return Results.BadRequest(new { message = "Secure HTTPS is required for card subscriptions." });
    }

    var package = packageOptions.Value.FirstOrDefault(item => item.Id == request.PackageId);
    if (package is null || package.IsCustom)
    {
        return Results.BadRequest(new { message = "Invalid package selected." });
    }

    if (string.IsNullOrWhiteSpace(package.SubscriptionPlanId))
    {
        return Results.BadRequest(new { message = "PayPal subscription plan id is not configured for this package." });
    }

    if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.CustomerEmail))
    {
        return Results.BadRequest(new { message = "Customer name and email are required for the subscription." });
    }

    if (!MailAddress.TryCreate(request.CustomerEmail, out _))
    {
        return Results.BadRequest(new { message = "Enter a valid customer email for the subscription." });
    }

    if (request.Card is null ||
        string.IsNullOrWhiteSpace(request.Card.Name) ||
        string.IsNullOrWhiteSpace(request.Card.Number) ||
        string.IsNullOrWhiteSpace(request.Card.Expiry) ||
        string.IsNullOrWhiteSpace(request.Card.SecurityCode))
    {
        return Results.BadRequest(new { message = "Card name, number, expiry, and CVV are required." });
    }

    var cardNumber = OnlyDigits(request.Card.Number);
    var securityCode = OnlyDigits(request.Card.SecurityCode);
    if (!IsValidCardNumber(cardNumber))
    {
        return Results.BadRequest(new { message = "Enter a valid card number." });
    }

    if (securityCode.Length is < 3 or > 4)
    {
        return Results.BadRequest(new { message = "Enter the 3 or 4 digit CVV." });
    }

    if (!TryNormalizeCardExpiry(request.Card.Expiry, out var normalizedExpiry))
    {
        return Results.BadRequest(new { message = "Enter a valid card expiry as MM/YYYY." });
    }

    if (request.BillingAddress is null ||
        string.IsNullOrWhiteSpace(request.BillingAddress.AddressLine1) ||
        string.IsNullOrWhiteSpace(request.BillingAddress.City) ||
        string.IsNullOrWhiteSpace(request.BillingAddress.State) ||
        string.IsNullOrWhiteSpace(request.BillingAddress.PostalCode))
    {
        return Results.BadRequest(new { message = "Billing address, city, state, and postal code are required." });
    }

    try
    {
        request = request with
        {
            Card = request.Card with
            {
                Number = cardNumber,
                Expiry = normalizedExpiry,
                SecurityCode = securityCode
            }
        };

        var requestBaseUrl = $"{httpContext.Request.Scheme}://{httpContext.Request.Host}";
        var escapedPackageId = Uri.EscapeDataString(package.Id);
        var returnUrl = $"{requestBaseUrl}/Checkout?packageId={escapedPackageId}&subscriptionStatus=success";
        var cancelUrl = $"{requestBaseUrl}/Checkout?packageId={escapedPackageId}&subscriptionStatus=cancelled";
        var subscription = await payPalClient.CreateCardSubscriptionAsync(
            package,
            request,
            returnUrl,
            cancelUrl,
            cancellationToken);
        var subscriptionId = subscription.GetProperty("id").GetString() ?? string.Empty;
        var subscriptionDetails = await payPalClient.GetSubscriptionAsync(subscriptionId, cancellationToken);
        var status = subscriptionDetails.GetProperty("status").GetString() ?? string.Empty;
        var approvalUrl = ExtractLink(subscriptionDetails, "approve");

        if (!string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Json(new
            {
                subscriptionId,
                status,
                requiresApproval = !string.IsNullOrWhiteSpace(approvalUrl),
                approvalUrl,
                message = string.IsNullOrWhiteSpace(approvalUrl)
                    ? "PayPal did not activate the subscription immediately."
                    : "The card requires additional bank authentication."
            });
        }

        var paidAt = ExtractLastPaymentTime(subscriptionDetails);
        if (paidAt is null)
        {
            return Results.Json(new
            {
                subscriptionId,
                status,
                planId = subscriptionDetails.GetProperty("plan_id").GetString(),
                cardLastDigits = ExtractCardLastDigits(subscriptionDetails),
                invoiceNumber = string.Empty,
                invoiceEmailSent = false,
                invoicePending = true,
                requiresApproval = false,
                approvalUrl = string.Empty,
                message = "Subscription is active, but PayPal has not returned a confirmed billing payment yet. Invoice email was not sent."
            });
        }

        var invoice = new PaymentInvoice
        {
            InvoiceNumber = $"AP-SUB-{DateTimeOffset.UtcNow:yyyyMMdd}-{subscriptionId[^Math.Min(6, subscriptionId.Length)..]}",
            OrderId = subscriptionId,
            TransactionId = subscriptionId,
            CustomerName = request.CustomerName.Trim(),
            CustomerEmail = request.CustomerEmail.Trim(),
            PackageName = package.Name,
            PackageDescription = package.Description,
            Amount = package.Price,
            Currency = package.Currency,
            PaidAt = paidAt.Value,
            BillingAddress = string.Join(", ", new[]
            {
                request.BillingAddress.AddressLine1.Trim(),
                request.BillingAddress.City.Trim(),
                request.BillingAddress.State.Trim(),
                request.BillingAddress.PostalCode.Trim(),
                string.IsNullOrWhiteSpace(request.BillingAddress.CountryCode) ? "US" : request.BillingAddress.CountryCode.Trim()
            })
        };

        var invoiceEmailSent = true;
        try
        {
            await emailSender.SendPaymentInvoiceAsync(invoice, cancellationToken);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or IOException)
        {
            invoiceEmailSent = false;
            loggerFactory.CreateLogger("SubscriptionInvoice")
                .LogError(ex, "Invoice email failed for PayPal subscription {SubscriptionId}", subscriptionId);
        }

        return Results.Json(new
        {
            subscriptionId,
            status,
            planId = subscriptionDetails.GetProperty("plan_id").GetString(),
            cardLastDigits = ExtractCardLastDigits(subscriptionDetails),
            invoiceNumber = invoice.InvoiceNumber,
            invoiceEmailSent,
            invoicePending = false,
            requiresApproval = false,
            approvalUrl = string.Empty,
            message = invoiceEmailSent
                ? "Subscription is active and the invoice email was sent."
                : "Subscription is active, but the invoice email could not be sent."
        });
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/paypal/create-vault-setup-token", async (
    [FromBody] PayPalVaultSetupTokenRequest request,
    IWebHostEnvironment environment,
    HttpContext httpContext,
    IOptions<List<ParkingPackage>> packageOptions,
    PayPalClient payPalClient,
    CancellationToken cancellationToken) =>
{
    if (!environment.IsDevelopment() && !httpContext.Request.IsHttps)
    {
        return Results.BadRequest(new { message = "Secure HTTPS is required for card setup." });
    }

    var package = packageOptions.Value.FirstOrDefault(item => item.Id == request.PackageId);
    if (package is null || package.IsCustom)
    {
        return Results.BadRequest(new { message = "Invalid package selected." });
    }

    if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.CustomerEmail))
    {
        return Results.BadRequest(new { message = "Customer name and email are required." });
    }

    if (!MailAddress.TryCreate(request.CustomerEmail, out _))
    {
        return Results.BadRequest(new { message = "Enter a valid customer email." });
    }

    try
    {
        var requestBaseUrl = $"{httpContext.Request.Scheme}://{httpContext.Request.Host}";
        var escapedPackageId = Uri.EscapeDataString(package.Id);
        var returnUrl = $"{requestBaseUrl}/Checkout?packageId={escapedPackageId}&cardSetupStatus=approved";
        var cancelUrl = $"{requestBaseUrl}/Checkout?packageId={escapedPackageId}&cardSetupStatus=cancelled";
        var setupToken = await payPalClient.CreateVaultSetupTokenAsync(
            request,
            returnUrl,
            cancelUrl,
            cancellationToken);
        return Results.Json(new
        {
            token = setupToken.GetProperty("id").GetString()
        });
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/paypal/create-tokenized-card-subscription", async (
    [FromBody] PayPalTokenizedSubscriptionRequest request,
    HttpContext httpContext,
    IWebHostEnvironment environment,
    IOptions<List<ParkingPackage>> packageOptions,
    PayPalClient payPalClient,
    CancellationToken cancellationToken) =>
{
    if (!environment.IsDevelopment() && !httpContext.Request.IsHttps)
    {
        return Results.BadRequest(new { message = "Secure HTTPS is required for card subscriptions." });
    }

    var package = packageOptions.Value.FirstOrDefault(item => item.Id == request.PackageId);
    if (package is null || package.IsCustom)
    {
        return Results.BadRequest(new { message = "Invalid package selected." });
    }

    if (string.IsNullOrWhiteSpace(package.SubscriptionPlanId))
    {
        return Results.BadRequest(new { message = "PayPal subscription plan id is not configured for this package." });
    }

    if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.CustomerEmail))
    {
        return Results.BadRequest(new { message = "Customer name and email are required for the subscription." });
    }

    if (!MailAddress.TryCreate(request.CustomerEmail, out _))
    {
        return Results.BadRequest(new { message = "Enter a valid customer email for the subscription." });
    }

    if (string.IsNullOrWhiteSpace(request.VaultSetupToken))
    {
        return Results.BadRequest(new { message = "PayPal card setup token is required." });
    }

    try
    {
        var requestBaseUrl = $"{httpContext.Request.Scheme}://{httpContext.Request.Host}";
        var escapedPackageId = Uri.EscapeDataString(package.Id);
        var returnUrl = $"{requestBaseUrl}/Checkout?packageId={escapedPackageId}&subscriptionStatus=success";
        var cancelUrl = $"{requestBaseUrl}/Checkout?packageId={escapedPackageId}&subscriptionStatus=cancelled";
        var paymentToken = await payPalClient.CreatePaymentTokenFromSetupTokenAsync(
            request.VaultSetupToken,
            request.CustomerEmail,
            cancellationToken);
        var paymentTokenId = paymentToken.GetProperty("id").GetString() ?? string.Empty;
        var subscription = await payPalClient.CreateTokenizedCardSubscriptionAsync(
            package,
            request,
            paymentTokenId,
            returnUrl,
            cancelUrl,
            cancellationToken);
        var subscriptionId = subscription.GetProperty("id").GetString() ?? string.Empty;
        var status = subscription.GetProperty("status").GetString() ?? string.Empty;
        var approvalUrl = ExtractLink(subscription, "approve");

        if (!string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Json(new
            {
                subscriptionId,
                status,
                requiresApproval = !string.IsNullOrWhiteSpace(approvalUrl),
                approvalUrl,
                message = string.IsNullOrWhiteSpace(approvalUrl)
                    ? "PayPal did not activate the subscription immediately."
                    : "The card requires additional bank authentication."
            });
        }

        return Results.Json(new
        {
            subscriptionId,
            status,
            planId = subscription.GetProperty("plan_id").GetString(),
            cardLastDigits = ExtractCardLastDigits(subscription),
            invoiceNumber = string.Empty,
            invoiceEmailSent = false,
            invoicePending = true,
            requiresApproval = false,
            approvalUrl = string.Empty,
            message = "Subscription is active. Invoice email will be sent after PayPal confirms the billing payment."
        });
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapRazorPages()
   .WithStaticAssets();

app.Run();

static string ExtractCaptureId(JsonElement details)
{
    if (details.TryGetProperty("purchase_units", out var units) &&
        units.ValueKind == JsonValueKind.Array &&
        units.GetArrayLength() > 0 &&
        units[0].TryGetProperty("payments", out var payments) &&
        payments.TryGetProperty("captures", out var captures) &&
        captures.ValueKind == JsonValueKind.Array &&
        captures.GetArrayLength() > 0 &&
        captures[0].TryGetProperty("id", out var id))
    {
        return id.GetString() ?? string.Empty;
    }

    return string.Empty;
}

static string ExtractLink(JsonElement details, string rel)
{
    if (details.TryGetProperty("links", out var links) &&
        links.ValueKind == JsonValueKind.Array)
    {
        foreach (var link in links.EnumerateArray())
        {
            if (link.TryGetProperty("rel", out var relElement) &&
                string.Equals(relElement.GetString(), rel, StringComparison.OrdinalIgnoreCase) &&
                link.TryGetProperty("href", out var hrefElement))
            {
                return hrefElement.GetString() ?? string.Empty;
            }
        }
    }

    return string.Empty;
}

static string ExtractCardLastDigits(JsonElement details)
{
    if (details.TryGetProperty("subscriber", out var subscriber) &&
        subscriber.TryGetProperty("payment_source", out var paymentSource) &&
        paymentSource.TryGetProperty("card", out var card) &&
        card.TryGetProperty("last_digits", out var lastDigits))
    {
        return lastDigits.GetString() ?? string.Empty;
    }

    return string.Empty;
}

static DateTimeOffset? ExtractLastPaymentTime(JsonElement details)
{
    if (details.TryGetProperty("billing_info", out var billingInfo) &&
        billingInfo.TryGetProperty("last_payment", out var lastPayment) &&
        lastPayment.TryGetProperty("time", out var timeElement) &&
        DateTimeOffset.TryParse(timeElement.GetString(), out var paidAt))
    {
        return paidAt;
    }

    return null;
}

static string OnlyDigits(string value)
{
    return new string(value.Where(char.IsDigit).ToArray());
}

static bool TryNormalizeCardExpiry(string value, out string normalized)
{
    normalized = string.Empty;
    var trimmed = value.Trim();
    int month;
    int year;

    if (trimmed.Length == 7 && trimmed[2] == '/' &&
        int.TryParse(trimmed[..2], out month) &&
        int.TryParse(trimmed[3..], out year))
    {
        return ValidateExpiry(month, year, out normalized);
    }

    if (trimmed.Length == 5 && trimmed[2] == '/' &&
        int.TryParse(trimmed[..2], out month) &&
        int.TryParse(trimmed[3..], out var shortYear))
    {
        return ValidateExpiry(month, 2000 + shortYear, out normalized);
    }

    if (trimmed.Length == 7 && trimmed[4] == '-' &&
        int.TryParse(trimmed[..4], out year) &&
        int.TryParse(trimmed[5..], out month))
    {
        return ValidateExpiry(month, year, out normalized);
    }

    return false;
}

static bool ValidateExpiry(int month, int year, out string normalized)
{
    normalized = string.Empty;
    if (month is < 1 or > 12)
    {
        return false;
    }

    var now = DateTimeOffset.UtcNow;
    if (year < now.Year || year == now.Year && month < now.Month)
    {
        return false;
    }

    if (year > now.Year + 20)
    {
        return false;
    }

    normalized = $"{year:D4}-{month:D2}";
    return true;
}

static bool IsValidCardNumber(string value)
{
    if (value.Length is < 12 or > 19 || value.Any(character => !char.IsDigit(character)))
    {
        return false;
    }

    var sum = 0;
    var doubleDigit = false;
    for (var index = value.Length - 1; index >= 0; index--)
    {
        var digit = value[index] - '0';
        if (doubleDigit)
        {
            digit *= 2;
            if (digit > 9)
            {
                digit -= 9;
            }
        }

        sum += digit;
        doubleDigit = !doubleDigit;
    }

    return sum % 10 == 0;
}

internal sealed record PayPalOrderRequest(string PackageId);
internal sealed record PayPalCaptureRequest(
    string OrderId,
    string PackageId,
    string CustomerName,
    string CustomerEmail,
    string? BillingAddress);
internal sealed record PayPalSubscriptionRequest(
    string PackageId,
    string CustomerName,
    string CustomerEmail);
