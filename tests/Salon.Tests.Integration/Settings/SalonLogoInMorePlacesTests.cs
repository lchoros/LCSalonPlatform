using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Identity;
using Salon.Core.Payments;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.ClientPortal;
using Salon.Services.Notifications;
using Salon.Services.Payments;
using Salon.Services.Settings;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Settings;

/// <summary>
/// The salon's own logo in more places (ADR 0132, follow-up): at the top of the back office's side menu and the phone's
/// top bar in place of the platform's name, at the top of the HTML part of every email to a client (an absolute address
/// on the salon's own host), and at the top of the printed receipt. Without a logo each place is exactly as before, and
/// one salon's logo never shows in another's.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class SalonLogoInMorePlacesTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    /// <summary>The side menu's brand link and the phone's top bar, character for character as they were before logos.</summary>
    private const string BrandLinkAsBefore = "<a href=\"/admin\" data-testid=\"brand-link\" class=\"brand-line flex min-h-14 items-center border-b border-stone-200 px-4 text-lg font-semibold tracking-tight\">Salon Platform</a>";
    private const string TopBarAsBefore = "<span class=\"truncate text-lg font-semibold tracking-tight\">Salon Platform</span>";

    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly Instant ReminderNow = London.AtStrictly(new LocalDateTime(2026, 11, 20, 14, 0)).ToInstant();

    private Tenant _studio = null!;
    private Tenant _polish = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        factory.Emails.Clear();
        factory.Sms.Clear();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Without_a_logo_the_side_menu_and_the_top_bar_are_exactly_as_before()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        foreach (var path in new[] { "/admin", "/admin/look", "/admin/settings/look" })
        {
            var html = await GetOkAsync(owner, path);
            html.ShouldContain(BrandLinkAsBefore, Case.Sensitive, path);
            html.ShouldContain(TopBarAsBefore, Case.Sensitive, path);
            html.ShouldNotContain("menu-salon-logo", Case.Sensitive, path);
            html.ShouldNotContain("salon-logo-plate", Case.Sensitive, path);
        }
    }

    [Fact]
    public async Task With_a_logo_the_side_menu_and_the_top_bar_show_it_small_with_the_salons_name_as_alt_text_for_every_role()
    {
        var logo = await SetLogoAsync(_studio.Id, 400, 100);

        foreach (var role in new[] { Role.Owner, Role.Manager, Role.Receptionist, Role.Staff })
        {
            using var person = await factory.SignedInClientAsync(HostA, _studio.Id, role);
            var html = await GetOkAsync(person, "/admin/look");
            var image = $"<img src=\"{WebUtility.HtmlEncode(Address(logo))}\" alt=\"Studio 20\" width=\"128\" height=\"32\"";

            var brand = BrandLinkPattern().Match(html);
            brand.Success.ShouldBeTrue(role.ToString());
            brand.Value.ShouldStartWith("<a href=\"/admin\" data-testid=\"brand-link\" class=\"brand-line flex min-h-14 items-center border-b border-stone-200 px-4\">", customMessage: "the same link as the name had");
            brand.Value.ShouldContain(image, Case.Sensitive, role.ToString());
            brand.Value.ShouldContain("data-testid=\"menu-salon-logo\"");
            brand.Value.ShouldContain("class=\"salon-logo-plate");
            brand.Value.ShouldNotContain("Salon Platform", Case.Sensitive, "the picture replaces the words");

            var bar = TopBarPattern().Match(html);
            bar.Success.ShouldBeTrue(role.ToString());
            bar.Value.ShouldContain(image, Case.Sensitive, role.ToString());
            bar.Value.ShouldContain("data-testid=\"bar-salon-logo\"");
            bar.Value.ShouldNotContain("Salon Platform");

            html.ShouldNotContain(BrandLinkAsBefore);
            html.ShouldNotContain(TopBarAsBefore);
        }
    }

    [Fact]
    public async Task A_very_wide_logo_stays_inside_the_menus_box()
    {
        var logo = await SetLogoAsync(_studio.Id, 1200, 120);
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var html = await GetOkAsync(owner, "/admin");

        BrandLinkPattern().Match(html).Value.ShouldContain($"src=\"{WebUtility.HtmlEncode(Address(logo))}\" alt=\"Studio 20\" width=\"160\" height=\"16\"");
    }

    [Fact]
    public async Task Another_salons_back_office_never_shows_this_salons_logo()
    {
        var logo = await SetLogoAsync(_studio.Id, 400, 100);
        using var theirs = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var html = await GetOkAsync(theirs, "/admin");

        html.ShouldNotContain(logo.Id.ToString());
        html.ShouldContain(BrandLinkAsBefore);
        html.ShouldContain(TopBarAsBefore);
    }

    [Fact]
    public async Task The_logo_is_read_once_per_request_and_read_afresh_after_a_change()
    {
        var first = await SetLogoAsync(_studio.Id, 400, 100);
        await using var scope = factory.CreateTenantScope(_studio.Id);
        var logos = scope.ServiceProvider.GetRequiredService<ISalonLogoService>();
        (await logos.CurrentAsync()).ShouldNotBeNull().Id.ShouldBe(first.Id);

        // Removed behind this request's back: the request keeps what it read, so a page shows one logo throughout.
        await using (var other = factory.CreateTenantScope(_studio.Id))
        {
            await other.ServiceProvider.GetRequiredService<SalonDbContext>().SalonLogos.ExecuteDeleteAsync();
        }

        (await logos.CurrentAsync()).ShouldNotBeNull("read once per request").Id.ShouldBe(first.Id);

        // A change made in the same request is seen at once.
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            (await logos.SetAsync(Png(200, 100))).ShouldBe(SalonLogoOutcome.Saved);
            await transaction.CommitAsync();
        }

        var second = (await logos.CurrentAsync()).ShouldNotBeNull();
        second.Id.ShouldNotBe(first.Id);
        second.Size.ShouldBe(new PictureSize(200, 100));
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            (await logos.RemoveAsync()).ShouldBeTrue();
            await transaction.CommitAsync();
        }

        (await logos.CurrentAsync()).ShouldBeNull();

        // The memory belongs to one salon: the other salon in the same scope reads its own (none).
        await SetLogoAsync(_studio.Id, 400, 100);
        await using var shared = factory.CreateTenantScope(_studio.Id);
        var sharedLogos = shared.ServiceProvider.GetRequiredService<ISalonLogoService>();
        (await sharedLogos.CurrentAsync()).ShouldNotBeNull();
        shared.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(_polish.Id);
        (await sharedLogos.CurrentAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task Without_a_logo_a_reminder_email_is_exactly_as_before()
    {
        var olivia = await ReminderAsync(_studio.Id, "olivia@example.com");

        var email = factory.Emails.Messages.ShouldHaveSingleItem();
        email.To.ShouldBe("olivia@example.com");
        var text = email.TextBody.ShouldNotBeNull();
        email.HtmlBody.ShouldBe(EmailBodies.ToHtml(text), "byte for byte the HTML of the text, as before");
        email.HtmlBody.ShouldNotContain("<img");
        olivia.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task With_a_logo_a_reminder_email_starts_with_it_at_its_absolute_address_and_the_text_part_is_unchanged()
    {
        await ReminderAsync(_studio.Id, "before@example.com");
        var before = factory.Emails.Messages.ShouldHaveSingleItem();
        factory.Emails.Clear();
        var logo = await SetLogoAsync(_studio.Id, 400, 100);

        await ReminderAsync(_studio.Id, "after@example.com", hoursAhead: 25);

        var email = factory.Emails.Messages.ShouldHaveSingleItem();
        var absolute = $"https://studio-20.localhost/salon-logo/{logo.Id}?v={PictureRules.VersionOf(logo.UpdatedAt)}";
        var header = $"<p><img src=\"{absolute}\" alt=\"Studio 20\" width=\"160\" height=\"40\"></p>\n";
        email.HtmlBody.ShouldStartWith(header);
        email.HtmlBody.ShouldBe(header + EmailBodies.ToHtml(email.TextBody.ShouldNotBeNull()));
        email.TextBody.ShouldNotContain("salon-logo", Case.Sensitive, "the plain-text part carries no picture");
        email.TextBody.Replace("Sat 21 Nov, 15:00", "Sat 21 Nov, 14:00", StringComparison.Ordinal).ShouldBe(before.TextBody, "the words are those of the email without a logo");
        Uri.TryCreate(absolute, UriKind.Absolute, out var uri).ShouldBeTrue();
        uri!.Scheme.ShouldBe(Uri.UriSchemeHttps);
    }

    [Fact]
    public async Task Another_salons_emails_never_carry_this_salons_logo()
    {
        var logo = await SetLogoAsync(_studio.Id, 400, 100);

        await ReminderAsync(_polish.Id, "jan@example.com");

        var email = factory.Emails.Messages.ShouldHaveSingleItem();
        email.HtmlBody.ShouldNotContain(logo.Id.ToString());
        email.HtmlBody.ShouldBe(EmailBodies.ToHtml(email.TextBody.ShouldNotBeNull()));
    }

    [Fact]
    public async Task The_personal_link_email_and_the_receipt_email_carry_the_logo_too()
    {
        var logo = await SetLogoAsync(_studio.Id, 400, 100);
        var header = $"<p><img src=\"https://studio-20.localhost/salon-logo/{logo.Id}?v={PictureRules.VersionOf(logo.UpdatedAt)}\" alt=\"Studio 20\" width=\"160\" height=\"40\"></p>\n";
        var (staffId, serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        var olivia = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", "+447700900123", "olivia@example.com");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            await scope.ServiceProvider.GetRequiredService<IClientAccessLinkService>().RequestAsync("olivia@example.com");
        }

        var link = factory.Emails.Messages.ShouldHaveSingleItem();
        link.HtmlBody.ShouldBe(header + EmailBodies.ToHtml(link.TextBody.ShouldNotBeNull()));
        factory.Emails.Clear();

        var visit = await PaidVisitAsync(olivia, staffId, serviceId);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            (await scope.ServiceProvider.GetRequiredService<IReceiptService>().EmailAsync(visit)).ShouldBe(ReceiptEmailOutcome.Sent);
        }

        var receipt = factory.Emails.Messages.ShouldHaveSingleItem();
        receipt.HtmlBody.ShouldBe(header + EmailBodies.ToHtml(receipt.TextBody.ShouldNotBeNull()));
    }

    [Fact]
    public async Task The_receipt_shows_the_logo_at_its_top_and_without_one_is_as_before()
    {
        var (staffId, serviceId) = await VisitSeed.SalonAsync(factory, _studio.Id);
        var olivia = await VisitSeed.ClientAsync(factory, _studio.Id, "Olivia", "Brown", "+447700900123", "olivia@example.com");
        var visit = await PaidVisitAsync(olivia, staffId, serviceId);
        using var desk = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);

        var plain = await GetOkAsync(desk, $"/admin/payments/receipt/{visit}");
        var plainReceipt = ReceiptPattern().Match(plain);
        plainReceipt.Success.ShouldBeTrue();
        plainReceipt.Value.ShouldNotContain("<img");
        plainReceipt.Value.ShouldNotContain("receipt-salon-logo");
        plainReceipt.Value.ShouldContain("<h2 class=\"text-lg font-semibold\" data-testid=\"receipt-salon\">Studio 20</h2>");

        var logo = await SetLogoAsync(_studio.Id, 400, 100);
        var html = await GetOkAsync(desk, $"/admin/payments/receipt/{visit}");

        var receipt = ReceiptPattern().Match(html);
        receipt.Success.ShouldBeTrue();
        var image = receipt.Value.IndexOf($"<img src=\"{WebUtility.HtmlEncode(Address(logo))}\" alt=\"\" width=\"160\" height=\"40\"", StringComparison.Ordinal);
        image.ShouldBeGreaterThan(0, "the logo, in the public header's box");
        receipt.Value.ShouldContain("data-testid=\"receipt-salon-logo\"");
        image.ShouldBeLessThan(receipt.Value.IndexOf("data-testid=\"receipt-salon\"", StringComparison.Ordinal), "at the top, above the name, which stays in words");

        // The other salon's receipt of its own visit never shows it.
        var (theirStaff, theirService) = await VisitSeed.SalonAsync(factory, _polish.Id);
        var jan = await VisitSeed.ClientAsync(factory, _polish.Id, "Jan", "Kowalski", "+48500100200");
        var theirVisit = await PaidVisitAsync(jan, theirStaff, theirService, _polish.Id);
        using var theirDesk = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Receptionist);
        var theirs = await GetOkAsync(theirDesk, $"/admin/payments/receipt/{theirVisit}");
        theirs.ShouldNotContain(logo.Id.ToString());
        ReceiptPattern().Match(theirs).Value.ShouldNotContain("<img");
    }

    private static string Address(SalonLogo logo) => $"/salon-logo/{logo.Id}?v={PictureRules.VersionOf(logo.UpdatedAt)}";

    private async Task<SalonLogo> SetLogoAsync(Guid tenantId, int width, int height)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            (await scope.ServiceProvider.GetRequiredService<ISalonLogoService>().SetAsync(Png(width, height))).ShouldBe(SalonLogoOutcome.Saved);
            await transaction.CommitAsync();
        }

        return await db.SalonLogos.AsNoTracking().SingleAsync();
    }

    /// <summary>A client with an email address and a visit a day ahead; the reminder pass sends its email. Returns the client.</summary>
    private async Task<Guid> ReminderAsync(Guid tenantId, string email, int hoursAhead = 24)
    {
        var (staffId, serviceId) = await StaffAndServiceAsync(tenantId);
        var client = await VisitSeed.ClientAsync(factory, tenantId, "Olivia", "Green", email: email);
        var start = ReminderNow + Duration.FromHours(hoursAhead);
        var visit = await VisitSeed.AppointmentAsync(factory, tenantId, client, staffId, serviceId, start, AppointmentStatus.Booked);
        await using var scope = factory.CreateTenantScope(tenantId);
        // Booked a week ago, well before the day-before moment (a visit booked inside it skips that reminder).
        await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Appointments
            .Where(a => a.Id == visit)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, start - Duration.FromDays(7)));
        (await scope.ServiceProvider.GetRequiredService<IAppointmentReminderService>().SendDueAsync(ReminderNow + Duration.FromHours(hoursAhead - 24))).ShouldBe(1);
        return client;
    }

    private async Task<(Guid StaffId, Guid ServiceId)> StaffAndServiceAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var staff = await db.StaffMembers.AsNoTracking().Select(s => s.Id).FirstOrDefaultAsync();
        var service = await db.Services.AsNoTracking().Select(s => s.Id).FirstOrDefaultAsync();
        return staff == Guid.Empty ? await VisitSeed.SalonAsync(factory, tenantId) : (staff, service);
    }

    /// <summary>A cut that began half an hour ago, paid in cash at the checkout.</summary>
    private async Task<Guid> PaidVisitAsync(Guid client, Guid staffId, Guid serviceId, Guid? tenantId = null)
    {
        var tenant = tenantId ?? _studio.Id;
        var start = SystemClock.Instance.GetCurrentInstant() - Duration.FromMinutes(30);
        var visit = await VisitSeed.AppointmentAsync(factory, tenant, client, staffId, serviceId, start, AppointmentStatus.Arrived);
        await using var scope = factory.CreateTenantScope(tenant);
        await scope.ServiceProvider.GetRequiredService<IClientAccountService>().PayBillAsync(visit, PaymentMethod.Cash, [], null);
        return visit;
    }

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>A real PNG of one solid colour, made here so the test needs no file.</summary>
    private static byte[] Png(int width, int height)
    {
        var raw = new byte[height * (1 + (width * 4))];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var at = (y * (1 + (width * 4))) + 1 + (x * 4);
                (raw[at], raw[at + 1], raw[at + 2], raw[at + 3]) = ((byte)30, (byte)20, (byte)40, (byte)255);
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        png.Write(length);
        var typed = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        png.Write(typed);
        Span<byte> crc = stackalloc byte[4];
        var value = 0xFFFFFFFFu;
        foreach (var b in typed)
        {
            value ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(crc, ~value);
        png.Write(crc);
    }

    [GeneratedRegex("<a href=\"/admin\" data-testid=\"brand-link\".*?</a>", RegexOptions.Singleline)]
    private static partial Regex BrandLinkPattern();

    [GeneratedRegex("<span class=\"truncate text-lg font-semibold tracking-tight\">Salon Platform</span>|<span class=\"salon-logo-plate[^\"]*\"[^>]*>\\s*<img[^>]*data-testid=\"bar-salon-logo\"[^>]*>\\s*</span>", RegexOptions.Singleline)]
    private static partial Regex TopBarPattern();

    [GeneratedRegex("<article [^>]*data-testid=\"receipt\".*?</article>", RegexOptions.Singleline)]
    private static partial Regex ReceiptPattern();
}