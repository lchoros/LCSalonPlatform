using Microsoft.AspNetCore.Mvc;
using Salon.Services.Localization;
using Salon.Services.Staff;

namespace Salon.Web.Components;

/// <summary>
/// "This login belongs to: — nobody — / each active person" on the add-login and change-login forms (ADR 0125). A view
/// component, not part of a slice: both forms show it and neither may reference the other. A person who already
/// belongs to another login is listed with that login's name and cannot be picked; the form posts
/// <c>StaffMemberId</c>, and the handlers check it again whatever the browser sends.
/// </summary>
public sealed class LoginPersonChoiceViewComponent(IStaffLoginService people, ILocalizationService localizer) : ViewComponent
{
    /// <param name="selected">The person chosen now, or null for nobody.</param>
    /// <param name="userId">The login being changed; null on the form that adds one.</param>
    public async Task<IViewComponentResult> InvokeAsync(Guid? selected, Guid? userId)
    {
        var choices = await people.ChoicesAsync(HttpContext.RequestAborted);
        var options = choices
            .Select(c =>
            {
                var takenByOther = c.LoginId is { } holder && holder != userId;
                return new PersonOption(
                    c.StaffMemberId,
                    takenByOther ? localizer.Format("Identity.Team.Person.Taken", c.DisplayName, c.LoginName) : c.DisplayName,
                    Selected: c.StaffMemberId == selected,
                    Disabled: takenByOther && c.StaffMemberId != selected);
            })
            .ToArray();
        return View(new LoginPersonChoice(options, NobodySelected: options.All(o => !o.Selected)));
    }
}

public sealed record LoginPersonChoice(IReadOnlyList<PersonOption> Options, bool NobodySelected);

public sealed record PersonOption(Guid StaffMemberId, string Label, bool Selected, bool Disabled);