using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Salon.Core.Tenancy;
using Salon.Web.Framework.Legal;

namespace Salon.Web.Components;

/// <summary>
/// The links to the platform's legal pages (ADR 0174): in the footer of its own address, and as the sentence at both
/// steps of opening a salon. Nothing while those pages do not exist, and nothing on a salon's address.
/// </summary>
public sealed class LegalLinksViewComponent(IOptionsMonitor<OperatorOptions> platform, ITenantContext tenantContext) : ViewComponent
{
    public const string Footer = "Footer";

    public const string Agreement = "Agreement";

    /// <param name="place"><see cref="Footer"/> or <see cref="Agreement"/>.</param>
    public IViewComponentResult Invoke(string place)
        => platform.CurrentValue.IsComplete && tenantContext.TenantId is null ? View(place) : Content(string.Empty);
}