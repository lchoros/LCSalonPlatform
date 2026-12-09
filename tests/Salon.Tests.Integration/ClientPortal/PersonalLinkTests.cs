using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Clients;
using Salon.Core.Messaging;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.ClientPortal;
using Salon.Services.Clients;
using Salon.Services.Messaging;
using Salon.Services.Notifications;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.ClientPortal;

/// <summary>
/// A personal link to "My bookings" (ADR 0113): the link in a message signs the browser in as that client and leaves
/// the address bar clean; a link that is unknown, expired, taken back or another salon's gets one plain page and no
/// session; each use gives it ninety days more; the page that sends the link answers everybody alike and emails only a
/// client it knows; the list shows the last year's visits too; and with the flag off none of it exists.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class PersonalLinkTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string VisitsPath = "/my-bookings";
    private const string LinkPagePath = "/my-bookings/link";
    private const string ClientCookie = "salon.client";
    private const string OliviaEmail = "olivia@example.test";
    private const string OliviaPhone = "07700 900123";
    private const string OliviaE164 = "+447700900123";
    private const string SameAnswer = "If we know you, we have sent your link";

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _staffId;
    private Guid _serviceId;
    private Guid _olivia;
    private Instant _now;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Sms.Clear();
        factory.Emails.Clear();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        (_staffId, _serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        _olivia = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", OliviaE164, OliviaEmail, "Prefers oat milk");
        // Whole seconds: the database keeps microseconds, the clock gives more.
        _now = Instant.FromUnixTimeSeconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeSeconds());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_link_signs_the_browser_in_and_lands_on_the_clean_address_with_the_clients_visits()
    {
        var visit = await VisitSeed.AppointmentAsync(factory, _studio.Id, _olivia, _staffId, _serviceId, _now + Duration.FromDays(3), AppointmentStatus.Booked);
        var url = await IssueAsync(_studio.Id, _olivia, MessageChannel.Email);
        var path = new Uri(url).AbsolutePath;
        var token = path[(path.LastIndexOf('/') + 1)..];
        path.ShouldBe("/my-bookings/link/" + token);
        new Uri(url).Host.ShouldBe(HostA, "the link is on the salon's own address");
        using var browser = factory.ClientFor(HostA);

        var opened = await browser.GetAsync(new Uri(path, UriKind.Relative));

        opened.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        opened.Headers.Location!.OriginalString.ShouldBe(VisitsPath, "the secret leaves the address bar");
        opened.Headers.Location.OriginalString.ShouldNotContain(token, Case.Sensitive);
        AssertPrivateHeaders(opened);
        var cookies = SetCookies(opened, ClientCookie);
        cookies.Count.ShouldBe(2, "the client's own session of ADR 0083, on its two paths");
        cookies.ShouldAllBe(c => c.Contains("httponly", StringComparison.OrdinalIgnoreCase) && !c.Contains("expires=", StringComparison.OrdinalIgnoreCase));
        var page = await GetAsync(browser, VisitsPath);
        page.ShouldContain("data-testid=\"portal-visit\"");
        page.ShouldContain("data-testid=\"portal-visit-service\">Cut<");
        page.ShouldNotContain(token, Case.Sensitive);
        page.ShouldNotContain("oat milk", Case.Sensitive);

        // The short address a text carries forwards to the same door, and is just as private.
        var shortUrl = await IssueAsync(_studio.Id, _olivia, MessageChannel.Sms);
        var shortPath = new Uri(shortUrl).AbsolutePath;
        var shortToken = shortPath[(shortPath.LastIndexOf('/') + 1)..];
        shortPath.ShouldBe("/m/" + shortToken);
        using var phone = factory.ClientFor(HostA);
        var forwarded = await phone.GetAsync(new Uri(shortPath, UriKind.Relative));
        forwarded.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        forwarded.Headers.Location!.OriginalString.ShouldBe("/my-bookings/link/" + shortToken);
        AssertPrivateHeaders(forwarded);
        (await phone.GetAsync(forwarded.Headers.Location)).Headers.Location!.OriginalString.ShouldBe(VisitsPath);

        // Only the hash is stored, and the visit itself was not touched.
        var rows = await LinksAsync(_studio.Id);
        rows.Count.ShouldBe(2);
        rows.ShouldContain(r => r.TokenHash == Salon.Core.Clients.ClientAccessLinkRules.Hash(token) && r.Kind == ClientAccessLinkKind.InMessage && r.ClientId == _olivia);
        rows.ShouldAllBe(r => r.TokenHash != token && r.TokenHash != shortToken);
        (await VisitSeed.AppointmentsOfAsync(factory, _studio.Id, _olivia)).ShouldHaveSingleItem().Id.ShouldBe(visit);
    }

    [Fact]
    public async Task An_unknown_expired_taken_back_or_another_salons_link_gets_one_plain_page_and_no_session()
    {
        var (polishStaff, polishService) = await VisitSeed.SalonAsync(factory, _polish.Id);
        var polishCard = await VisitSeed.ClientAsync(factory, _polish.Id, "Ola", "Nowak", "+48600100200", "ola@example.test");
        await VisitSeed.AppointmentAsync(factory, _polish.Id, polishCard, polishStaff, polishService, _now + Duration.FromDays(2), AppointmentStatus.Booked);
        var expired = Token(await IssueAsync(_studio.Id, _olivia, MessageChannel.Email));
        await InScopeAsync(_studio.Id, db => db.ClientAccessLinks.ExecuteUpdateAsync(s => s.SetProperty(l => l.ExpiresAt, _now - Duration.FromMinutes(1))));
        var revoked = Token(await IssueAsync(_studio.Id, _olivia, MessageChannel.Email));
        await InScopeAsync(_studio.Id, db => db.ClientAccessLinks.Where(l => l.TokenHash == Salon.Core.Clients.ClientAccessLinkRules.Hash(revoked)).ExecuteUpdateAsync(s => s.SetProperty(l => l.RevokedAt, _now)));
        var polishToken = Token(await IssueAsync(_polish.Id, polishCard, MessageChannel.Email));
        var studioToken = Token(await IssueAsync(_studio.Id, _olivia, MessageChannel.Email));
        var unknown = Salon.Core.Clients.ClientAccessLinkRules.GenerateToken();

        var answers = new List<string>();
        foreach (var (host, token) in new[] { (HostA, unknown), (HostA, expired), (HostA, revoked), (HostA, polishToken), (HostB, studioToken), (HostA, "not-a-link"), (HostA, studioToken + "x") })
        {
            using var browser = factory.ClientFor(host);
            var response = await browser.GetAsync(new Uri("/my-bookings/link/" + token, UriKind.Relative));

            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{host} {token}");
            AssertPrivateHeaders(response);
            SetCookies(response, ClientCookie).ShouldBeEmpty("no session for a link that does not open");
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            html.ShouldContain("data-testid=\"link-not-valid\"");
            html.ShouldContain($"href=\"{LinkPagePath}\" data-testid=\"link-ask-again\"");
            html.ShouldNotContain(token, Case.Sensitive);
            if (host == HostA)
            {
                answers.Add(Shape(html));
            }

            (await browser.GetAsync(new Uri(VisitsPath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.Redirect, "still nobody signed in");
        }

        answers.Distinct(StringComparer.Ordinal).Count().ShouldBe(1, "the page says nothing about why");

        // Each salon's own link still opens at home, and only there.
        using var home = factory.ClientFor(HostA);
        (await home.GetAsync(new Uri("/my-bookings/link/" + studioToken, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        using var polish = factory.ClientFor(HostB);
        (await polish.GetAsync(new Uri("/my-bookings/link/" + polishToken, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        var polishPage = await GetAsync(polish, VisitsPath);
        polishPage.ShouldContain("Twoje nadchodzące wizyty w salonie Salon PL.");
        polishPage.ShouldNotContain("Olivia", Case.Sensitive);
    }

    [Fact]
    public async Task Each_use_stamps_the_link_and_gives_it_ninety_days_from_then()
    {
        var clock = new MovableClock(_now);
        using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(clock);
        }));
        string url;
        using (var scope = TenantScope(host, _studio.Id))
        {
            url = (await scope.ServiceProvider.GetRequiredService<IClientAccessLinkService>().IssueForMessageAsync(_olivia, MessageChannel.Email)).ShouldNotBeNull();
        }

        var path = new Uri(url).AbsolutePath;
        var created = (await LinksAsync(_studio.Id)).ShouldHaveSingleItem();
        created.CreatedAt.ShouldBe(_now);
        created.LastUsedAt.ShouldBeNull();
        created.ExpiresAt.ShouldBe(_now + Duration.FromDays(90));

        clock.Advance(Duration.FromDays(89));
        (await OpenAsync(host, path)).ShouldBeTrue("a day before the ninety are up");
        var used = (await LinksAsync(_studio.Id)).Single();
        used.LastUsedAt.ShouldBe(_now + Duration.FromDays(89));
        used.ExpiresAt.ShouldBe(_now + Duration.FromDays(179));

        clock.Advance(Duration.FromDays(89));
        (await OpenAsync(host, path)).ShouldBeTrue("ninety days from the last use, not from the message");
        clock.Advance(Duration.FromDays(90));
        (await OpenAsync(host, path)).ShouldBeFalse("ninety days without a use");
        (await LinksAsync(_studio.Id)).Single().LastUsedAt.ShouldBe(_now + Duration.FromDays(178), "a refused link is not stamped");
    }

    [Fact]
    public async Task The_request_form_answers_everybody_alike_and_emails_only_a_known_client_with_an_address()
    {
        await VisitSeed.ClientAsync(factory, _studio.Id, "Sophie", "Smith", "+447700900456");
        await VisitSeed.ClientAsync(factory, _studio.Id, "Mia", "Jones", null, "mia@example.test");
        var answers = new List<(HttpStatusCode Status, string? Location, string Headers)>();

        foreach (var (typed, emailed) in new[]
        {
            (OliviaEmail, true),
            ("  OLIVIA@Example.test ", true),
            (OliviaPhone, true),
            ("nobody@example.test", false),
            ("07711 900123", false),
            ("07700 900456", false),
            ("mia@example.test", false),
        })
        {
            factory.Emails.Clear();
            using var browser = factory.ClientFor(HostA);
            var response = await RequestLinkAsync(browser, typed);

            answers.Add((response.StatusCode, response.Headers.Location?.OriginalString, string.Join(",", HeaderNames(response))));
            var flash = await GetAsync(browser, LinkPagePath);
            flash.ShouldContain($"data-testid=\"portal-flash\" class=\"notice notice-ok\">{SameAnswer}");
            if (emailed)
            {
                var email = factory.Emails.Messages.ShouldHaveSingleItem(typed);
                email.To.ShouldBe(OliviaEmail, "the link goes to the address on the card, not to what was typed");
                email.Subject.ShouldBe("Your bookings at Studio 20");
                var link = LinkPattern().Match(email.TextBody.ShouldNotBeNull());
                link.Success.ShouldBeTrue(email.TextBody);
                email.HtmlBody.ShouldContain(link.Value + "\">", Case.Sensitive, "the link is clickable");
                using var device = factory.ClientFor(HostA);
                (await device.GetAsync(new Uri(new Uri(link.Value).AbsolutePath, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
            }
            else
            {
                factory.Emails.Messages.ShouldBeEmpty(typed);
            }
        }

        answers.Distinct().Count().ShouldBe(1, string.Join(" | ", answers));
        answers[0].Status.ShouldBe(HttpStatusCode.Redirect);
        answers[0].Location.ShouldBe(LinkPagePath);
        factory.Sms.Messages.ShouldBeEmpty("asking for the link never costs a text");
        (await LinksAsync(_studio.Id)).ShouldAllBe(l => l.ClientId == _olivia && l.Kind == ClientAccessLinkKind.Asked);
    }

    [Fact]
    public async Task A_fourth_request_in_an_hour_sends_nothing_and_says_the_same()
    {
        using var browser = factory.ClientFor(HostA);
        for (var i = 0; i < 3; i++)
        {
            (await RequestLinkAsync(browser, i == 1 ? OliviaPhone : OliviaEmail)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        factory.Emails.Messages.Count.ShouldBe(3);

        var fourth = await RequestLinkAsync(browser, OliviaEmail);

        fourth.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        fourth.Headers.Location!.OriginalString.ShouldBe(LinkPagePath);
        (await GetAsync(browser, LinkPagePath)).ShouldContain(SameAnswer);
        factory.Emails.Messages.Count.ShouldBe(3, "the number and the email count together, per client");
    }

    [Fact]
    public async Task Rapid_posts_from_one_address_are_limited_like_the_code_request()
    {
        using var limited = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["PublicBooking:SmsCodeRateLimit:PermitLimit"] = "2" })));
        using var browser = ClientOf(limited, HostA);
        var form = await GetAsync(browser, LinkPagePath);

        for (var i = 0; i < 2; i++)
        {
            (await PostFormAsync(browser, LinkPagePath, form, ("EmailOrPhone", "nobody@example.test"))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        var third = await PostFormAsync(browser, LinkPagePath, form, ("EmailOrPhone", "nobody@example.test"));
        third.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        third.Headers.RetryAfter.ShouldNotBeNull();
    }

    [Fact]
    public async Task The_form_needs_its_anti_forgery_token_and_says_what_was_typed_wrong_without_sending_anything()
    {
        using var browser = factory.ClientFor(HostA);
        var form = await GetAsync(browser, LinkPagePath);
        form.ShouldContain("data-testid=\"portal-link-form\"");
        form.ShouldContain("<label for=\"EmailOrPhone\"");
        form.ShouldContain("href=\"/my-bookings/sign-in\" data-testid=\"portal-text-code\"", Case.Sensitive, "the text code stays, for a client with no email");

        var noToken = await browser.PostAsync(new Uri(LinkPagePath, UriKind.Relative), new FormUrlEncodedContent([new("EmailOrPhone", OliviaEmail)]));
        noToken.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var blank = await PostFormAsync(browser, LinkPagePath, form, ("EmailOrPhone", "  "));
        blank.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await blank.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"portal-contact-error\">Enter your email address or mobile number.<");
        var unreadable = await PostFormAsync(browser, LinkPagePath, form, ("EmailOrPhone", "olivia at home"));
        unreadable.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await unreadable.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"portal-contact-error\">Enter an email address like name@example.com, or a mobile number.<");

        factory.Emails.Messages.ShouldBeEmpty();
        (await LinksAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_tag_puts_the_link_in_an_email_and_a_text_while_the_flag_is_on_and_nothing_while_it_is_off()
    {
        var visit = await VisitSeed.AppointmentAsync(factory, _studio.Id, _olivia, _staffId, _serviceId, _now + Duration.FromDays(3), AppointmentStatus.Booked);
        const string ownText = "{{SalonName}}: see you {{AppointmentStart}}. Your bookings: {{MyBookingsUrl}}";
        await ScopedAsync<IMessageTemplateService>(_studio.Id, s => s.SaveOverrideAsync(MessageTemplateCatalog.BookingConfirmation, MessageChannel.Sms, "en-GB", null, ownText));

        // On: the default email carries its new line, the salon's own text carries the short link.
        await SendConfirmationAsync(factory.Services, visit);
        var email = factory.Emails.Messages.ShouldHaveSingleItem();
        var emailLink = LinkPattern().Match(email.TextBody.ShouldNotBeNull());
        emailLink.Success.ShouldBeTrue(email.TextBody);
        email.TextBody.ShouldContain("All your bookings with us: " + emailLink.Value + "\n");
        var text = factory.Sms.Messages.ShouldHaveSingleItem();
        var textLink = ShortLinkPattern().Match(text.Body);
        textLink.Success.ShouldBeTrue(text.Body);
        text.Body.ShouldEndWith("Your bookings: " + textLink.Value);
        (await LinksAsync(_studio.Id)).Count.ShouldBe(2, "one link for each message");
        using (var device = factory.ClientFor(HostA))
        {
            var forwarded = await device.GetAsync(new Uri(new Uri(textLink.Value).AbsolutePath, UriKind.Relative));
            (await device.GetAsync(forwarded.Headers.Location)).Headers.Location!.OriginalString.ShouldBe(VisitsPath, "the text's link opens the list too");
        }

        // A message whose wording does not use the tag makes no link.
        await ScopedAsync<IMessageTemplateService>(_studio.Id, s => s.SaveOverrideAsync(MessageTemplateCatalog.BookingConfirmation, MessageChannel.Sms, "en-GB", null, "{{SalonName}}: see you {{AppointmentStart}}."));
        factory.Sms.Clear();
        await SendConfirmationAsync(factory.Services, visit, MessageChannel.Sms);
        (await LinksAsync(_studio.Id)).Count.ShouldBe(2);
        await ScopedAsync<IMessageTemplateService>(_studio.Id, s => s.SaveOverrideAsync(MessageTemplateCatalog.BookingConfirmation, MessageChannel.Sms, "en-GB", null, ownText));

        // Off: the email loses the line, the text renders nothing in its place, and no link is made.
        using var off = FlagOff();
        var offSms = off.Services.GetRequiredService<RecordingSmsSender>();
        var offEmails = off.Services.GetRequiredService<RecordingEmailSender>();
        offSms.Clear();
        offEmails.Clear();
        await SendConfirmationAsync(off.Services, visit);
        var plain = offEmails.Messages.ShouldHaveSingleItem().TextBody.ShouldNotBeNull();
        plain.ShouldNotContain("All your bookings");
        plain.ShouldNotContain("/my-bookings");
        plain.ShouldContain("To change or cancel it, use this link: ");
        plain.ShouldContain("\nSee you soon.");
        offSms.Messages.ShouldHaveSingleItem().Body.ShouldEndWith("Your bookings: ");
        (await LinksAsync(_studio.Id)).Count.ShouldBe(2, "nothing was made while the flag was off");
    }

    [Fact]
    public async Task A_client_who_cannot_sign_in_gets_the_email_without_the_line_and_no_link_is_made()
    {
        // No number on the card: the client's own pages hang on a proven number (ADR 0083), so there is nothing to open.
        var mia = await VisitSeed.ClientAsync(factory, _studio.Id, "Mia", "Jones", null, "mia@example.test");
        var visit = await VisitSeed.AppointmentAsync(factory, _studio.Id, mia, _staffId, _serviceId, _now + Duration.FromDays(3), AppointmentStatus.Booked);

        await SendConfirmationAsync(factory.Services, visit, MessageChannel.Email);

        factory.Emails.Messages.ShouldHaveSingleItem().TextBody.ShouldNotBeNull().ShouldNotContain("All your bookings");
        (await LinksAsync(_studio.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_default_texts_stay_one_text_and_the_default_emails_of_confirmation_and_reminder_carry_the_link()
    {
        // A realistic salon address and the longest date the format writes.
        const string cancelUrl = "https://studio-20.salon.example/v/abcdefghijklmnopqrstuv";
        var personal = "https://studio-20.salon.example/m/" + new string('a', Salon.Core.Clients.ClientAccessLinkRules.TokenLength);
        var tokens = MessageTokens.Empty
            .Add("SalonName", "Studio 20")
            .Add("ClientFirstName", "Olivia")
            .Add("ServiceName", "Cut and blow-dry")
            .Add("StaffName", "Anna")
            .Add("AppointmentStart", "Wed 30 Dec, 10:00")
            .Add("CancelUrl", cancelUrl)
            .Add("BookingUrl", "https://studio-20.salon.example/book")
            .Add("MyBookingsUrl", personal);

        await using var scope = factory.CreateTenantScope(_studio.Id);
        var templates = scope.ServiceProvider.GetRequiredService<IMessageTemplateService>();
        foreach (var key in new[] { MessageTemplateCatalog.BookingConfirmation, MessageTemplateCatalog.BookingReminder, MessageTemplateCatalog.BookingRescheduled, MessageTemplateCatalog.BookingCancelled })
        {
            foreach (var culture in new[] { "en-GB", "pl-PL" })
            {
                var sms = await templates.GetDefaultAsync(key, MessageChannel.Sms, culture);
                MessageTemplateRenderer.Uses(sms.Body, "MyBookingsUrl").ShouldBeFalse($"{key} {culture}: the link does not fit in one text");
                var email = await templates.GetDefaultAsync(key, MessageChannel.Email, culture);
                var carries = key is MessageTemplateCatalog.BookingConfirmation or MessageTemplateCatalog.BookingReminder;
                MessageTemplateRenderer.Uses(email.Body, "MyBookingsUrl").ShouldBe(carries, $"{key} {culture} email");
            }

            var english = MessageTemplateRenderer.Render((await templates.GetDefaultAsync(key, MessageChannel.Sms, "en-GB")).Body, tokens).Text;
            SmsLengthRules.Measure(english).Segments.ShouldBe(1, $"{key}: {english.Length} characters");
        }

        // Why the defaults do not carry it: the confirmation with the link added is two texts.
        var confirmation = MessageTemplateRenderer.Render((await templates.GetDefaultAsync(MessageTemplateCatalog.BookingConfirmation, MessageChannel.Sms, "en-GB")).Body + " Your bookings: {{MyBookingsUrl}}", tokens).Text;
        SmsLengthRules.Measure(confirmation).Segments.ShouldBe(2, $"{confirmation.Length} characters");
    }

    [Fact]
    public async Task The_list_shows_the_last_years_past_visits_newest_first_at_most_twenty_with_nothing_private()
    {
        var statuses = new[] { AppointmentStatus.Completed, AppointmentStatus.NoShow, AppointmentStatus.CancelledByClient, AppointmentStatus.CancelledBySalon, AppointmentStatus.Booked };
        for (var day = 1; day <= 22; day++)
        {
            await VisitSeed.AppointmentAsync(factory, _studio.Id, _olivia, _staffId, _serviceId, _now - Duration.FromDays(day * 7), statuses[(day - 1) % statuses.Length]);
        }

        await InScopeAsync(_studio.Id, db => db.Appointments.ExecuteUpdateAsync(s => s.SetProperty(a => a.Notes, "Paid late last time")));
        var old = await VisitSeed.AppointmentAsync(factory, _studio.Id, _olivia, _staffId, _serviceId, _now - Duration.FromDays(400), AppointmentStatus.Completed);
        var ahead = await VisitSeed.AppointmentAsync(factory, _studio.Id, _olivia, _staffId, _serviceId, _now + Duration.FromDays(2), AppointmentStatus.Booked);
        await InScopeAsync(_studio.Id, db => db.Appointments.Where(a => a.Id == ahead).ExecuteUpdateAsync(s => s.SetProperty(a => a.PublicToken, "visit-ahead-link")));
        await VisitSeed.AppointmentAsync(factory, _studio.Id, _olivia, _staffId, _serviceId, _now + Duration.FromDays(4), AppointmentStatus.CancelledByClient);
        var sophie = await VisitSeed.ClientAsync(factory, _studio.Id, "Sophie", "Smith", "+447700900456");
        var gone = await InScopeAsync(_studio.Id, async db =>
        {
            var service = new Salon.Core.Catalog.Service { Name = "Old perm", Duration = Duration.FromMinutes(30), Price = 50m, Currency = "GBP", IsActive = false };
            db.Services.Add(service);
            await db.SaveChangesAsync();
            return service.Id;
        });
        await VisitSeed.AppointmentAsync(factory, _studio.Id, sophie, _staffId, _serviceId, _now - Duration.FromDays(3), AppointmentStatus.Completed);
        var (polishStaff, polishService) = await VisitSeed.SalonAsync(factory, _polish.Id);
        var polishCard = await VisitSeed.ClientAsync(factory, _polish.Id, "Olivia", "Brown", OliviaE164);
        await VisitSeed.AppointmentAsync(factory, _polish.Id, polishCard, polishStaff, polishService, _now - Duration.FromDays(1), AppointmentStatus.Completed);
        using var browser = await SignedInAsync(HostA, _studio.Id, _olivia);

        var page = await GetAsync(browser, VisitsPath);

        page.ShouldContain("data-testid=\"portal-past-title\">Past visits<");
        page.IndexOf("data-testid=\"portal-visits\"", StringComparison.Ordinal).ShouldBeLessThan(page.IndexOf("data-testid=\"portal-past\"", StringComparison.Ordinal), "upcoming visits first");
        Count(page, "data-testid=\"portal-visit\"").ShouldBe(1, "the cancelled one ahead is neither upcoming nor past");
        page.ShouldContain("data-testid=\"portal-visit-change\"");
        var past = PastRows(page);
        past.Count.ShouldBe(20);
        var times = past.Select(r => DateTimeOffset.Parse(r.When, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        times.ShouldBe(times.OrderByDescending(t => t).ToList(), "newest first");
        times[0].ShouldBe((_now - Duration.FromDays(7)).ToDateTimeOffset(), "seven days ago is the newest; Sophie's and the other salon's are not here");
        past.Select(r => r.State).Take(5).ShouldBe(["Done", "Did not attend", "Cancelled", "Cancelled", string.Empty]);
        past.ShouldAllBe(r => r.Service == "Cut" && r.Staff.Contains("Anna") && r.BookAgain == $"/book/{_serviceId}/staff");
        page.ShouldNotContain(old.ToString(), Case.Insensitive);
        page.ShouldNotContain(ahead.ToString(), Case.Insensitive);
        page.ShouldNotContain("Paid late", Case.Sensitive);
        page.ShouldNotContain("oat milk", Case.Sensitive);
        page.ShouldNotContain("£", Case.Sensitive);
        page.ShouldNotContain("Sophie", Case.Sensitive);
        page.ShouldNotContain("Olivia", Case.Sensitive);

        // A service the salon no longer offers is listed without "Book again".
        await InScopeAsync(_studio.Id, db => db.Appointments.Where(a => a.Start == _now - Duration.FromDays(7)).ExecuteUpdateAsync(s => s.SetProperty(a => a.ServiceId, gone)));
        var after = PastRows(await GetAsync(browser, VisitsPath));
        after[0].Service.ShouldBe("Old perm");
        after[0].BookAgain.ShouldBeNull();
        after.Skip(1).ShouldAllBe(r => r.BookAgain != null);
    }

    [Fact]
    public async Task With_the_flag_off_every_new_address_is_a_404_and_nothing_is_sent()
    {
        var token = Token(await IssueAsync(_studio.Id, _olivia, MessageChannel.Email));
        using var off = FlagOff();
        using var browser = ClientOf(off, HostA);

        foreach (var address in new[] { LinkPagePath, "/my-bookings/link/" + token, "/m/" + token })
        {
            var response = await browser.GetAsync(new Uri(address, UriKind.Relative));
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, address);
            SetCookies(response, ClientCookie).ShouldBeEmpty();
        }

        var bare = await browser.PostAsync(new Uri(LinkPagePath, UriKind.Relative), new FormUrlEncodedContent([new("EmailOrPhone", OliviaEmail)]));
        bare.StatusCode.ShouldBe(HttpStatusCode.NotFound, "the gate answers before the anti-forgery check");
        off.Services.GetRequiredService<RecordingEmailSender>().Messages.ShouldBeEmpty();
        (await LinksAsync(_studio.Id)).Single().LastUsedAt.ShouldBeNull("nothing was opened");

        // Asked for a link in a message while off, the service makes none.
        using var scope = TenantScope(off, _studio.Id);
        (await scope.ServiceProvider.GetRequiredService<IClientAccessLinkService>().IssueForMessageAsync(_olivia, MessageChannel.Email)).ShouldBeNull();
        (await LinksAsync(_studio.Id)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Signing_out_takes_back_every_link_and_so_does_another_email_address_on_the_card()
    {
        var first = new Uri(await IssueAsync(_studio.Id, _olivia, MessageChannel.Email)).AbsolutePath;
        var second = new Uri(await IssueAsync(_studio.Id, _olivia, MessageChannel.Sms)).AbsolutePath;
        using var browser = factory.ClientFor(HostA);
        (await browser.GetAsync(new Uri(first, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        var visits = await GetAsync(browser, VisitsPath);

        var left = await PostFormAsync(browser, "/my-bookings/sign-out", visits);

        left.Headers.Location!.OriginalString.ShouldBe(LinkPagePath, "signed out, the client lands where a link is asked for");
        (await GetAsync(browser, LinkPagePath)).ShouldContain("You have signed out.");
        using var later = factory.ClientFor(HostA);
        (await later.GetAsync(new Uri(first, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound, "a link left in the browser's history opens nothing");
        (await later.GetAsync(new Uri("/my-bookings/link/" + second[(second.LastIndexOf('/') + 1)..], UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // A new link works again; the desk then corrects the email address it was sent to, and it stops.
        var third = new Uri(await IssueAsync(_studio.Id, _olivia, MessageChannel.Email)).AbsolutePath;
        await ScopedAsync<IClientService>(_studio.Id, s => s.UpdateDetailsAsync(_olivia, "Olivia", "Brown", OliviaPhone, OliviaEmail, "Prefers oat milk"));
        using (var same = factory.ClientFor(HostA))
        {
            (await same.GetAsync(new Uri(third, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.Redirect, "the same details change nothing");
        }

        await ScopedAsync<IClientService>(_studio.Id, s => s.UpdateDetailsAsync(_olivia, "Olivia", "Brown", OliviaPhone, "olivia.brown@example.test", "Prefers oat milk"));
        using var after = factory.ClientFor(HostA);
        (await after.GetAsync(new Uri(third, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound, "the link may have gone to an address that was not hers");
    }

    [Fact]
    public async Task Another_mobile_number_on_the_card_takes_back_every_link()
    {
        // A salon may put the link in its texts: one sent to a number typed wrongly must stop when the desk corrects it.
        var texted = new Uri(await IssueAsync(_studio.Id, _olivia, MessageChannel.Sms)).AbsolutePath;
        var link = "/my-bookings/link/" + texted[(texted.LastIndexOf('/') + 1)..];
        using (var before = factory.ClientFor(HostA))
        {
            (await before.GetAsync(new Uri(link, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.Redirect, "the link opens while the number stands");
        }

        await ScopedAsync<IClientService>(_studio.Id, s => s.UpdateDetailsAsync(_olivia, "Olivia", "Brown", "07700 900555", OliviaEmail, "Prefers oat milk"));

        using var after = factory.ClientFor(HostA);
        (await after.GetAsync(new Uri(link, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound, "the text may have gone to a number that was not hers");
    }

    [Fact]
    public async Task A_merged_card_hands_its_links_on_and_an_erased_card_loses_them()
    {
        var duplicate = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "B", "+447700900999");
        var path = new Uri(await IssueAsync(_studio.Id, duplicate, MessageChannel.Email)).AbsolutePath;

        await ScopedAsync<IClientService>(_studio.Id, s => s.MergeAsync(_olivia, duplicate, null));

        (await LinksAsync(_studio.Id)).ShouldHaveSingleItem().ClientId.ShouldBe(_olivia);
        using (var browser = factory.ClientFor(HostA))
        {
            (await browser.GetAsync(new Uri(path, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(VisitsPath, "the same person, on the card that was kept");
        }

        await ScopedAsync<IClientDataService>(_studio.Id, s => s.EraseAsync(_olivia, null));

        (await LinksAsync(_studio.Id)).ShouldBeEmpty();
        using var stranger = factory.ClientFor(HostA);
        (await stranger.GetAsync(new Uri(path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_polish_salon_asks_and_sends_in_polish()
    {
        var ola = await VisitSeed.ClientAsync(factory, _polish.Id, "Ola", "Nowak", "+48600100200", "ola@example.test");
        using var browser = factory.ClientFor(HostB);

        var form = await GetAsync(browser, LinkPagePath);
        form.ShouldContain("Moje wizyty");
        form.ShouldContain("Adres e-mail lub numer telefonu");
        form.ShouldContain("Nie masz e-maila? Kod SMS-em");
        await RequestLinkAsync(browser, "ola@example.test");

        (await GetAsync(browser, LinkPagePath)).ShouldContain("Jeśli Cię znamy, wysłaliśmy Ci link");
        var email = factory.Emails.Messages.ShouldHaveSingleItem();
        email.Subject.ShouldBe("Twoje wizyty w salonie Salon PL");
        email.TextBody.ShouldNotBeNull().ShouldStartWith("Cześć Ola,");
        (await LinksAsync(_polish.Id)).ShouldHaveSingleItem().ClientId.ShouldBe(ola);
        var link = new Uri(LinkPattern().Match(email.TextBody).Value).AbsolutePath;
        var revoked = await browser.GetAsync(new Uri(link + "x", UriKind.Relative));
        WebUtility.HtmlDecode(await revoked.Content.ReadAsStringAsync()).ShouldContain("Ten link już nie działa");
    }

    [Fact]
    public async Task The_log_never_carries_the_secret_or_what_was_typed()
    {
        var log = new CapturingLoggerProvider();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(log)));
        var emails = host.Services.GetRequiredService<RecordingEmailSender>();
        emails.Clear();
        using var browser = ClientOf(host, HostA);

        await RequestLinkAsync(browser, OliviaEmail);
        await RequestLinkAsync(browser, "nobody@example.test");
        var url = LinkPattern().Match(emails.Messages.ShouldHaveSingleItem().TextBody!).Value;
        var token = url[(url.LastIndexOf('/') + 1)..];
        await browser.GetAsync(new Uri(new Uri(url).AbsolutePath, UriKind.Relative));
        await browser.GetAsync(new Uri("/my-bookings/link/" + token + "x", UriKind.Relative));

        var lines = log.Lines.ToList();
        lines.ShouldContain(l => l.Contains("personal link", StringComparison.OrdinalIgnoreCase), "the capture sees the link's own lines");
        foreach (var secret in new[] { token, token[..20], Salon.Core.Clients.ClientAccessLinkRules.Hash(token), OliviaEmail, "nobody@example.test", "Olivia" })
        {
            lines.Where(l => l.Contains(secret, StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty($"'{secret}' is in the log");
        }
    }

    private static void AssertPrivateHeaders(HttpResponseMessage response)
    {
        response.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        response.Headers.GetValues("X-Robots-Tag").Single().ShouldContain("noindex");
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
    }

    private async Task<string> IssueAsync(Guid tenantId, Guid clientId, MessageChannel channel)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return (await scope.ServiceProvider.GetRequiredService<IClientAccessLinkService>().IssueForMessageAsync(clientId, channel)).ShouldNotBeNull();
    }

    private static string Token(string url) => url[(url.LastIndexOf('/') + 1)..];

    /// <summary>A browser signed in through a fresh link of the client's.</summary>
    private async Task<HttpClient> SignedInAsync(string host, Guid tenantId, Guid clientId)
    {
        var path = new Uri(await IssueAsync(tenantId, clientId, MessageChannel.Email)).AbsolutePath;
        var browser = factory.ClientFor(host);
        (await browser.GetAsync(new Uri(path, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        return browser;
    }

    private static async Task<bool> OpenAsync(WebApplicationFactory<Program> host, string path)
    {
        using var browser = ClientOf(host, HostA);
        var response = await browser.GetAsync(new Uri(path, UriKind.Relative));
        return response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.OriginalString == VisitsPath;
    }

    private async Task SendConfirmationAsync(IServiceProvider services, Guid appointmentId, MessageChannel? only = null)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(_studio.Id);
        var data = (await scope.ServiceProvider.GetRequiredService<AppointmentMessageReader>().ReadAsync(appointmentId)).ShouldNotBeNull();
        var tokens = BookingSmsTokens.Confirmation(data.Tenant.Name, data.ClientFirstName, data.ServiceName, data.StaffName, data.Start, data.Zone, data.Culture, "https://studio-20.localhost/v/abc");
        var notifier = scope.ServiceProvider.GetRequiredService<AppointmentNotifier>();
        foreach (var channel in only is { } one ? [one] : new[] { MessageChannel.Sms, MessageChannel.Email })
        {
            (await notifier.SendAsync(channel, MessageTemplateCatalog.BookingConfirmation, data, tokens)).ShouldBeTrue();
        }
    }

    private WebApplicationFactory<Program> FlagOff()
        => factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:ClientPortal"] = "false" })));

    private static AsyncServiceScope TenantScope(WebApplicationFactory<Program> host, Guid tenantId)
    {
        var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        return scope;
    }

    private static HttpClient ClientOf(WebApplicationFactory<Program> host, string hostName)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{hostName}") });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        return client;
    }

    private static async Task<HttpResponseMessage> RequestLinkAsync(HttpClient client, string typed)
        => await PostFormAsync(client, LinkPagePath, await GetAsync(client, LinkPagePath), ("EmailOrPhone", typed));

    private static Task<HttpResponseMessage> PostFormAsync(HttpClient client, string path, string pageWithToken, params (string Name, string Value)[] fields)
        => client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(
            [new("__RequestVerificationToken", IdentityTestClient.AntiForgeryToken(pageWithToken)), .. fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value))]));

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private async Task<List<ClientAccessLink>> LinksAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().ClientAccessLinks.AsNoTracking().OrderBy(l => l.CreatedAt).ToListAsync();
    }

    private async Task InScopeAsync(Guid tenantId, Func<SalonDbContext, Task> act)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await act(scope.ServiceProvider.GetRequiredService<SalonDbContext>());
    }

    private async Task<T> InScopeAsync<T>(Guid tenantId, Func<SalonDbContext, Task<T>> act)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await act(scope.ServiceProvider.GetRequiredService<SalonDbContext>());
    }

    private async Task ScopedAsync<TService>(Guid tenantId, Func<TService, Task> act)
        where TService : notnull
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private static List<string> SetCookies(HttpResponseMessage response, string name)
        => response.Headers.TryGetValues("Set-Cookie", out var values)
            ? [.. values.Where(v => v.StartsWith(name + "=", StringComparison.Ordinal))]
            : [];

    private static string[] HeaderNames(HttpResponseMessage response)
        => [.. response.Headers.Select(h => h.Key).Concat(response.Content.Headers.Select(h => h.Key)).Order(StringComparer.Ordinal)];

    private static string Shape(string html) => TokenFieldPattern().Replace(html, "TOKEN");

    private static int Count(string text, string fragment) => text.Split(fragment).Length - 1;

    /// <summary>The rows of "Past visits" as the page shows them.</summary>
    private static List<PastRow> PastRows(string page)
        => [.. PastRowPattern().Matches(page).Select(m => new PastRow(
            m.Groups["service"].Value,
            m.Groups["when"].Value,
            m.Groups["staff"].Value,
            m.Groups["state"].Success ? m.Groups["state"].Value : string.Empty,
            m.Groups["again"].Success ? m.Groups["again"].Value : null))];

    private sealed record PastRow(string Service, string When, string Staff, string State, string? BookAgain);

    [GeneratedRegex(@"https?://[^\s""<]+/my-bookings/link/[A-Za-z0-9_-]{43}")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"https?://[^\s""<]+/m/[A-Za-z0-9_-]{43}")]
    private static partial Regex ShortLinkPattern();

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"[^\"]+\"")]
    private static partial Regex TokenFieldPattern();

    // Each optional part stays inside its own row ((?!</li>)): a row without "Book again" must not borrow the next one's.
    [GeneratedRegex("data-testid=\"portal-past-visit\".*?data-testid=\"portal-past-service\">(?<service>[^<]*)<.*?datetime=\"(?<when>[^\"]+)\".*?data-testid=\"portal-past-staff\">(?<staff>[^<]*)<(?:(?:(?!</li>).)*?data-testid=\"portal-past-state\">(?<state>[^<]*)<)?(?:(?:(?!</li>).)*?href=\"(?<again>[^\"]+)\" data-testid=\"portal-past-book-again\")?.*?</li>", RegexOptions.Singleline)]
    private static partial Regex PastRowPattern();

    /// <summary>The clock abstraction the host already has (NodaTime's <see cref="IClock"/>), moved by hand.</summary>
    private sealed class MovableClock(Instant start) : IClock
    {
        private long _ticks = start.ToUnixTimeTicks();

        public Instant GetCurrentInstant() => Instant.FromUnixTimeTicks(Interlocked.Read(ref _ticks));

        public void Advance(Duration by) => Interlocked.Add(ref _ticks, by.BclCompatibleTicks);
    }

    /// <summary>Keeps every log line the host writes, with its values, so a test can read what an operator would.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Lines);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(" | ", pairs.Select(p => $"{p.Key}={p.Value}")) : string.Empty;
                lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} [{values}] {exception}");
            }
        }
    }
}