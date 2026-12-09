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
/// Photos of the salon on its "About us" page (ADR 0117), kept and served the way staff and service pictures are
/// (ADR 0088, ADR 0100): the owner adds them one at a time on <c>admin/settings/about-us</c>, each with a description
/// that becomes its alt text, moves them up and down and removes them, at most eight; a file is judged by its bytes and
/// its size; <c>/about</c> shows them in order, and nothing at all when there are none; the gates (owner only, sign-in,
/// anti-forgery, tenant) and row-level security like every tenant table.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class SalonPhotoTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string SettingsPath = "/admin/settings/about-us";
    private const string PhotosPath = SettingsPath + "/photos";
    private const string BackToGallery = SettingsPath + "#salon-photos";

    /// <summary>A real one-pixel PNG.</summary>
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    /// <summary>The start of a JPEG; enough for the rule, which reads the signature only.</summary>
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01];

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
    public async Task The_about_us_tab_carries_the_photo_form_and_no_list_while_there_are_none()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var html = await GetOkAsync(owner, SettingsPath);

        html.ShouldContain("data-testid=\"about-us-form\"", customMessage: "the words form is still there");
        html.ShouldContain("id=\"salon-photos\"");
        html.ShouldContain($"action=\"{PhotosPath}\"");
        html.ShouldContain("enctype=\"multipart/form-data\"");
        html.ShouldContain("accept=\"image/jpeg,image/png,image/webp\"");
        html.ShouldContain("at most 512 KB");
        html.ShouldContain("maxlength=\"150\"");
        html.ShouldContain("No photos yet.");
        html.ShouldNotContain("data-testid=\"salon-photo-item\"");
        html.IndexOf("data-testid=\"about-us-form\"", StringComparison.Ordinal).ShouldBeLessThan(html.IndexOf("id=\"salon-photos\"", StringComparison.Ordinal), "the photos come after the words");
    }

    [Fact]
    public async Task The_file_input_asks_the_browser_to_make_a_large_photo_smaller_in_the_salons_language()
    {
        // ADR 0121: the cap and the longest side come from PictureRules, the words from the resource files.
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var html = await GetOkAsync(owner, SettingsPath);
        var input = InputTag(html, "salon-photo-file");

        PictureRules.LongestSide(PictureUse.Gallery).ShouldBe(1600);
        input.ShouldContain("data-shrink-picture=\"gallery\"");
        input.ShouldContain($"data-shrink-max-bytes=\"{PictureRules.MaxBytes}\"");
        input.ShouldContain($"data-shrink-side=\"{PictureRules.LongestSide(PictureUse.Gallery)}\"");
        input.ShouldContain("data-shrink-status=\"salon-photo-shrunk\"");
        input.ShouldContain("aria-describedby=\"salon-photo-file-hint salon-photo-shrunk\"");
        input.ShouldContain("data-shrink-working=\"Making the photo smaller…\"");
        input.ShouldContain("data-shrink-said=\"Photo made smaller: {0} → {1}.\"");
        input.ShouldContain("data-shrink-kb=\"{0} KB\"");
        input.ShouldContain("data-shrink-mb=\"{0} MB\"");
        html.ShouldContain("<p id=\"salon-photo-shrunk\" role=\"status\"");
        html.ShouldContain("<script type=\"module\" src=\"/js/shrink-picture.js");
        html.ShouldContain("A JPEG, PNG or WebP picture. A photo straight from your phone is fine: it is made smaller to at most 512 KB as it is sent.");

        using var polish = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        var form = await GetOkAsync(polish, SettingsPath);
        var polishInput = InputTag(form, "salon-photo-file");
        polishInput.ShouldContain("data-shrink-working=\"Zmniejszanie zdjęcia…\"");
        polishInput.ShouldContain("data-shrink-said=\"Zdjęcie zmniejszone: {0} → {1}.\"");
        form.ShouldContain("Zdjęcie JPEG, PNG lub WebP. Może być prosto z telefonu: przy wysyłaniu zostanie zmniejszone do najwyżej 512 KB.");
    }

    [Fact]
    public async Task Without_photos_the_public_page_has_no_gallery_at_all()
    {
        using var visitor = factory.ClientFor(HostA);

        var html = await GetOkAsync(visitor, "/about");

        html.ShouldNotContain("about-photos");
        html.ShouldNotContain("/salon-photo/");
        html.ShouldNotContain(">Photos<", customMessage: "no heading over nothing");
    }

    [Fact]
    public async Task The_owner_adds_two_photos_and_the_public_page_shows_them_in_order_with_their_descriptions()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var first = await UploadAsync(owner, Png, "  The reception desk  ", "IMG_0001.png", "image/png");
        var second = await UploadAsync(owner, Jpeg, "Two chairs\r\nby the window", "IMG_0002.jpg", "image/jpeg");

        first.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        first.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToGallery);
        second.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var stored = await PhotosAsync(_studio.Id);
        stored.Select(p => (p.Description, p.SortOrder, p.ContentType)).ShouldBe([("The reception desk", 1, "image/png"), ("Two chairs by the window", 2, "image/jpeg")]);
        stored[0].Bytes.ShouldBe(Png);
        var addresses = stored.Select(Address).ToList();

        var settings = await GetOkAsync(owner, SettingsPath);
        settings.ShouldContain("Photo added.");
        Items(settings).ShouldBe(["The reception desk", "Two chairs by the window"]);

        using var visitor = factory.ClientFor(HostA);
        var about = await GetOkAsync(visitor, "/about");
        about.ShouldContain("data-testid=\"about-photos\"");
        about.ShouldContain(">Photos<");
        Gallery(about).ShouldBe([(addresses[0], "The reception desk"), (addresses[1], "Two chairs by the window")]);
        about.ShouldContain($"<img src=\"{WebUtility.HtmlEncode(addresses[0])}\" alt=\"The reception desk\" width=\"400\" height=\"300\" loading=\"lazy\"", customMessage: "the size in the markup, so nothing jumps");
        about.ShouldContain($"<a href=\"{WebUtility.HtmlEncode(addresses[0])}\"", customMessage: "a tap opens the whole photo");
        about.IndexOf("data-testid=\"about-book\"", StringComparison.Ordinal).ShouldBeLessThan(about.IndexOf("data-testid=\"about-photos\"", StringComparison.Ordinal), "under the introduction and the way to book");
    }

    [Fact]
    public async Task The_photo_is_served_to_a_visitor_as_what_its_bytes_are_and_may_be_kept_for_good()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        // The browser's word and the file name both say JPEG; the bytes say PNG.
        (await UploadAsync(owner, Png, "The front door", "door by Jo.jpg", "image/jpeg")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var photo = (await PhotosAsync(_studio.Id)).Single();
        var version = PictureRules.VersionOf(photo.UpdatedAt);
        using var visitor = factory.ClientFor(HostA);

        var response = await visitor.GetAsync(new Uri(Address(photo), UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().ToString().ShouldBe("image/png");
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(Png);
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("public, max-age=31536000, immutable");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse("a photo anybody may cache sets no cookie");
        response.Headers.GetValues("Content-Security-Policy").ShouldBe(["default-src 'none'; style-src 'unsafe-inline'; sandbox"]);
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{version}\"");

        var stale = await visitor.GetAsync(new Uri($"/salon-photo/{photo.Id}?v=nonsense", UriKind.Relative));
        stale.StatusCode.ShouldBe(HttpStatusCode.OK);
        stale.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-cache");

        using var again = new HttpRequestMessage(HttpMethod.Get, new Uri($"/salon-photo/{photo.Id}", UriKind.Relative));
        again.Headers.IfNoneMatch.ParseAdd($"\"{version}\"");
        (await visitor.SendAsync(again)).StatusCode.ShouldBe(HttpStatusCode.NotModified);

        var forOwner = await owner.GetAsync(new Uri(Address(photo), UriKind.Relative));
        forOwner.StatusCode.ShouldBe(HttpStatusCode.OK);
        forOwner.Headers.CacheControl.ShouldNotBeNull().Public.ShouldBeFalse();
    }

    [Fact]
    public async Task Moving_a_photo_swaps_it_with_its_neighbour_and_the_ends_stay_put()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        foreach (var description in new[] { "Reception", "Chairs", "Basins" })
        {
            (await UploadAsync(owner, Png, description)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        var ids = (await PhotosAsync(_studio.Id)).Select(p => p.Id).ToList();

        var up = await MoveAsync(owner, ids[2], "Up");

        up.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        up.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToGallery);
        (await OrderAsync(_studio.Id)).ShouldBe(["Reception", "Basins", "Chairs"]);
        (await MoveAsync(owner, ids[0], "Down")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await OrderAsync(_studio.Id)).ShouldBe(["Basins", "Reception", "Chairs"]);
        (await MoveAsync(owner, ids[2], "Up")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await MoveAsync(owner, ids[1], "Down")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await OrderAsync(_studio.Id)).ShouldBe(["Basins", "Reception", "Chairs"], "the first moved up and the last moved down stay where they are");
        (await PhotosAsync(_studio.Id)).Select(p => p.SortOrder).ShouldBe([1, 2, 3]);

        var settings = await GetOkAsync(owner, SettingsPath);
        Items(settings).ShouldBe(["Basins", "Reception", "Chairs"]);
        settings.ShouldContain("Move up<span class=\"sr-only\">– Reception</span>", customMessage: "each button says which photo it moves");
        using var visitor = factory.ClientFor(HostA);
        Gallery(await GetOkAsync(visitor, "/about")).Select(p => p.Alt).ShouldBe(["Basins", "Reception", "Chairs"]);
    }

    [Fact]
    public async Task Removing_a_photo_deletes_it_closes_the_gap_and_stops_its_address()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        foreach (var description in new[] { "Reception", "Chairs", "Basins" })
        {
            (await UploadAsync(owner, Png, description)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        var chairs = (await PhotosAsync(_studio.Id))[1];

        var response = await PostWithTokenAsync(owner, $"{PhotosPath}/{chairs.Id}/remove", []);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToGallery);
        var left = await PhotosAsync(_studio.Id);
        left.Select(p => (p.Description, p.SortOrder)).ShouldBe([("Reception", 1), ("Basins", 2)], "removed means deleted, and the numbers close up");
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("Photo removed.");
        using var visitor = factory.ClientFor(HostA);
        (await visitor.GetAsync(new Uri(Address(chairs), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        Gallery(await GetOkAsync(visitor, "/about")).Select(p => p.Alt).ShouldBe(["Reception", "Basins"]);

        foreach (var photo in left)
        {
            (await PostWithTokenAsync(owner, $"{PhotosPath}/{photo.Id}/remove", [])).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);
        (await GetOkAsync(visitor, "/about")).ShouldNotContain("about-photos", customMessage: "the last one gone, the gallery goes too");
    }

    [Fact]
    public async Task A_text_file_renamed_to_jpg_an_svg_and_a_gif_are_refused_with_a_sentence()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await UploadAsync(owner, Encoding.UTF8.GetBytes("name,price\nCut,20\n"), "Price list", "salon.jpg", "image/jpeg");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToGallery);
        var settings = await GetOkAsync(owner, SettingsPath);
        settings.ShouldContain("data-testid=\"salon-photo-problem\"");
        settings.ShouldContain("That file is not a JPEG, PNG or WebP picture.");
        settings.ShouldNotContain("Photo added.");

        await UploadAsync(owner, Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"), "Logo", "logo.svg", "image/svg+xml");
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("That file is not a JPEG, PNG or WebP picture.");
        await UploadAsync(owner, Encoding.ASCII.GetBytes("GIF89a\u0001\u0000\u0001\u0000\u0000\u0000\u0000"), "Sign", "sign.gif", "image/gif");
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("That file is not a JPEG, PNG or WebP picture.");

        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task A_photo_over_512_KB_is_refused_one_of_exactly_512_KB_is_taken_and_a_camera_sized_one_gets_the_sentence()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        (await UploadAsync(owner, Padded(Png, PictureRules.MaxBytes + 1), "Too big")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var settings = await GetOkAsync(owner, SettingsPath);
        settings.ShouldContain("data-testid=\"salon-photo-problem\"");
        settings.ShouldContain("That photo is larger than 512 KB.");
        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);

        (await UploadAsync(owner, Padded(Jpeg, 6 * 1024 * 1024), "Straight from the camera", "IMG_0042.jpg", "image/jpeg")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("That photo is larger than 512 KB.");
        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);

        (await UploadAsync(owner, Padded(Png, PictureRules.MaxBytes), "Just right")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PhotosAsync(_studio.Id)).Single().Bytes.Length.ShouldBe(PictureRules.MaxBytes);
    }

    [Fact]
    public async Task A_photo_needs_a_file_and_a_description_of_at_most_150_characters()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        using (var noFile = new MultipartFormDataContent { { new StringContent(await TokenAsync(owner)), "__RequestVerificationToken" }, { new StringContent("Reception"), "description" } })
        {
            (await owner.PostAsync(new Uri(PhotosPath, UriKind.Relative), noFile)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        (await GetOkAsync(owner, SettingsPath)).ShouldContain("Choose a photo first.");

        (await UploadAsync(owner, Png, "   ")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("Say in a few words what the photo shows");

        (await UploadAsync(owner, Png, new string('a', 151))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("Use at most 150 characters to describe the photo.");

        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task Eight_photos_is_the_most_and_the_form_then_says_so()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        for (var i = 1; i <= SalonPhotoRules.MaxPhotos; i++)
        {
            (await UploadAsync(owner, Png, $"Photo {i}")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        var settings = await GetOkAsync(owner, SettingsPath);
        settings.ShouldContain("You have 8 photos, the most the page shows. Remove one to add another.");
        settings.ShouldNotContain($"action=\"{PhotosPath}\"", customMessage: "no form to add a ninth");

        // A form left open in another tab still posts: refused, and the gallery stays at eight.
        using var form = FileForm(Png, "photo.png", "image/png");
        form.Add(new StringContent("Photo 9"), "description");
        form.Add(new StringContent(IdentityTestClient.AntiForgeryToken(settings)), "__RequestVerificationToken");
        (await owner.PostAsync(new Uri(PhotosPath, UriKind.Relative), form)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("The page already has 8 photos. Remove one to add another.");
        (await PhotoCountAsync(_studio.Id)).ShouldBe(SalonPhotoRules.MaxPhotos);
    }

    [Fact]
    public async Task Uploads_sent_at_the_same_moment_never_pass_the_limit_or_share_a_place()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        for (var i = 1; i <= SalonPhotoRules.MaxPhotos - 2; i++)
        {
            (await UploadAsync(owner, Png, $"Photo {i}")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        // Six adds in six transactions, as six requests would run them (the pipeline wraps a command in one, ADR 0003),
        // all let go at once so each counts the gallery while the others are counting too.
        using var start = new ManualResetEventSlim();
        var adds = Enumerable.Range(1, 6).Select(i => Task.Run(async () =>
        {
            await using var scope = factory.CreateTenantScope(_studio.Id);
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var photos = scope.ServiceProvider.GetRequiredService<ISalonPhotoService>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            start.Wait();
            var outcome = await photos.AddAsync(Png, $"At once {i}");
            await transaction.CommitAsync();
            return outcome;
        })).ToList();
        start.Set();

        (await Task.WhenAll(adds)).Order().ShouldBe([SalonPhotoOutcome.Saved, SalonPhotoOutcome.Saved, SalonPhotoOutcome.Full, SalonPhotoOutcome.Full, SalonPhotoOutcome.Full, SalonPhotoOutcome.Full]);
        var photos = await PhotosAsync(_studio.Id);
        photos.Count.ShouldBe(SalonPhotoRules.MaxPhotos);
        photos.Select(p => p.SortOrder).ShouldBe(Enumerable.Range(1, SalonPhotoRules.MaxPhotos));
    }

    [Fact]
    public async Task A_manager_a_receptionist_and_a_staff_login_cannot_add_move_or_remove()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var photo = (await PhotosAsync(_studio.Id)).Single();

        foreach (var role in new[] { Role.Manager, Role.Receptionist, Role.Staff })
        {
            using var other = await factory.SignedInClientAsync(HostA, _studio.Id, role);
            // Their own password page: every sign-in may open it, and its form carries their token.
            var token = IdentityTestClient.AntiForgeryToken(await GetOkAsync(other, "/account/password"));

            using var form = FileForm(Png, "photo.png", "image/png");
            form.Add(new StringContent("Not theirs"), "description");
            form.Add(new StringContent(token), "__RequestVerificationToken");
            var upload = await other.PostAsync(new Uri(PhotosPath, UriKind.Relative), form);
            var move = await other.PostAsync(new Uri($"{PhotosPath}/{photo.Id}/move", UriKind.Relative), Fields(token, ("direction", "Down")));
            var remove = await other.PostAsync(new Uri($"{PhotosPath}/{photo.Id}/remove", UriKind.Relative), Fields(token));

            foreach (var response in new[] { upload, move, remove })
            {
                response.StatusCode.ShouldBe(HttpStatusCode.Redirect, role.ToString());
                response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied", role.ToString());
            }
        }

        (await PhotosAsync(_studio.Id)).Select(p => p.Description).ShouldBe(["Reception"]);
    }

    [Fact]
    public async Task Without_a_sign_in_or_the_anti_forgery_token_nothing_changes()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var photo = (await PhotosAsync(_studio.Id)).Single();
        using var anonymous = factory.ClientFor(HostA);

        using var unsigned = FileForm(Png, "photo.png", "image/png");
        unsigned.Add(new StringContent("Chairs"), "description");
        (await owner.PostAsync(new Uri(PhotosPath, UriKind.Relative), unsigned)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await owner.PostAsync(new Uri($"{PhotosPath}/{photo.Id}/remove", UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await owner.PostAsync(new Uri($"{PhotosPath}/{photo.Id}/move", UriKind.Relative), new FormUrlEncodedContent([new("direction", "Up")]))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var again = FileForm(Png, "photo.png", "image/png");
        again.Add(new StringContent("Chairs"), "description");
        var noSignIn = await anonymous.PostAsync(new Uri(PhotosPath, UriKind.Relative), again);
        noSignIn.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        noSignIn.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");

        (await PhotosAsync(_studio.Id)).Select(p => p.Description).ShouldBe(["Reception"]);
    }

    [Fact]
    public async Task Another_salon_never_sees_serves_moves_or_removes_a_photo_by_its_id()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var photo = (await PhotosAsync(_studio.Id)).Single();
        using var polishVisitor = factory.ClientFor(HostB);
        using var polishOwner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        using var platform = factory.ClientFor("localhost");

        (await polishVisitor.GetAsync(new Uri(Address(photo), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await polishOwner.GetAsync(new Uri(Address(photo), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await platform.GetAsync(new Uri(Address(photo), UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var polishAbout = await GetOkAsync(polishVisitor, "/about");
        polishAbout.ShouldNotContain("about-photos");
        polishAbout.ShouldNotContain(photo.Id.ToString());

        // The Polish owner's own page gives a valid token; the photo is still not theirs to touch.
        var token = await TokenAsync(polishOwner);
        (await polishOwner.PostAsync(new Uri($"{PhotosPath}/{photo.Id}/move", UriKind.Relative), Fields(token, ("direction", "Down")))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await polishOwner.PostAsync(new Uri($"{PhotosPath}/{photo.Id}/remove", UriKind.Relative), Fields(token))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PhotosAsync(_studio.Id)).Single().Bytes.ShouldBe(Png);
        (await PhotoCountAsync(_polish.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task A_photo_the_salon_does_not_have_is_not_found()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var nothing = Guid.NewGuid();
        var token = await TokenAsync(owner);

        (await owner.PostAsync(new Uri($"{PhotosPath}/{nothing}/move", UriKind.Relative), Fields(token, ("direction", "Up")))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await owner.PostAsync(new Uri($"{PhotosPath}/{nothing}/remove", UriKind.Relative), Fields(token))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var visitor = factory.ClientFor(HostA);
        (await visitor.GetAsync(new Uri($"/salon-photo/{nothing}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await visitor.GetAsync(new Uri("/salon-photo/not-an-id", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_form_the_sentences_and_the_gallery_are_in_the_salons_language()
    {
        using var owner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var form = await GetOkAsync(owner, SettingsPath);
        form.ShouldContain("Zdjęcia salonu");
        form.ShouldContain("najwyżej 512 KB");

        await UploadAsync(owner, Encoding.UTF8.GetBytes("to nie jest zdjęcie"), "Recepcja", "zdjecie.png", "image/png");
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("Ten plik nie jest zdjęciem JPEG, PNG ani WebP.");

        await UploadAsync(owner, Padded(Png, PictureRules.MaxBytes + 1), "Recepcja");
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("To zdjęcie ma więcej niż 512 KB.");

        await UploadAsync(owner, Png, "Recepcja");
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("Zdjęcie dodane.");

        using var visitor = factory.ClientFor(HostB);
        var about = await GetOkAsync(visitor, "/about");
        about.ShouldContain(">Zdjęcia<");
        Gallery(about).Select(p => p.Alt).ShouldBe(["Recepcja"]);
    }

    [Fact]
    public async Task The_database_itself_keeps_one_salons_photos_from_another()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        await AppRole.EnsureAsync();

        (await CountAsAppRoleAsync(_studio.Id)).ShouldBe(1);
        (await CountAsAppRoleAsync(_polish.Id)).ShouldBe(0);
        (await CountAsAppRoleAsync(null)).ShouldBe(0);

        await using var connection = new NpgsqlConnection(SalonWebApplicationFactory.TestConnectionString);
        await connection.OpenAsync();
        await using var applied = new NpgsqlCommand("SELECT count(*) FROM public.\"__EFMigrationsHistory\" WHERE migration_id LIKE '%\\_SalonPhotos'", connection);
        ((long)(await applied.ExecuteScalarAsync())!).ShouldBe(1, "the SalonPhotos migration is applied");
        await using var policy = new NpgsqlCommand(
            """
            SELECT c.relrowsecurity AND c.relforcerowsecurity, (SELECT string_agg(p.polname, ',') FROM pg_policy p WHERE p.polrelid = c.oid)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'salon' AND c.relname = 'salon_photos'
            """, connection);
        await using var reader = await policy.ExecuteReaderAsync();
        (await reader.ReadAsync()).ShouldBeTrue("table salon.salon_photos not found");
        reader.GetBoolean(0).ShouldBeTrue("row level security is enabled and forced");
        reader.GetString(1).ShouldBe("tenant_isolation");
    }

    [Fact]
    public async Task The_owner_corrects_a_description_in_place_and_the_public_page_reads_it_under_the_same_address()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await UploadAsync(owner, Jpeg, "Two chairs by the windwo")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var before = await PhotosAsync(_studio.Id);
        var chairs = before[1];
        var tab = await GetOkAsync(owner, SettingsPath);
        var item = ItemHtml(tab, 1);
        item.ShouldContain($"action=\"{PhotosPath}/{chairs.Id}/description\"", customMessage: "each photo has a form of its own");
        item.ShouldContain("Description of photo 2</label>", customMessage: "the label names the photo's place");
        item.ShouldContain("maxlength=\"150\"");
        item.ShouldContain("Save<span class=\"sr-only\">– Description of photo 2</span></button>");
        item.ShouldContain(">Two chairs by the windwo</textarea>");

        var response = await DescribeAsync(owner, chairs.Id, "  Two styling chairs\r\n  by the window  ");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToGallery);
        var after = await PhotosAsync(_studio.Id);
        after.Select(p => (p.Description, p.SortOrder)).ShouldBe([("Reception", 1), ("Two styling chairs by the window", 2)], "trimmed and kept on one line, as on adding");
        after[1].UpdatedAt.ShouldBe(chairs.UpdatedAt, "only the words changed, so the picture's version does not");
        after[1].Bytes.ShouldBe(Jpeg);
        Address(after[1]).ShouldBe(Address(chairs));

        var settings = await GetOkAsync(owner, SettingsPath);
        settings.ShouldContain("<p role=\"status\" data-testid=\"salon-photo-flash\" class=\"notice notice-ok\">Description saved.</p>", customMessage: "announced as the tab's other saves are");
        Items(settings).ShouldBe(["Reception", "Two styling chairs by the window"]);
        using var visitor = factory.ClientFor(HostA);
        Gallery(await GetOkAsync(visitor, "/about")).ShouldBe([(Address(before[0]), "Reception"), (Address(chairs), "Two styling chairs by the window")], "a new alt text under the address a browser already keeps");
    }

    [Fact]
    public async Task A_description_too_long_or_blank_is_refused_beside_its_photo_with_the_typed_text_kept()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await UploadAsync(owner, Png, "Chairs")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var chairs = (await PhotosAsync(_studio.Id))[1];
        var tooLong = "Two chairs " + new string('a', 141);

        var response = await DescribeAsync(owner, chairs.Id, tooLong);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(BackToGallery);
        (await OrderAsync(_studio.Id)).ShouldBe(["Reception", "Chairs"], "nothing is stored");
        var settings = await GetOkAsync(owner, SettingsPath);
        var refused = ItemHtml(settings, 1);
        refused.ShouldContain($">{tooLong}</textarea>", customMessage: "the typed text is kept");
        refused.ShouldContain("aria-invalid=\"true\"");
        refused.ShouldContain("Use at most 150 characters to describe the photo.", customMessage: "the reason is beside that photo");
        refused.ShouldContain("autofocus", customMessage: "the field to correct takes the focus when the page comes back");
        var other = ItemHtml(settings, 0);
        other.ShouldContain(">Reception</textarea>");
        other.ShouldContain("aria-invalid=\"false\"");
        other.ShouldNotContain("Use at most 150 characters");
        settings.ShouldNotContain("Description saved.");
        settings.ShouldNotContain("data-testid=\"salon-photo-problem\"", customMessage: "not at the top of the photos as well");

        // The next visit shows what is stored again.
        ItemHtml(await GetOkAsync(owner, SettingsPath), 1).ShouldContain(">Chairs</textarea>");

        (await DescribeAsync(owner, chairs.Id, "  \r\n ")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var blank = ItemHtml(await GetOkAsync(owner, SettingsPath), 1);
        blank.ShouldContain("Say in a few words what the photo shows", customMessage: "a description is required, as on adding");
        blank.ShouldContain("aria-invalid=\"true\"");
        (await OrderAsync(_studio.Id)).ShouldBe(["Reception", "Chairs"]);

        (await DescribeAsync(owner, chairs.Id, new string('b', 150))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await OrderAsync(_studio.Id)).ShouldBe(["Reception", new string('b', 150)], "exactly 150 is allowed");
    }

    [Fact]
    public async Task Another_salons_photo_cannot_be_described_and_a_photo_the_salon_does_not_have_is_not_found()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var photo = (await PhotosAsync(_studio.Id)).Single();
        using var polishOwner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var token = await TokenAsync(polishOwner);
        var response = await polishOwner.PostAsync(new Uri($"{PhotosPath}/{photo.Id}/description", UriKind.Relative), Fields(token, ("description", "Nie wasze")));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var stored = (await PhotosAsync(_studio.Id)).Single();
        stored.Description.ShouldBe("Reception");
        stored.UpdatedAt.ShouldBe(photo.UpdatedAt);
        (await DescribeAsync(owner, Guid.NewGuid(), "Nothing")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Describing_needs_settings_manage_a_sign_in_and_the_anti_forgery_token()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var photo = (await PhotosAsync(_studio.Id)).Single();
        var path = new Uri($"{PhotosPath}/{photo.Id}/description", UriKind.Relative);

        foreach (var role in new[] { Role.Manager, Role.Receptionist, Role.Staff })
        {
            using var other = await factory.SignedInClientAsync(HostA, _studio.Id, role);
            var token = IdentityTestClient.AntiForgeryToken(await GetOkAsync(other, "/account/password"));

            var response = await other.PostAsync(path, Fields(token, ("description", "Not theirs")));

            response.StatusCode.ShouldBe(HttpStatusCode.Redirect, role.ToString());
            response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied", role.ToString());
        }

        (await owner.PostAsync(path, new FormUrlEncodedContent([new("description", "No token")]))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var anonymous = factory.ClientFor(HostA);
        var noSignIn = await anonymous.PostAsync(path, new FormUrlEncodedContent([new("description", "No sign-in")]));
        noSignIn.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        noSignIn.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");

        (await PhotosAsync(_studio.Id)).Single().Description.ShouldBe("Reception");
    }

    [Fact]
    public async Task Removing_asks_first_on_the_tab_and_a_plain_visit_to_an_address_never_changes_a_photo()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Reception")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var photo = (await PhotosAsync(_studio.Id)).Single();

        var item = ItemHtml(await GetOkAsync(owner, SettingsPath), 0);

        // The no-script confirm of ADR 0092: "Remove" only opens the question; the post is the answer inside it.
        var ask = RemoveAskPattern().Match(item);
        ask.Success.ShouldBeTrue("the remove form sits inside a confirm disclosure");
        ask.Groups["summary"].Value.ShouldBe("Remove<span class=\"sr-only\">– Reception</span>");
        ask.Groups["panel"].Value.ShouldContain($"<form method=\"post\" action=\"{PhotosPath}/{photo.Id}/remove\"");
        ask.Groups["panel"].Value.ShouldContain("Remove this photo?");
        ask.Groups["panel"].Value.ShouldContain("Yes, remove the photo<span class=\"sr-only\">– Reception</span></button>");
        item.Replace(ask.Value, string.Empty, StringComparison.Ordinal).ShouldNotContain("/remove\"", customMessage: "no remove form outside the question");

        foreach (var segment in new[] { "remove", "description", "move" })
        {
            var visit = await owner.GetAsync(new Uri($"{PhotosPath}/{photo.Id}/{segment}", UriKind.Relative));
            ((int)visit.StatusCode).ShouldBeGreaterThanOrEqualTo(400, $"GET …/{segment}");
        }

        var stored = (await PhotosAsync(_studio.Id)).Single();
        stored.Description.ShouldBe("Reception");
        stored.UpdatedAt.ShouldBe(photo.UpdatedAt);
    }

    [Fact]
    public async Task The_description_form_and_the_question_are_in_the_salons_language()
    {
        using var owner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        (await UploadAsync(owner, Png, "Recepcja")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var photo = (await PhotosAsync(_polish.Id)).Single();

        var item = ItemHtml(await GetOkAsync(owner, SettingsPath), 0);
        item.ShouldContain("Opis zdjęcia 1</label>");
        item.ShouldContain("Zapisz<span class=\"sr-only\">– Opis zdjęcia 1</span></button>");
        item.ShouldContain("Usunąć to zdjęcie?");
        item.ShouldContain("Tak, usuń zdjęcie<span class=\"sr-only\">– Recepcja</span></button>");

        (await DescribeAsync(owner, photo.Id, "Recepcja z kwiatami")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, SettingsPath)).ShouldContain("Opis zapisany.");
        (await DescribeAsync(owner, photo.Id, new string('a', 151))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        ItemHtml(await GetOkAsync(owner, SettingsPath), 0).ShouldContain("Opisz zdjęcie najwyżej 150 znakami.");
    }

    private static string Address(SalonPhoto photo) => $"/salon-photo/{photo.Id}?v={PictureRules.VersionOf(photo.UpdatedAt)}";

    /// <summary>The markup of the photo at <paramref name="index"/> in the owner's list.</summary>
    private static string ItemHtml(string html, int index)
    {
        var items = ItemBlockPattern().Matches(html);
        items.Count.ShouldBeGreaterThan(index, "not that many photos in the list");
        return items[index].Value;
    }

    private static async Task<HttpResponseMessage> DescribeAsync(HttpClient client, Guid photoId, string description)
        => await client.PostAsync(new Uri($"{PhotosPath}/{photoId}/description", UriKind.Relative), Fields(await TokenAsync(client), ("description", description)));

    /// <summary>The picture with zero bytes after it up to <paramref name="length"/>: still that kind of file by its first bytes.</summary>
    private static byte[] Padded(byte[] start, int length)
    {
        var bytes = new byte[length];
        start.CopyTo(bytes, 0);
        return bytes;
    }

    /// <summary>The photos of the public gallery, in order: the address each links to and shows, and its alt text.</summary>
    private static List<(string Src, string Alt)> Gallery(string html)
        => GalleryPattern().Matches(html)
            .Select(m =>
            {
                m.Groups["href"].Value.ShouldBe(m.Groups["src"].Value, "the link opens the photo it shows");
                return (WebUtility.HtmlDecode(m.Groups["src"].Value), WebUtility.HtmlDecode(m.Groups["alt"].Value));
            })
            .ToList();

    /// <summary>The descriptions in the owner's list, in order.</summary>
    private static List<string> Items(string html)
        => ItemPattern().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups["text"].Value)).ToList();

    /// <summary>The whole start tag of the input with this id, its attribute values decoded (the host writes an arrow as &amp;#x2192;).</summary>
    private static string InputTag(string html, string id)
    {
        var at = html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);
        at.ShouldBeGreaterThan(0, $"no element with id {id}");
        var start = html.LastIndexOf("<input", at, StringComparison.Ordinal);
        return WebUtility.HtmlDecode(html[start..(html.IndexOf('>', at) + 1)]);
    }

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<string> TokenAsync(HttpClient client)
        => IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, SettingsPath));

    private static FormUrlEncodedContent Fields(string token, params (string Name, string Value)[] fields)
        => new([new("__RequestVerificationToken", token), .. fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value))]);

    private static MultipartFormDataContent FileForm(byte[] content, string fileName, string contentType)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "photo", fileName } };
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] content, string description, string fileName = "photo.png", string contentType = "image/png")
    {
        using var form = FileForm(content, fileName, contentType);
        form.Add(new StringContent(description), "description");
        form.Add(new StringContent(await TokenAsync(client)), "__RequestVerificationToken");
        return await client.PostAsync(new Uri(PhotosPath, UriKind.Relative), form);
    }

    private static async Task<HttpResponseMessage> MoveAsync(HttpClient client, Guid photoId, string direction)
        => await client.PostAsync(new Uri($"{PhotosPath}/{photoId}/move", UriKind.Relative), Fields(await TokenAsync(client), ("direction", direction)));

    private static async Task<HttpResponseMessage> PostWithTokenAsync(HttpClient client, string path, (string Name, string Value)[] fields)
        => await client.PostAsync(new Uri(path, UriKind.Relative), Fields(await TokenAsync(client), fields));

    private async Task<List<SalonPhoto>> PhotosAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().SalonPhotos.AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync();
    }

    private async Task<List<string>> OrderAsync(Guid tenantId) => [.. (await PhotosAsync(tenantId)).Select(p => p.Description)];

    private async Task<int> PhotoCountAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().SalonPhotos.CountAsync();
    }

    private static async Task<long> CountAsAppRoleAsync(Guid? tenantId)
    {
        await using var connection = new NpgsqlConnection(AppRole.ConnectionString);
        await connection.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, false)", connection);
        set.Parameters.AddWithValue("tenant", tenantId?.ToString() ?? string.Empty);
        await set.ExecuteNonQueryAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM salon.salon_photos", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [GeneratedRegex("<a href=\"(?<href>[^\"]+)\"[^>]*data-testid=\"about-photo-link\"[^>]*>\\s*<img src=\"(?<src>[^\"]+)\" alt=\"(?<alt>[^\"]*)\"")]
    private static partial Regex GalleryPattern();

    [GeneratedRegex("data-testid=\"salon-photo-description\">(?<text>[^<]*)<")]
    private static partial Regex ItemPattern();

    [GeneratedRegex("<li class=\"salon-photo-item\".*?</li>", RegexOptions.Singleline)]
    private static partial Regex ItemBlockPattern();

    [GeneratedRegex("<details class=\"confirm\" data-testid=\"confirm-remove\">\\s*<summary[^>]*>(?<summary>.*?)</summary>(?<panel>.*?)</details>", RegexOptions.Singleline)]
    private static partial Regex RemoveAskPattern();
}