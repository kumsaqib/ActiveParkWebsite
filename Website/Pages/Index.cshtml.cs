using System.Net.Mail;
using ActiveParkWebsite.Models;
using ActiveParkWebsite.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Pages;

public class IndexModel(
    IOptions<List<ParkingPackage>> packageOptions,
    IEmailSender emailSender,
    ILogger<IndexModel> logger) : PageModel
{
    public IReadOnlyList<ParkingPackage> Packages { get; private set; } = packageOptions.Value;

    [BindProperty]
    public SupportRequest SupportRequest { get; set; } = new();

    [TempData]
    public string? SupportMessage { get; set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostSupportAsync(CancellationToken cancellationToken)
    {
        Packages = packageOptions.Value;

        if (!ModelState.IsValid)
        {
            SupportMessage = "Please complete all support fields correctly.";
            return Page();
        }

        try
        {
            await emailSender.SendSupportRequestAsync(SupportRequest, cancellationToken);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException)
        {
            logger.LogError(ex, "Support request email failed for {Email}", SupportRequest.Email);
            SupportMessage = "We could not send your support request right now. Please try again shortly.";
            return Page();
        }

        SupportMessage = "Your support request has been submitted.";
        return RedirectToPage("/Index", null, null, "support");
    }
}
