using System.ComponentModel.DataAnnotations;

namespace ActiveParkWebsite.Models;

public sealed class SupportRequest
{
    [Required, StringLength(120)]
    public string FullName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(180)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(2500)]
    public string Notes { get; set; } = string.Empty;
}
