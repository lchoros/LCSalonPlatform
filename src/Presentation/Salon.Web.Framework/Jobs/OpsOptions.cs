namespace Salon.Web.Framework.Jobs;

/// <summary>
/// Who may open the jobs dashboard (ADR 0143), section "Ops": the platform's operator, not a salon's staff. Set only in
/// the server's own settings, never in the repository. Without a name and a password of
/// <see cref="MinPasswordLength"/> characters there is no dashboard at all.
/// </summary>
public sealed class OpsOptions
{
    public const string SectionName = "Ops";

    /// <summary>Long enough that guessing it over the network is hopeless, so the page needs no lockout of its own.</summary>
    public const int MinPasswordLength = 16;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Username) && Password.Length >= MinPasswordLength;
}