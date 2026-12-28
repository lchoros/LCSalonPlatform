using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Salon.Web.Features.Identity.SignUp;

/// <summary>What the browser posts. There is no email among it that counts: the address is the link's (ADR 0169).</summary>
public sealed class SignUpForm
{
    /// <summary>The link, carried through the form so that sending it proves the address again.</summary>
    public string? Token { get; set; }

    public string? SalonName { get; set; }

    public string? Slug { get; set; }

    /// <summary>England first, because the platform starts there.</summary>
    public SignUpCountry Country { get; set; } = SignUpCountry.England;

    public string? DisplayName { get; set; }

    public string? Password { get; set; }

    /// <summary>The proven address, to show; set by the controller, never read from the form.</summary>
    [BindNever]
    public string? Email { get; set; }

    public SignUpCommand ToCommand(string email)
        => new(SalonName ?? string.Empty, Slug ?? string.Empty, Country, DisplayName ?? string.Empty, email, Password ?? string.Empty);
}