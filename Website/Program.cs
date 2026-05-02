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
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
	app.UseExceptionHandler("/Error");
	// The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
	app.UseHsts();
}

app.UseHttpsRedirection();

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

internal sealed record PayPalOrderRequest(string PackageId);
internal sealed record PayPalCaptureRequest(
    string OrderId,
    string PackageId,
    string CustomerName,
    string CustomerEmail,
    string? BillingAddress);
