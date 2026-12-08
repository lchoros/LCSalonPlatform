using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Web.Framework.Booking;
using Salon.Web.Framework.Booking.Times;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Lists;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Booking.ChooseStaff;

/// <summary>
/// The step after the service (ADR 0104) at <c>/book/{serviceId}/staff</c>: who would the client like. For the client
/// the person matters most after the service, so it is asked on a page of its own before the days and times. It asks
/// for one service of the visit at a time — the first whose answer is owed, or the one <c>line</c> names — and every
/// answer, "anyone available" included, leads on to the time page with it. Where nothing is to be asked (one person,
/// or every answer given) it sends the client straight on to the times. Plain links: works without script.
/// </summary>
[RequireTenant]
[Route("book")]
public sealed class ChooseStaffController(IDispatcher dispatcher, IVisitBasket basket) : SalonControllerBase
{
    /// <summary>The address value that names which service of the visit is asked about (0 is the first).</summary>
    public const string LineParameter = "line";

    [HttpGet("{serviceId:guid}/staff")]
    public async Task<IActionResult> Index(Guid serviceId, string? staff, string? also, string? with, string? date, string? from, string? start, int? line, CancellationToken cancellationToken)
    {
        var anyone = string.Equals(staff, PublicBookingDefaults.AnyStaff, StringComparison.OrdinalIgnoreCase);
        Guid? staffId = Guid.TryParse(staff, out var id) ? id : null;
        var extras = basket.Read(also, serviceId);
        var visit = await dispatcher.SendAsync(new ChooseStaffQuery(serviceId, staffId, anyone, extras, basket.ReadStaff(with, extras.Count)), cancellationToken);
        if (visit is null)
        {
            return NotFound();
        }

        var lines = visit.Lines;
        var services = lines.Select(l => l.ServiceId).ToList();
        var answers = lines.Select(Answer).ToList();
        // A day asked for on the way here (a message's "a time came up" link) is kept, and so is a time already tapped
        // on the time page before this service was added (ADR 0107): the time page keeps it if the visit still fits.
        (string, string?)[] kept = [("date", Short(date)), ("from", Short(from)), ("start", Short(start))];
        var asked = line is { } named && named >= 0 && named < lines.Count && lines[named].Staff.Count > 1
            ? named
            : lines.ToList().FindIndex(l => l.NeedsStaffChoice);
        if (asked < 0)
        {
            // Nothing to ask: one person does it, or the client has answered already.
            return Redirect(TimePage(services, answers, kept));
        }

        return View(new ChooseStaffViewModel(visit, asked)
        {
            // An answer leads to the times, or to the next service whose answer is still owed.
            AnswerPath = answer =>
            {
                var next = answers.Select((a, i) => i == asked ? answer : a).ToList();
                var owed = lines.Where((l, i) => i != asked && l.NeedsStaffChoice).Any();
                return owed ? StaffPage(services, next, kept) : TimePage(services, next, kept);
            },
            // Back is to where the service was picked: the list, or for an added service the list that adds to the
            // booking, without it. Only a first service asked about again goes back to the booking as it is.
            BackPath = asked > 0 ? AddingList(Without(services, asked), Without(answers, asked), kept) : lines.Count == 1 ? PublicBookingDefaults.BookPath : TimePage(services, answers, kept),
            BackToList = asked > 0 || lines.Count == 1,
        });
    }

    /// <summary>The answer to "who with" for one service as the address carries it: a person, "any", or nothing while it is owed.</summary>
    private static string? Answer(VisitLine line)
        => line.StaffId is { } person ? person.ToString() : line.Anyone && line.Staff.Count > 1 ? PublicBookingDefaults.AnyStaff : null;

    private static string TimePage(List<Guid> services, List<string?> answers, (string, string?)[] kept)
        => ListUrl.Build($"{PublicBookingDefaults.BookPath}/{services[0]}", [.. Carried(services, answers), .. kept]);

    private static string StaffPage(List<Guid> services, List<string?> answers, (string, string?)[] kept)
        => ListUrl.Build($"{PublicBookingDefaults.BookPath}/{services[0]}/staff", [.. Carried(services, answers), .. kept]);

    /// <summary>The list that adds a service to the booking these services and answers make (ADR 0095).</summary>
    private static string AddingList(List<Guid> services, List<string?> answers, (string, string?)[] kept)
        => ListUrl.Build(
            PublicBookingDefaults.BookPath,
            [("add", services[0].ToString()), (VisitBasket.Parameter, VisitBasket.Write(services.Skip(1))), ("staff", answers[0]), (VisitBasket.StaffParameter, VisitBasket.WriteStaff(answers.Skip(1))), .. kept]);

    private static List<T> Without<T>(List<T> list, int index) => [.. list.Where((_, i) => i != index)];

    private static IEnumerable<(string Name, string? Value)> Carried(List<Guid> services, List<string?> answers) =>
    [
        ("staff", answers[0]),
        (VisitBasket.Parameter, VisitBasket.Write(services.Skip(1))),
        (VisitBasket.StaffParameter, VisitBasket.WriteStaff(answers.Skip(1))),
    ];

    /// <summary>A day passed through to the time page, which reads it and drops what it cannot read.</summary>
    private static string? Short(string? value) => value is { Length: > 0 and <= 40 } ? value : null;
}

/// <param name="Asked">Which service of the visit the page asks about (0 is the first).</param>
public sealed record ChooseStaffViewModel(VisitLines Visit, int Asked)
{
    /// <summary>The service the page asks about.</summary>
    public VisitLine Line => Visit.Lines[Asked];

    /// <summary>Where an answer leads: a person's id or "any".</summary>
    public Func<string, string> AnswerPath { get; init; } = _ => string.Empty;

    /// <summary>The way back: the list the service was picked from, or the booking as it is.</summary>
    public string BackPath { get; init; } = PublicBookingDefaults.BookPath;

    /// <summary>"Anyone available" is the answer already given (the page was opened again to change it).</summary>
    public bool AnyoneChosen => Line.Anyone && Line.StaffId is null && Line.Staff.Count > 1;

    /// <summary>A person's own price and length, said only where the people who offer the service charge differently (ADR 0018).</summary>
    public StaffOffer? OwnOffer(Guid personId) => Line.PricesDiffer && Line.Offers.TryGetValue(personId, out var offer) ? offer : null;

    /// <summary>The way back leads to a list of services.</summary>
    public bool BackToList { get; init; } = true;
}