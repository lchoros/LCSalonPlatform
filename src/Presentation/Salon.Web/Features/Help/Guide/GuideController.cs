using Microsoft.AspNetCore.Mvc;
using Salon.Core.Identity;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Help.Guide;

/// <summary>
/// The guide for the salon's owner at <c>/admin/guide</c> (ADR 0099): one short page, a section for each of the first things they do —
/// the day's appointments, a booking for a client, services, the team, and the page
/// clients book on — each with a picture of the screen, the steps in plain words and a link to
/// the page itself. Anybody signed in may read it; it shows nothing of the salon's data (the pictures are of a
/// made-up salon). The words are resource keys in both languages; the list of sections and their addresses is here.
/// A login sees the way to a page only when it may open it; elsewhere the steps stay and a quiet note says who does
/// the job (ADR 0084, follow-up 2026-12-09).
/// </summary>
[RequireTenant]
[RequireSignedIn]
[Route("admin/guide")]
public sealed class GuideController : SalonControllerBase
{
    public const string Path = "/admin/guide";

    /// <summary>
    /// The sections in the order a new member of the team meets them. The addresses are owned by their slices, and so
    /// are the permissions: each list is the <c>[RequirePermission]</c> set of the page's own controller, which a slice
    /// may not reference, so a test over the routes holds the two together.
    /// </summary>
    public static readonly IReadOnlyList<GuideSection> Sections =
    [
        new("Day", "/admin/appointments", 5, [Permissions.BookingsManage, Permissions.ClientsView]),
        new("Book", "/admin/appointments/new", 4, [Permissions.BookingsManage, Permissions.ClientsView]),
        new("Services", "/admin/services", 5, [Permissions.CatalogManage]),
        new("Staff", "/admin/staff", 4, [Permissions.StaffManage]),
        new("Online", "/book", 5, []),
    ];

    [HttpGet("")]
    public IActionResult Index()
        => View(new GuideViewModel([.. Sections.Select(section => section with { CanOpen = section.Requires.All(Has) })]));

    private bool Has(string permission) => User.HasClaim(UserClaimTypes.Permission, permission);
}

/// <summary>One section of the guide.</summary>
/// <param name="Key">Names its words (<c>Guide.{Key}.Title</c>, <c>.Lead</c>, <c>.Step1</c>…) and its picture.</param>
/// <param name="Path">The page the section is about.</param>
/// <param name="Steps">How many numbered steps it has.</param>
/// <param name="Requires">The permissions the page itself requires; none for a public page.</param>
public sealed record GuideSection(string Key, string Path, int Steps, IReadOnlyList<string> Requires)
{
    /// <summary>Whether the signed-in login may open <see cref="Path"/>: only then does the section offer the way there.</summary>
    public bool CanOpen { get; init; }

    /// <summary>The section's place on the page, for the list at the top.</summary>
    public string Anchor => Key.ToLowerInvariant();

    /// <summary>The picture of the screen: made by the guide's own walk, of a made-up salon.</summary>
    public string Image => $"/img/guide/{Anchor}.jpg";

    public string TitleKey => $"Guide.{Key}.Title";

    public string LeadKey => $"Guide.{Key}.Lead";

    /// <summary>The resource keys of the steps, in order.</summary>
    public IEnumerable<string> StepKeys => Enumerable.Range(1, Steps).Select(n => $"Guide.{Key}.Step{n}");
}

public sealed record GuideViewModel(IReadOnlyList<GuideSection> Sections);