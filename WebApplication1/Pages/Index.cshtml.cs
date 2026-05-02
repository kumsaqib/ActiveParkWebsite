using ActiveParkWebsite.Models;
using ActiveParkWebsite.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ActiveParkWebsite.Pages;

public class IndexModel(IOptions<List<ParkingPackage>> packageOptions, IEmailSender emailSender) : PageModel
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

        await emailSender.SendSupportRequestAsync(SupportRequest, cancellationToken);
        SupportMessage = "Your support request has been submitted.";
        return RedirectToPage("/Index", null, null, "support");
    }
}
