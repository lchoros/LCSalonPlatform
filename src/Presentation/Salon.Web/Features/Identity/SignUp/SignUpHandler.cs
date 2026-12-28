using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;
using NodaTime.Text;
using Npgsql;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Identity;
using Salon.Services.Localization;
using Salon.Services.Settings;
using Salon.Web.Framework.Identity;
using Salon.Web.Framework.Legal;

namespace Salon.Web.Features.Identity.SignUp;

/// <summary>
/// Writes the salon and its owner's login in the command's one transaction (ADR 0075). The slug decides the salon's
/// address; the country decides zone, language and currency. The new tenant is put in scope before the user is
/// created, so the login lands in the right salon; a slug taken meanwhile is the database's unique index to refuse.
/// The same form sent twice, one after the other or at the same moment, answers with the salon the first one made: a
/// double tap must not tell the owner that their own new address is taken (ADR 0169).
/// </summary>
public sealed class SignUpHandler(
    SalonDbContext db,
    IUserService users,
    IMutableTenantContext tenantContext,
    ILocalizationService localizer,
    ISettingService settings,
    IOptionsMonitor<OperatorOptions> platform,
    IClock clock,
    ILogger<SignUpHandler> logger) : IRequestHandler<SignUpCommand, SignUpResult>
{
    public async Task<SignUpResult> HandleAsync(SignUpCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var slug = TenantSlugRules.Normalize(request.Slug);
        if (await db.Tenants.AnyAsync(t => t.Slug == slug, cancellationToken))
        {
            return await JustMadeByThemAsync(slug, request.Email, cancellationToken) ? new SignUpResult(slug) : throw Taken();
        }

        var england = request.Country == SignUpCountry.England;
        var tenant = new Tenant
        {
            Slug = slug,
            Name = request.SalonName.Trim(),
            TimeZoneId = england ? "Europe/London" : "Europe/Warsaw",
            Culture = england ? "en-GB" : "pl-PL",
            Currency = england ? "GBP" : "PLN",
            CreatedAt = clock.GetCurrentInstant(),
        };
        db.Tenants.Add(tenant);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two forms with the same address at the same moment. The salon that lost is forgotten, or the next save of
            // this request would try to write it again.
            db.Entry(tenant).State = EntityState.Detached;
            return await JustMadeByThemAsync(slug, request.Email, cancellationToken) ? new SignUpResult(slug) : throw Taken();
        }

        // The new salon is the current one from here, so the owner's login is written into it.
        tenantContext.SetTenant(tenant.Id);
        var owner = await users.CreateAsync(request.Email, request.DisplayName.Trim(), request.Password, Role.Owner, cancellationToken);
        await KeepTermsVersionAsync(cancellationToken);

        // Ids only (the log rule): the salon's name and address are the owner's business, not the log's.
        logger.LogInformation("Salon {TenantId} signed up; owner login {UserId}", tenant.Id, owner.Id);
        return new SignUpResult(slug);
    }

    /// <summary>
    /// Whether the salon at this address was made with this proven email while a link could still have been open. The
    /// login is looked for in that salon, and the scope is given back before a refused form is shown.
    /// </summary>
    private async Task<bool> JustMadeByThemAsync(string slug, string email, CancellationToken cancellationToken)
    {
        var since = clock.GetCurrentInstant() - Duration.FromTimeSpan(SignUpLinks.Lifetime);
        var made = await db.Tenants.AsNoTracking()
            .Where(t => t.Slug == slug && t.IsActive && t.CreatedAt > since)
            .Select(t => (Guid?)t.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (made is null)
        {
            return false;
        }

        tenantContext.SetTenant(made);
        try
        {
            return await users.FindByEmailAsync(email, cancellationToken) is { IsActive: true, Role: Role.Owner };
        }
        finally
        {
            tenantContext.SetTenant(null);
        }
    }

    /// <summary>Which terms the form named (ADR 0174); nothing while the platform has published none.</summary>
    private Task KeepTermsVersionAsync(CancellationToken cancellationToken)
        => platform.CurrentValue.IsComplete
            ? settings.SaveAsync(
                new SignUpTermsSettings
                {
                    TermsOf = LocalDatePattern.Iso.Format(LegalPageDefaults.TermsDate),
                    DataProcessingOf = LocalDatePattern.Iso.Format(LegalPageDefaults.DataProcessingDate),
                },
                cancellationToken)
            : Task.CompletedTask;

    private ValidationException Taken()
        => new([new ValidationFailure(nameof(SignUpCommand.Slug), localizer["Identity.SignUp.Validation.SlugTaken"])]);
}