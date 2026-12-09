using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Salon.Core.Identity;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Settings;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Settings;

/// <summary>
/// The salon's own logo (ADR 0132): the owner uploads, replaces and removes it on the Look tab
/// (<c>admin/settings/look</c>); the header of the salon's public pages shows it in place of the name, with the name as
/// its alt text, in a box worked out from its shape; without one the header is exactly as before. Kept and served the
/// way the salon's photos are (ADR 0117): judged by its bytes, at most 512 KB, never SVG, stored as sent (so a clear
/// background stays clear), on the salon's own host under an address that changes with the logo.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class SalonLogoTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string LookPath = "/admin/settings/look";
    private const string LogoPath = LookPath + "/logo";
    private const string BackToLogo = LookPath + "#salon-logo";
    private const string NameInTheHeader = "<a href=\"/\" data-testid=\"header-salon-name\" class=\"inline-flex min-h-11 items-center text-lg font-semibold tracking-tight\">Studio 20</a>";

    private static readonly string[] PublicPages = ["/book", "/about", "/team", "/my-bookings"];

    /// <summary>A real 400 × 100 PNG whose left half is clear and right half a solid purple.</summary>
    private static readonly byte[] WideLogo = RgbaPng(400, 100, (x, _) => x < 200 ? (0, 0, 0, 0) : (91, 63, 224, 255));

    private Tenant _studio = null!;
    private Tenant _polish = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_look_tab_carries_the_logo_form_and_says_the_limits_from_the_rules_before_a_file_is_picked()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var html = await GetOkAsync(owner, LookPath);

        html.ShouldContain("data-testid=\"button-colour-form\"", customMessage: "the colours are still there");
        html.ShouldContain("id=\"salon-logo\"");
        html.ShouldContain($"action=\"{LogoPath}\"");
        html.ShouldContain("enctype=\"multipart/form-data\"");
        html.ShouldContain("accept=\"image/jpeg,image/png,image/webp\"", customMessage: "no SVG in the picker");
        html.ShouldContain("No logo yet.");
        html.ShouldNotContain("data-testid=\"salon-logo-current\"");
        html.ShouldNotContain($"action=\"{LogoPath}/remove\"", customMessage: "nothing to remove");

        // The hint's numbers come from the constants the checks use, so the two cannot drift apart.
        var hint = WebUtility.HtmlDecode(Element(html, "salon-logo-hint"));
        hint.ShouldBe(
            $"A PNG, JPEG or WebP picture of at most {PictureRules.MaxKilobytes} KB. SVG files are not accepted. "
            + $"A wide logo on a transparent background (PNG) looks best, at least {SalonLogoRules.RecommendedMinHeight} px tall. "
            + $"A larger file is made smaller automatically as it is sent, to at most {PictureRules.LogoLongestSide} px on its longest side, and keeps its transparent background.");
        var input = InputTag(html, "salon-logo-file");
        input.ShouldContain("aria-describedby=\"salon-logo-hint salon-logo-shrunk\"");
        input.ShouldContain("data-shrink-picture=\"logo\"");
        input.ShouldContain($"data-shrink-max-bytes=\"{PictureRules.MaxBytes}\"");
        input.ShouldContain($"data-shrink-side=\"{PictureRules.LogoLongestSide}\"");
        input.ShouldContain("data-shrink-keep-clear=\"true\"");
        html.ShouldContain("<p id=\"salon-logo-shrunk\" role=\"status\"");
        html.ShouldContain("<script type=\"module\" src=\"/js/shrink-picture.js");
        html.IndexOf("data-testid=\"button-colour-form\"", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("id=\"salon-logo\"", StringComparison.Ordinal), "the logo comes after the colours");
    }

    [Fact]
    public async Task A_salon_without_a_logo_shows_its_name_in_the_header_exactly_as_before()
    {
        using var visitor = factory.ClientFor(HostA);

        foreach (var path in PublicPages)
        {
            var html = await GetPublicAsync(visitor, path);
            html.ShouldContain(NameInTheHeader, customMessage: path);
            html.ShouldNotContain("salon-logo", customMessage: path);
        }
    }

    [Fact]
    public async Task The_owner_uploads_a_logo_and_every_public_header_shows_it_with_the_salons_name_as_its_alt_text()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await UploadAsync(owner, WideLogo, "my logo.jpg", "image/jpeg");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToLogo);
        var stored = (await LogoAsync(_studio.Id)).ShouldNotBeNull();
        stored.ContentType.ShouldBe("image/png", "what the bytes are, not what the browser or the name said");
        stored.Bytes.ShouldBe(WideLogo);
        (stored.Width, stored.Height).ShouldBe((400, 100));
        var address = Address(stored);

        var tab = await GetOkAsync(owner, LookPath);
        tab.ShouldContain("<p role=\"status\" data-testid=\"salon-logo-flash\" class=\"notice notice-ok\">Logo saved.</p>");
        tab.ShouldContain($"<img src=\"{WebUtility.HtmlEncode(address)}\" alt=\"Studio 20\" width=\"160\" height=\"40\"", customMessage: "the current logo, as clients see it");
        tab.ShouldContain("data-testid=\"salon-logo-current\"");

        using var visitor = factory.ClientFor(HostA);
        foreach (var path in PublicPages)
        {
            var html = await GetPublicAsync(visitor, path);
            var link = HeaderLink(html);
            link.ShouldNotBeNull(path).ShouldStartWith("<a href=\"/\" data-testid=\"header-salon-name\"", customMessage: "the same link as the name had");
            link.ShouldContain($"<img src=\"{WebUtility.HtmlEncode(address)}\" alt=\"Studio 20\" width=\"160\" height=\"40\"", customMessage: path);
            link.ShouldNotContain(">Studio 20<", customMessage: "the picture says the name; it is not written beside it as well");
            html.ShouldNotContain(NameInTheHeader, customMessage: path);
        }
    }

    [Fact]
    public async Task A_very_wide_and_a_tall_logo_each_get_a_box_inside_the_header_from_their_shape()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        using var visitor = factory.ClientFor(HostA);

        (await UploadAsync(owner, RgbaPng(1200, 120, (_, _) => (20, 20, 20, 255)))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        HeaderLink(await GetOkAsync(visitor, "/book")).ShouldNotBeNull().ShouldContain("width=\"240\" height=\"24\"");

        (await UploadAsync(owner, RgbaPng(300, 600, (_, _) => (20, 20, 20, 255)))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        HeaderLink(await GetOkAsync(visitor, "/book")).ShouldNotBeNull().ShouldContain("width=\"20\" height=\"40\"");
    }

    [Fact]
    public async Task Replacing_the_logo_keeps_one_logo_and_changes_its_address()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var first = (await LogoAsync(_studio.Id)).ShouldNotBeNull();
        var replacement = RgbaPng(200, 100, (_, _) => (10, 120, 80, 255));

        (await UploadAsync(owner, replacement)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await LogoCountAsync(_studio.Id)).ShouldBe(1, "one logo per salon: a new one replaces it");
        var second = (await LogoAsync(_studio.Id)).ShouldNotBeNull();
        second.Bytes.ShouldBe(replacement);
        Address(second).ShouldNotBe(Address(first), "a browser that kept the old logo is given a new address");
        second.UpdatedAt.ShouldBeGreaterThan(first.UpdatedAt);
        using var visitor = factory.ClientFor(HostA);
        var header = HeaderLink(await GetOkAsync(visitor, "/book")).ShouldNotBeNull();
        header.ShouldContain(WebUtility.HtmlEncode(Address(second)));
        header.ShouldContain("width=\"80\" height=\"40\"");

        // The old address now answers with the new logo, and says it must be asked for again.
        var stale = await visitor.GetAsync(new Uri(Address(first), UriKind.Relative));
        stale.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await stale.Content.ReadAsByteArrayAsync()).ShouldBe(replacement);
        stale.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-cache");
    }

    [Fact]
    public async Task Removing_asks_first_then_deletes_the_logo_and_the_name_is_text_again()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var logo = (await LogoAsync(_studio.Id)).ShouldNotBeNull();

        // The no-script confirm of ADR 0092/0123: "Remove logo" only opens the question; the post is the answer inside it.
        var tab = await GetOkAsync(owner, LookPath);
        var ask = RemoveAskPattern().Match(tab);
        ask.Success.ShouldBeTrue("the remove form sits inside a confirm disclosure");
        ask.Groups["summary"].Value.ShouldBe("Remove logo");
        ask.Groups["panel"].Value.ShouldContain($"<form method=\"post\" action=\"{LogoPath}/remove\"");
        ask.Groups["panel"].Value.ShouldContain("Remove the logo? Your pages will show the name of the salon instead.");
        ask.Groups["panel"].Value.ShouldContain("Yes, remove the logo</button>");
        tab.Replace(ask.Value, string.Empty, StringComparison.Ordinal).ShouldNotContain("/logo/remove\"", customMessage: "no remove form outside the question");
        ((int)(await owner.GetAsync(new Uri(LogoPath + "/remove", UriKind.Relative))).StatusCode).ShouldBeGreaterThanOrEqualTo(400, "a plain visit removes nothing");
        (await LogoCountAsync(_studio.Id)).ShouldBe(1);

        var response = await PostWithTokenAsync(owner, LogoPath + "/remove");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToLogo);
        (await LogoCountAsync(_studio.Id)).ShouldBe(0, "removed means deleted");
        var after = await GetOkAsync(owner, LookPath);
        after.ShouldContain("Logo removed.");
        after.ShouldContain("No logo yet.");
        using var visitor = factory.ClientFor(HostA);
        (await GetOkAsync(visitor, "/book")).ShouldContain(NameInTheHeader);
        (await visitor.GetAsync(new Uri(Address(logo), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // A second press (another tab) finds nothing and says nothing untrue.
        var again = await PostWithTokenAsync(owner, LogoPath + "/remove");
        again.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, LookPath)).ShouldNotContain("Logo removed.");
    }

    [Fact]
    public async Task Too_large_not_a_picture_an_svg_a_gif_a_picture_of_no_size_and_an_empty_post_are_refused_beside_the_form()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        await RefusedAsync(owner, Padded(WideLogo, PictureRules.MaxBytes + 1), $"That logo is larger than {PictureRules.MaxKilobytes} KB.");
        await RefusedAsync(owner, Padded(WideLogo, 6 * 1024 * 1024), $"That logo is larger than {PictureRules.MaxKilobytes} KB.");
        await RefusedAsync(owner, Encoding.UTF8.GetBytes("name,price\nCut,20\n"), "That file is not a PNG, JPEG or WebP picture.");
        await RefusedAsync(owner, Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"), "SVG files are not accepted", "logo.svg", "image/svg+xml");
        await RefusedAsync(owner, Encoding.ASCII.GetBytes("GIF89a\u0001\u0000\u0001\u0000\u0000\u0000\u0000"), "That file is not a PNG, JPEG or WebP picture.", "logo.gif", "image/gif");
        // A PNG signature with nothing after it: its size cannot be read, so it is no picture.
        await RefusedAsync(owner, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0], "That file is not a PNG, JPEG or WebP picture.");

        using (var noFile = new MultipartFormDataContent { { new StringContent(await TokenAsync(owner)), "__RequestVerificationToken" } })
        {
            (await owner.PostAsync(new Uri(LogoPath, UriKind.Relative), noFile)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        Problem(await GetOkAsync(owner, LookPath)).ShouldBe("Choose a logo first.");
        await RefusedAsync(owner, [], "Choose a logo first.");
        (await LogoCountAsync(_studio.Id)).ShouldBe(0);

        // Exactly at the limit is taken.
        (await UploadAsync(owner, Padded(WideLogo, PictureRules.MaxBytes))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LogoAsync(_studio.Id)).ShouldNotBeNull().Bytes.Length.ShouldBe(PictureRules.MaxBytes);
    }

    [Fact]
    public async Task A_refused_file_leaves_the_logo_that_was_there()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var before = (await LogoAsync(_studio.Id)).ShouldNotBeNull();

        await RefusedAsync(owner, Encoding.UTF8.GetBytes("<svg/>"), "SVG files are not accepted", "logo.svg", "image/svg+xml");

        var after = (await LogoAsync(_studio.Id)).ShouldNotBeNull();
        after.Bytes.ShouldBe(WideLogo);
        after.UpdatedAt.ShouldBe(before.UpdatedAt);
    }

    [Fact]
    public async Task A_transparent_png_is_served_byte_for_byte_with_its_clear_parts_and_the_picture_only_headers()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var logo = (await LogoAsync(_studio.Id)).ShouldNotBeNull();
        using var visitor = factory.ClientFor(HostA);

        var response = await visitor.GetAsync(new Uri(Address(logo), UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().ToString().ShouldBe("image/png");
        var served = await response.Content.ReadAsByteArrayAsync();
        served.ShouldBe(WideLogo, "nothing re-encodes the logo, so nothing can lay it on a colour");
        var pixels = DecodeRgba(served);
        pixels.ColourType.ShouldBe((byte)6, "still a PNG with an alpha channel");
        pixels.Alpha(10, 50).ShouldBe((byte)0, "the left half is still clear");
        pixels.Alpha(300, 50).ShouldBe((byte)255);
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("Content-Security-Policy").ShouldBe(["default-src 'none'; style-src 'unsafe-inline'; sandbox"]);
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("public, max-age=31536000, immutable");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{PictureRules.VersionOf(logo.UpdatedAt)}\"");

        using var again = new HttpRequestMessage(HttpMethod.Get, new Uri($"/salon-logo/{logo.Id}", UriKind.Relative));
        again.Headers.IfNoneMatch.ParseAdd($"\"{PictureRules.VersionOf(logo.UpdatedAt)}\"");
        (await visitor.SendAsync(again)).StatusCode.ShouldBe(HttpStatusCode.NotModified);
        (await owner.GetAsync(new Uri(Address(logo), UriKind.Relative))).Headers.CacheControl.ShouldNotBeNull().Public.ShouldBeFalse("a signed-in copy stays in that browser");
    }

    [Fact]
    public async Task A_manager_a_receptionist_and_a_staff_login_cannot_upload_or_remove_the_logo()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        foreach (var role in new[] { Role.Manager, Role.Receptionist, Role.Staff })
        {
            using var other = await factory.SignedInClientAsync(HostA, _studio.Id, role);
            var token = IdentityTestClient.AntiForgeryToken(await GetOkAsync(other, "/account/password"));

            using var form = FileForm(RgbaPng(10, 10, (_, _) => (0, 0, 0, 255)), "logo.png", "image/png");
            form.Add(new StringContent(token), "__RequestVerificationToken");
            var upload = await other.PostAsync(new Uri(LogoPath, UriKind.Relative), form);
            var remove = await other.PostAsync(new Uri(LogoPath + "/remove", UriKind.Relative), new FormUrlEncodedContent([new("__RequestVerificationToken", token)]));

            foreach (var response in new[] { upload, remove })
            {
                response.StatusCode.ShouldBe(HttpStatusCode.Redirect, role.ToString());
                response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied", role.ToString());
            }
        }

        (await LogoAsync(_studio.Id)).ShouldNotBeNull().Bytes.ShouldBe(WideLogo);
    }

    [Fact]
    public async Task Without_the_anti_forgery_token_or_a_sign_in_nothing_changes()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        using var unsigned = FileForm(RgbaPng(10, 10, (_, _) => (0, 0, 0, 255)), "logo.png", "image/png");
        (await owner.PostAsync(new Uri(LogoPath, UriKind.Relative), unsigned)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await owner.PostAsync(new Uri(LogoPath + "/remove", UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var anonymous = factory.ClientFor(HostA);
        using var again = FileForm(RgbaPng(10, 10, (_, _) => (0, 0, 0, 255)), "logo.png", "image/png");
        var noSignIn = await anonymous.PostAsync(new Uri(LogoPath, UriKind.Relative), again);
        noSignIn.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        noSignIn.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");

        (await LogoAsync(_studio.Id)).ShouldNotBeNull().Bytes.ShouldBe(WideLogo);
    }

    [Fact]
    public async Task Another_salon_never_sees_serves_or_removes_this_salons_logo()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var logo = (await LogoAsync(_studio.Id)).ShouldNotBeNull();
        using var polishVisitor = factory.ClientFor(HostB);
        using var polishOwner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        using var platform = factory.ClientFor("localhost");

        // Asking for this salon's logo on the other salon's host, signed in there or not, or on the bare domain.
        (await polishVisitor.GetAsync(new Uri(Address(logo), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await polishOwner.GetAsync(new Uri(Address(logo), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await platform.GetAsync(new Uri(Address(logo), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var polishBook = await GetOkAsync(polishVisitor, "/book");
        polishBook.ShouldNotContain("salon-logo");
        polishBook.ShouldNotContain(logo.Id.ToString());
        polishBook.ShouldContain(">Salon PL</a>", customMessage: "the other salon keeps its name as text");
        (await GetOkAsync(polishOwner, LookPath)).ShouldNotContain(logo.Id.ToString());

        // The other owner's remove removes only their own (none).
        (await PostWithTokenAsync(polishOwner, LogoPath + "/remove")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LogoAsync(_studio.Id)).ShouldNotBeNull().Bytes.ShouldBe(WideLogo);
        (await LogoCountAsync(_polish.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task Two_uploads_at_the_same_moment_leave_one_logo()
    {
        using var start = new ManualResetEventSlim();
        var uploads = Enumerable.Range(1, 4).Select(i => Task.Run(async () =>
        {
            await using var scope = factory.CreateTenantScope(_studio.Id);
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var logos = scope.ServiceProvider.GetRequiredService<ISalonLogoService>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            start.Wait();
            var outcome = await logos.SetAsync(RgbaPng(10 * i, 10, (_, _) => (0, 0, 0, 255)));
            await transaction.CommitAsync();
            return outcome;
        })).ToList();
        start.Set();

        (await Task.WhenAll(uploads)).ShouldAllBe(outcome => outcome == SalonLogoOutcome.Saved);
        (await LogoCountAsync(_studio.Id)).ShouldBe(1);
    }

    [Fact]
    public async Task The_form_the_hint_the_answers_and_the_header_are_in_the_salons_language()
    {
        using var owner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var tab = await GetOkAsync(owner, LookPath);
        tab.ShouldContain(">Logo salonu</h2>");
        tab.ShouldContain("Kolor przycisków", customMessage: "the colours keep their name");
        WebUtility.HtmlDecode(Element(tab, "salon-logo-hint")).ShouldBe(
            $"Plik PNG, JPEG lub WebP, najwyżej {PictureRules.MaxKilobytes} KB. Pliki SVG nie są przyjmowane. "
            + $"Najlepiej wygląda szerokie logo na przezroczystym tle (PNG), co najmniej {SalonLogoRules.RecommendedMinHeight} px wysokości. "
            + $"Większy plik zostanie przy wysyłaniu automatycznie zmniejszony, do najwyżej {PictureRules.LogoLongestSide} px na dłuższym boku, i zachowa przezroczyste tło.");
        tab.ShouldContain("Nie masz jeszcze logo.");

        await RefusedAsync(owner, Encoding.UTF8.GetBytes("<svg/>"), "Pliki SVG nie są przyjmowane", "logo.svg", "image/svg+xml");
        await RefusedAsync(owner, Padded(WideLogo, PictureRules.MaxBytes + 1), $"To logo ma więcej niż {PictureRules.MaxKilobytes} KB.");
        await RefusedAsync(owner, [], "Najpierw wybierz plik z logo.");

        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var saved = await GetOkAsync(owner, LookPath);
        saved.ShouldContain("Logo zapisane.");
        RemoveAskPattern().Match(saved).Groups["summary"].Value.ShouldBe("Usuń logo");
        saved.ShouldContain("Usunąć logo? Na stronach zamiast niego pojawi się nazwa salonu.");

        using var visitor = factory.ClientFor(HostB);
        HeaderLink(await GetOkAsync(visitor, "/book")).ShouldNotBeNull().ShouldContain("alt=\"Salon PL\"");

        (await PostWithTokenAsync(owner, LogoPath + "/remove")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, LookPath)).ShouldContain("Logo usunięte.");
    }

    [Fact]
    public async Task The_database_itself_keeps_one_salons_logo_from_another()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, WideLogo)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        await AppRole.EnsureAsync();

        (await CountAsAppRoleAsync(_studio.Id)).ShouldBe(1);
        (await CountAsAppRoleAsync(_polish.Id)).ShouldBe(0);
        (await CountAsAppRoleAsync(null)).ShouldBe(0);

        await using var connection = new NpgsqlConnection(SalonWebApplicationFactory.TestConnectionString);
        await connection.OpenAsync();
        await using var applied = new NpgsqlCommand("SELECT count(*) FROM public.\"__EFMigrationsHistory\" WHERE migration_id LIKE '%\\_SalonLogos'", connection);
        ((long)(await applied.ExecuteScalarAsync())!).ShouldBe(1, "the SalonLogos migration is applied");
        await using var policy = new NpgsqlCommand(
            """
            SELECT c.relrowsecurity AND c.relforcerowsecurity, (SELECT string_agg(p.polname, ',') FROM pg_policy p WHERE p.polrelid = c.oid)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'salon' AND c.relname = 'salon_logos'
            """, connection);
        await using (var reader = await policy.ExecuteReaderAsync())
        {
            (await reader.ReadAsync()).ShouldBeTrue("table salon.salon_logos not found");
            reader.GetBoolean(0).ShouldBeTrue("row level security is enabled and forced");
            reader.GetString(1).ShouldBe("tenant_isolation");
        }

        await using var unique = new NpgsqlCommand("SELECT indexdef FROM pg_indexes WHERE schemaname = 'salon' AND tablename = 'salon_logos' AND indexdef LIKE '%UNIQUE%(tenant_id)%'", connection);
        (await unique.ExecuteScalarAsync()).ShouldNotBeNull("one logo per salon, held by the database too");
    }

    private static string Address(SalonLogo logo) => $"/salon-logo/{logo.Id}?v={PictureRules.VersionOf(logo.UpdatedAt)}";

    private static async Task RefusedAsync(HttpClient owner, byte[] content, string reason, string fileName = "logo.png", string contentType = "image/png")
    {
        var response = await UploadAsync(owner, content, fileName, contentType);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, reason);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToLogo);
        var html = await GetOkAsync(owner, LookPath);
        Problem(html).ShouldNotBeNull(reason).ShouldContain(reason);
        html.ShouldNotContain("Logo saved.");
        html.ShouldNotContain("Logo zapisane.");
    }

    /// <summary>The refusal beside the logo form, decoded; null when there is none.</summary>
    private static string? Problem(string html)
    {
        var match = ProblemPattern().Match(html);
        return match.Success ? WebUtility.HtmlDecode(match.Groups["text"].Value) : null;
    }

    /// <summary>The link at the start of the public header, whole; null when the page has none.</summary>
    private static string? HeaderLink(string html)
    {
        var match = HeaderLinkPattern().Match(html);
        return match.Success ? match.Value : null;
    }

    /// <summary>The inner text of the element with this id.</summary>
    private static string Element(string html, string id)
    {
        var match = Regex.Match(html, $"id=\"{id}\"[^>]*>(?<text>[^<]*)<");
        match.Success.ShouldBeTrue($"no element with id {id}");
        return match.Groups["text"].Value;
    }

    /// <summary>The whole start tag of the input with this id, its attribute values decoded.</summary>
    private static string InputTag(string html, string id)
    {
        var at = html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
        at.ShouldBeGreaterThan(0, $"no element with id {id}");
        var start = html.LastIndexOf("<input", at, StringComparison.Ordinal);
        return WebUtility.HtmlDecode(html[start..(html.IndexOf('>', at) + 1)]);
    }

    private static byte[] Padded(byte[] start, int length)
    {
        var bytes = new byte[length];
        start.CopyTo(bytes, 0);
        return bytes;
    }

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>A public page, following the redirects a visitor would (My bookings sends a stranger to its sign-in).</summary>
    private static async Task<string> GetPublicAsync(HttpClient client, string path)
    {
        for (var hop = 0; hop < 3; hop++)
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative));
            if (response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.SeeOther)
            {
                path = response.Headers.Location.ShouldNotBeNull().OriginalString;
                continue;
            }

            response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
            return await response.Content.ReadAsStringAsync();
        }

        throw new ShouldAssertException($"{path} kept redirecting");
    }

    private static async Task<string> TokenAsync(HttpClient client)
        => IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, LookPath));

    private static MultipartFormDataContent FileForm(byte[] content, string fileName, string contentType)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "logo", fileName } };
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] content, string fileName = "logo.png", string contentType = "image/png")
    {
        using var form = FileForm(content, fileName, contentType);
        form.Add(new StringContent(await TokenAsync(client)), "__RequestVerificationToken");
        return await client.PostAsync(new Uri(LogoPath, UriKind.Relative), form);
    }

    private static async Task<HttpResponseMessage> PostWithTokenAsync(HttpClient client, string path)
        => await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent([new("__RequestVerificationToken", await TokenAsync(client))]));

    private async Task<SalonLogo?> LogoAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().SalonLogos.AsNoTracking().SingleOrDefaultAsync();
    }

    private async Task<int> LogoCountAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().SalonLogos.CountAsync();
    }

    private static async Task<long> CountAsAppRoleAsync(Guid? tenantId)
    {
        await using var connection = new NpgsqlConnection(AppRole.ConnectionString);
        await connection.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, false)", connection);
        set.Parameters.AddWithValue("tenant", tenantId?.ToString() ?? string.Empty);
        await set.ExecuteNonQueryAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM salon.salon_logos", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>A real PNG of 8-bit RGBA pixels, made here so the test needs no file and no image package.</summary>
    private static byte[] RgbaPng(int width, int height, Func<int, int, (int R, int G, int B, int A)> pixel)
    {
        var raw = new byte[height * (1 + (width * 4))];
        for (var y = 0; y < height; y++)
        {
            var row = y * (1 + (width * 4));
            for (var x = 0; x < width; x++)
            {
                var (r, g, b, a) = pixel(x, y);
                var at = row + 1 + (x * 4);
                raw[at] = (byte)r;
                raw[at + 1] = (byte)g;
                raw[at + 2] = (byte)b;
                raw[at + 3] = (byte)a;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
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
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        png.Write(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>Reads back a PNG this class made (one IDAT, no row filters): its colour type and the alpha of a pixel.</summary>
    private static (byte ColourType, Func<int, int, byte> Alpha) DecodeRgba(byte[] png)
    {
        var width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        var colourType = png[25];
        var at = 33;
        var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
        Encoding.ASCII.GetString(png, at + 4, 4).ShouldBe("IDAT");
        using var zlib = new ZLibStream(new MemoryStream(png, at + 8, length), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        var pixels = raw.ToArray();
        return (colourType, (x, y) => pixels[(y * (1 + (width * 4))) + 1 + (x * 4) + 3]);
    }

    [GeneratedRegex("<p role=\"alert\" data-testid=\"salon-logo-problem\"[^>]*>(?<text>[^<]*)</p>")]
    private static partial Regex ProblemPattern();

    [GeneratedRegex("<a href=\"/\" data-testid=\"header-salon-name\".*?</a>", RegexOptions.Singleline)]
    private static partial Regex HeaderLinkPattern();

    [GeneratedRegex("<details class=\"confirm\" data-testid=\"confirm-salon-logo-remove\">\\s*<summary[^>]*>(?<summary>.*?)</summary>(?<panel>.*?)</details>", RegexOptions.Singleline)]
    private static partial Regex RemoveAskPattern();
}