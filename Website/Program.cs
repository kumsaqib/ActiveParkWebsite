using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using ActiveParkWebsite.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Net.Mail;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// Add services to the container.
builder.Services.AddRazorPages();
builder.Services.Configure<SupportEmailOptions>(builder.Configuration.GetSection("SupportEmail"));
builder.Services.Configure<SquareOptions>(builder.Configuration.GetSection("Square"));
builder.Services.Configure<List<ParkingPackage>>(builder.Configuration.GetSection("ParkingPackages"));
builder.Services.AddTransient<IEmailSender, SmtpEmailSender>();
builder.Services.AddHttpClient<SquareClient>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<SquareOptions>>().Value;
    client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/'));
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

app.MapPost("/api/square/create-subscription", async (
    [FromBody] SquareCardSubscriptionRequest request,
    IOptions<List<ParkingPackage>> packageOptions,
    SquareClient squareClient,
    ILoggerFactory loggerFactory,
    CancellationToken cancellationToken) =>
{
    var package = packageOptions.Value.FirstOrDefault(item => item.Id == request.PackageId);
    if (package is null || package.IsCustom)
    {
        return Results.BadRequest(new { message = "Invalid package selected." });
    }

    if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.CustomerEmail))
    {
        return Results.BadRequest(new { message = "Customer name and email are required for the subscription." });
    }

    if (string.IsNullOrWhiteSpace(request.SourceId))
    {
        return Results.BadRequest(new { message = "Square card token is required for the subscription." });
    }

    if (!MailAddress.TryCreate(request.CustomerEmail, out _))
    {
        return Results.BadRequest(new { message = "Enter a valid customer email for the subscription." });
    }

    try
    {
        var subscription = await squareClient.CreateSubscriptionFromCardTokenAsync(package, request, cancellationToken);

        return Results.Json(new
        {
            subscriptionId = subscription.SubscriptionId,
            customerId = subscription.CustomerId,
            cardId = subscription.CardId,
            status = subscription.Status,
            packageName = package.Name
        });
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
    {
        loggerFactory.CreateLogger("SquareSubscription")
            .LogError(ex, "Square custom card subscription creation failed for package {PackageId}", request.PackageId);

        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/square/client-error", (
    [FromBody] SquareClientErrorRequest request,
    ILoggerFactory loggerFactory) =>
{
    loggerFactory.CreateLogger("SquareCheckout")
        .LogWarning(
            "Square client-side error. Package: {PackageId}. Phase: {Phase}. Name: {ErrorName}. Message: {ErrorMessage}. Details: {ErrorDetails}",
            request.PackageId,
            DisplayValue(request.Phase),
            DisplayValue(request.ErrorName),
            DisplayValue(request.ErrorMessage),
            DisplayValue(request.ErrorDetails));

    return Results.NoContent();
});

app.MapRazorPages()
   .WithStaticAssets();

app.Run();

static string DisplayValue(string? value)
{
    return string.IsNullOrWhiteSpace(value) ? "(empty)" : value.Trim();
}

internal sealed record SquareClientErrorRequest(
    string PackageId,
    string? Phase,
    string? ErrorName,
    string? ErrorMessage,
    string? ErrorDetails);
