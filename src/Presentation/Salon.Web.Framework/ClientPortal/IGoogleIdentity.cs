namespace Salon.Web.Framework.ClientPortal;

/// <summary>
/// Google as the sign-in needs it (ADR 0163): where to send the browser, and who came back. The only place that knows
/// Google's addresses and talks to them; tests put a pretend one here.
/// </summary>
public interface IGoogleIdentity
{
    /// <summary>Google's page where the client picks an account.</summary>
    Uri AuthorizeUrl(GoogleSignInRequest request);

    /// <summary>
    /// Turns the code Google sent back into the account behind it. Null when Google cannot be reached, refuses the code,
    /// or answers with something that is not meant for us; the log says which, without a word about the person.
    /// </summary>
    Task<GoogleAccount?> ExchangeAsync(string code, string codeVerifier, string nonce, CancellationToken cancellationToken = default);
}

/// <param name="State">Comes back with the browser; sealed (<see cref="IGoogleSignInTickets"/>).</param>
/// <param name="Nonce">Comes back inside Google's token, so a token made for another attempt is refused.</param>
/// <param name="CodeChallenge">The hash of the verifier that is sent with the code (PKCE).</param>
public sealed record GoogleSignInRequest(string State, string Nonce, string CodeChallenge);

/// <param name="IsProven">
/// Google answers for the address: it is verified there, and it is a Gmail address or one of a company whose mail Google
/// runs. Any other address may have changed hands since Google checked it, so it is proven by our own code instead.
/// </param>
public sealed record GoogleAccount(string Email, bool IsProven, string? FirstName = null, string? LastName = null)
{
    /// <summary>Keeps the person out of any log line that prints the record.</summary>
    public override string ToString() => nameof(GoogleAccount);
}