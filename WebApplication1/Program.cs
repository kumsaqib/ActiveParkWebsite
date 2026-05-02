using ActiveParkWebsite.Models;
using ActiveParkWebsite.Options;
using ActiveParkWebsite.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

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
    catch (InvalidOperationException ex)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/paypal/capture-order", async (
    [FromBody] PayPalCaptureRequest request,
    PayPalClient payPalClient,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.OrderId))
    {
        return Results.BadRequest(new { message = "Order id is required." });
    }

    try
    {
        return Results.Json(await payPalClient.CaptureOrderAsync(request.OrderId, cancellationToken));
    }
    catch (InvalidOperationException ex)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapRazorPages()
   .WithStaticAssets();

app.Run();

internal sealed record PayPalOrderRequest(string PackageId);
internal sealed record PayPalCaptureRequest(string OrderId);
