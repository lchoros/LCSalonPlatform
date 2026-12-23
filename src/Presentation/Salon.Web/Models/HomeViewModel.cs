namespace Salon.Web.Models;

/// <summary>The platform's own page; a salon's address goes straight to its service list (ADR 0139).</summary>
/// <param name="SignUpAvailable">True while <c>Features:SignUp</c> is on (ADR 0075).</param>
public sealed record HomeViewModel(bool SignUpAvailable = false);