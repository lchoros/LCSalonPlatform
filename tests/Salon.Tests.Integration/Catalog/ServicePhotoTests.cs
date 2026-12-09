using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Npgsql;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Pictures;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Catalog;

/// <summary>
/// The picture of a service over HTTP (ADR 0100), the way a staff photo works (ADR 0088): the owner uploads it on the
/// service edit page and it shows as the round thumbnail of the service's row on <c>/book</c>, larger in its "More"
/// sheet and small on the admin list; a file is judged by its bytes and its size; removing falls back to the letter;
/// visitors are given the picture of an active service of this salon only; the gates (Catalog.Manage, sign-in,
/// anti-forgery, tenant); and the table is guarded by row-level security like every tenant table.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class ServicePhotoTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    /// <summary>A real one-pixel PNG.</summary>
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    /// <summary>The start of a JPEG; enough for the rule, which reads the signature only.</summary>
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01];

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _cutId;
    private Guid _mediumId;
    private Guid _longId;
    private Guid _colourId;
    private Guid _browsId;
    private Guid _strzyzenieId;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var cut = Service("Cut", 1, description: "A wash, a cut and a blow-dry.");
            var medium = Service("Keratin" + ServiceRules.VariantSeparator + "Medium hair", 2, variantGroup: "Keratin", variantLabel: "Medium hair");
            var longHair = Service("Keratin" + ServiceRules.VariantSeparator + "Long hair", 3, variantGroup: "Keratin", variantLabel: "Long hair");
            var colour = Service("Colour", 4, active: false);
            var brows = Service("Brows", 5);
            db.Services.AddRange(cut, medium, longHair, colour, brows);
            await db.SaveChangesAsync();
            (_cutId, _mediumId, _longId, _colourId, _browsId) = (cut.Id, medium.Id, longHair.Id, colour.Id, brows.Id);
        }

        await using var polishScope = factory.CreateTenantScope(_polish.Id);
        var polishDb = polishScope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var strzyzenie = new Service { Name = "Strzyżenie", Duration = Duration.FromMinutes(30), Price = 80m, Currency = "PLN", SortOrder = 1 };
        polishDb.Services.Add(strzyzenie);
        await polishDb.SaveChangesAsync();
        _strzyzenieId = strzyzenie.Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_edit_page_carries_the_picture_form_with_the_letter_until_a_picture_is_uploaded()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var html = await GetOkAsync(owner, EditPath(_cutId));

        html.ShouldContain("data-testid=\"service-photo-form\"");
        html.ShouldContain($"action=\"/admin/services/{_cutId}/photo\"");
        html.ShouldContain("enctype=\"multipart/form-data\"");
        html.ShouldContain("accept=\"image/jpeg,image/png,image/webp\"");
        html.ShouldContain("at most 512 KB");
        html.ShouldContain("data-avatar=\"letter\"");
        html.ShouldNotContain("data-avatar=\"photo\"");
        html.ShouldNotContain("data-testid=\"service-photo-remove\"", customMessage: "there is nothing to remove yet");
        html.ShouldContain("data-testid=\"edit-service-form\"", customMessage: "the details form is still there");
    }

    [Fact]
    public async Task The_file_input_asks_the_browser_to_make_a_large_picture_smaller_in_the_salons_language()
    {
        // ADR 0121: the cap and the longest side come from PictureRules, the words from the resource files.
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var html = await GetOkAsync(owner, EditPath(_cutId));
        var input = InputTag(html, "service-photo-file");

        PictureRules.LongestSide(PictureUse.Service).ShouldBe(960);
        input.ShouldContain("data-shrink-picture=\"service\"");
        input.ShouldContain($"data-shrink-max-bytes=\"{PictureRules.MaxBytes}\"");
        input.ShouldContain($"data-shrink-side=\"{PictureRules.LongestSide(PictureUse.Service)}\"");
        input.ShouldContain("data-shrink-status=\"service-photo-shrunk\"");
        input.ShouldContain("aria-describedby=\"service-photo-hint service-photo-shrunk\"");
        input.ShouldContain("data-shrink-working=\"Making the photo smaller…\"");
        input.ShouldContain("data-shrink-said=\"Photo made smaller: {0} → {1}.\"");
        input.ShouldContain("data-shrink-kb=\"{0} KB\"");
        input.ShouldContain("data-shrink-mb=\"{0} MB\"");
        html.ShouldContain("<p id=\"service-photo-shrunk\" role=\"status\"");
        html.ShouldContain("<script type=\"module\" src=\"/js/shrink-picture.js");
        html.ShouldContain("A JPEG, PNG or WebP picture. A photo straight from your phone is fine: it is made smaller to at most 512 KB as it is sent.");

        using var polish = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        var form = await GetOkAsync(polish, EditPath(_strzyzenieId));
        var polishInput = InputTag(form, "service-photo-file");
        polishInput.ShouldContain("data-shrink-working=\"Zmniejszanie zdjęcia…\"");
        polishInput.ShouldContain("data-shrink-said=\"Zdjęcie zmniejszone: {0} → {1}.\"");
        form.ShouldContain("Zdjęcie JPEG, PNG lub WebP. Może być prosto z telefonu: przy wysyłaniu zostanie zmniejszone do najwyżej 512 KB.");
    }

    [Fact]
    public async Task An_uploaded_picture_shows_on_the_booking_list_in_the_more_sheet_and_on_the_admin_list()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await UploadAsync(owner, _cutId, Png, "cut.png", "image/png");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(EditPath(_cutId));
        var stored = (await PhotoAsync(_studio.Id, _cutId)).ShouldNotBeNull();
        stored.ContentType.ShouldBe("image/png");
        stored.Bytes.ShouldBe(Png);
        var address = $"/service-photo/{_cutId}?v={PictureRules.VersionOf(stored.UpdatedAt)}";

        var edit = await GetOkAsync(owner, EditPath(_cutId));
        edit.ShouldContain("Picture saved.");
        edit.ShouldContain($"src=\"{address}\"");
        edit.ShouldContain("data-testid=\"service-photo-remove\"");

        using var visitor = factory.ClientFor(HostA);
        var book = await GetOkAsync(visitor, "/book");
        Dots(book).ShouldBe([$"photo:{address}", "letter:K", "letter:B"], "Cut's picture; the Keratin options and Brows keep their letter");
        book.ShouldContain($"<img src=\"{address}\" alt=\"\" width=\"32\" height=\"32\" loading=\"lazy\"", customMessage: "decorative next to the visible name, the size in the markup");
        SheetPhotos(book).ShouldBe([address], "the More sheet of Cut shows it larger above the text");
        book.IndexOf("data-testid=\"service-sheet-photo\"", StringComparison.Ordinal).ShouldBeLessThan(book.IndexOf("data-testid=\"service-sheet-text\"", StringComparison.Ordinal), "above the description");

        var list = await GetOkAsync(owner, "/admin/services");
        Thumbs(list).ShouldBe([address], "the admin list shows the one picture beside its name");
    }

    [Fact]
    public async Task A_row_of_options_shows_the_picture_of_the_first_option_that_has_one()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, _longId, Png, "long.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var longAddress = $"/service-photo/{_longId}?v={await VersionAsync(_studio.Id, _longId)}";
        using var visitor = factory.ClientFor(HostA);

        Dots(await GetOkAsync(visitor, "/book")).ShouldBe(["letter:C", $"photo:{longAddress}", "letter:B"], "only the second option has one, so the row uses it");

        (await UploadAsync(owner, _mediumId, Jpeg, "medium.jpg", "image/jpeg")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var mediumAddress = $"/service-photo/{_mediumId}?v={await VersionAsync(_studio.Id, _mediumId)}";

        Dots(await GetOkAsync(visitor, "/book")).ShouldBe(["letter:C", $"photo:{mediumAddress}", "letter:B"], "now the first option has one too, and the first comes first");
    }

    [Fact]
    public async Task The_picture_is_served_to_a_visitor_as_what_its_bytes_are_and_may_be_kept_for_good()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        // The browser's word and the file name both say JPEG; the bytes say PNG.
        (await UploadAsync(owner, _cutId, Png, "summer cut by Jo.jpg", "image/jpeg")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var version = await VersionAsync(_studio.Id, _cutId);
        using var visitor = factory.ClientFor(HostA);

        var response = await visitor.GetAsync(new Uri($"/service-photo/{_cutId}?v={version}", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().ToString().ShouldBe("image/png");
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(Png);
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("public, max-age=31536000, immutable");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse("a picture anybody may cache sets no cookie");
        response.Headers.GetValues("Content-Security-Policy").ShouldBe(["default-src 'none'; style-src 'unsafe-inline'; sandbox"]);
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{version}\"");

        // Asked again with what it already holds, a browser is told to keep it and is sent nothing.
        using var again = new HttpRequestMessage(HttpMethod.Get, new Uri($"/service-photo/{_cutId}", UriKind.Relative));
        again.Headers.IfNoneMatch.ParseAdd($"\"{version}\"");
        (await visitor.SendAsync(again)).StatusCode.ShouldBe(HttpStatusCode.NotModified);

        // The owner's own request carried the sign-in cookie: the same picture, never for a cache others share.
        var forOwner = await owner.GetAsync(new Uri($"/service-photo/{_cutId}?v={version}", UriKind.Relative));
        forOwner.StatusCode.ShouldBe(HttpStatusCode.OK);
        forOwner.Headers.CacheControl.ShouldNotBeNull().Public.ShouldBeFalse();
    }

    [Fact]
    public async Task An_address_without_the_current_version_gets_the_current_picture_but_must_ask_again()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, _cutId, Png, "a.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var first = await VersionAsync(_studio.Id, _cutId);
        (await UploadAsync(owner, _cutId, Jpeg, "b.jpg", "image/jpeg")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var second = await VersionAsync(_studio.Id, _cutId);
        using var visitor = factory.ClientFor(HostA);

        second.ShouldNotBe(first, "a new picture has a new address");
        (await PhotoCountAsync(_studio.Id)).ShouldBe(1, "the second upload replaced the first");
        foreach (var address in new[] { $"/service-photo/{_cutId}?v={first}", $"/service-photo/{_cutId}", $"/service-photo/{_cutId}?v=nonsense" })
        {
            var stale = await visitor.GetAsync(new Uri(address, UriKind.Relative));
            stale.StatusCode.ShouldBe(HttpStatusCode.OK, address);
            stale.Content.Headers.ContentType.ShouldNotBeNull().ToString().ShouldBe("image/jpeg", address);
            (await stale.Content.ReadAsByteArrayAsync()).ShouldBe(Jpeg, address);
            stale.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-cache", address);
        }

        var current = await visitor.GetAsync(new Uri($"/service-photo/{_cutId}?v={second}", UriKind.Relative));
        current.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("public, max-age=31536000, immutable");
    }

    [Fact]
    public async Task A_text_file_renamed_to_jpg_an_svg_and_a_gif_are_refused_with_a_sentence()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var response = await UploadAsync(owner, _cutId, Encoding.UTF8.GetBytes("name,price\nCut,20\n"), "cut.jpg", "image/jpeg");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(EditPath(_cutId));
        var edit = await GetOkAsync(owner, EditPath(_cutId));
        edit.ShouldContain("data-testid=\"service-photo-problem\"");
        edit.ShouldContain("That file is not a JPEG, PNG or WebP picture.");
        edit.ShouldNotContain("Picture saved.");

        await UploadAsync(owner, _cutId, Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"), "cut.svg", "image/svg+xml");
        (await GetOkAsync(owner, EditPath(_cutId))).ShouldContain("That file is not a JPEG, PNG or WebP picture.");
        await UploadAsync(owner, _cutId, Encoding.ASCII.GetBytes("GIF89a\u0001\u0000\u0001\u0000\u0000\u0000\u0000"), "cut.gif", "image/gif");
        (await GetOkAsync(owner, EditPath(_cutId))).ShouldContain("That file is not a JPEG, PNG or WebP picture.");

        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task A_picture_over_512_KB_is_refused_one_of_exactly_512_KB_is_taken_and_a_camera_sized_one_gets_the_sentence()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var tooLarge = await UploadAsync(owner, _cutId, Padded(Png, PictureRules.MaxBytes + 1), "large.png", "image/png");

        tooLarge.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var edit = await GetOkAsync(owner, EditPath(_cutId));
        edit.ShouldContain("data-testid=\"service-photo-problem\"");
        edit.ShouldContain("That picture is larger than 512 KB.");
        (await PhotoAsync(_studio.Id, _cutId)).ShouldBeNull();

        (await UploadAsync(owner, _cutId, Padded(Jpeg, 6 * 1024 * 1024), "IMG_0042.jpg", "image/jpeg")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, EditPath(_cutId))).ShouldContain("That picture is larger than 512 KB.");
        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);

        (await UploadAsync(owner, _cutId, Padded(Png, PictureRules.MaxBytes), "just.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PhotoAsync(_studio.Id, _cutId)).ShouldNotBeNull().Bytes.Length.ShouldBe(PictureRules.MaxBytes);
    }

    [Fact]
    public async Task Posting_no_file_asks_for_one()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        using var form = new MultipartFormDataContent { { new StringContent(await TokenAsync(owner, _cutId)), "__RequestVerificationToken" } };

        var response = await owner.PostAsync(new Uri(PhotoPath(_cutId), UriKind.Relative), form);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetOkAsync(owner, EditPath(_cutId))).ShouldContain("Choose a picture first.");
    }

    [Fact]
    public async Task The_sentences_are_in_the_salons_language()
    {
        using var owner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var form = await GetOkAsync(owner, EditPath(_strzyzenieId));
        form.ShouldContain("Zdjęcie");
        form.ShouldContain("najwyżej 512 KB");

        await UploadAsync(owner, _strzyzenieId, Encoding.UTF8.GetBytes("to nie jest zdjęcie"), "zdjecie.png", "image/png");
        (await GetOkAsync(owner, EditPath(_strzyzenieId))).ShouldContain("Ten plik nie jest zdjęciem JPEG, PNG ani WebP.");

        await UploadAsync(owner, _strzyzenieId, Padded(Png, PictureRules.MaxBytes + 1), "duze.png", "image/png");
        (await GetOkAsync(owner, EditPath(_strzyzenieId))).ShouldContain("To zdjęcie ma więcej niż 512 KB.");

        await UploadAsync(owner, _strzyzenieId, Png, "strzyzenie.png", "image/png");
        (await GetOkAsync(owner, EditPath(_strzyzenieId))).ShouldContain("Zdjęcie zapisane.");
    }

    [Fact]
    public async Task Removing_the_picture_deletes_it_and_falls_back_to_the_letter()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, _cutId, Png, "cut.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var version = await VersionAsync(_studio.Id, _cutId);

        var response = await PostWithTokenOfAsync(owner, _cutId, PhotoPath(_cutId) + "/remove");

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(EditPath(_cutId));
        (await PhotoCountAsync(_studio.Id)).ShouldBe(0, "removed means deleted");
        var edit = await GetOkAsync(owner, EditPath(_cutId));
        edit.ShouldContain("Picture removed.");
        edit.ShouldNotContain("data-avatar=\"photo\"");
        using var visitor = factory.ClientFor(HostA);
        var book = await GetOkAsync(visitor, "/book");
        Dots(book).ShouldBe(["letter:C", "letter:K", "letter:B"], "every row has its letter again, exactly as before");
        SheetPhotos(book).ShouldBeEmpty();
        Thumbs(await GetOkAsync(owner, "/admin/services")).ShouldBeEmpty();
        (await visitor.GetAsync(new Uri($"/service-photo/{_cutId}?v={version}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Removing_the_picture_asks_first_and_the_answer_removes_it()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, _cutId, Png, "cut.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        // The button only opens the question (ADR 0123); the form that removes is inside it, with the red button.
        var ask = ConfirmStep.Find(await GetOkAsync(owner, EditPath(_cutId)), "confirm-service-photo-remove");
        ask.Summary.ShouldBe("Remove picture");
        ask.Question.ShouldBe("Remove this picture? Clients see the first letter of the name until you upload another.");
        ask.Yes.ShouldBe("Yes, remove the picture");
        ask.Action.ShouldBe(PhotoPath(_cutId) + "/remove");

        var response = await ask.AnswerYesAsync(owner);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(EditPath(_cutId));
        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);
        (await GetOkAsync(owner, EditPath(_cutId))).ShouldContain("Picture removed.");

        using var polish = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        (await UploadAsync(polish, _strzyzenieId, Png, "strzyzenie.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var polishAsk = ConfirmStep.Find(await GetOkAsync(polish, EditPath(_strzyzenieId)), "confirm-service-photo-remove");
        polishAsk.Summary.ShouldBe("Usuń zdjęcie");
        polishAsk.Question.ShouldBe("Usunąć to zdjęcie? Dopóki nie prześlesz innego, klienci widzą pierwszą literę nazwy.");
        polishAsk.Yes.ShouldBe("Tak, usuń zdjęcie");
    }

    [Fact]
    public async Task Deleting_the_service_deletes_its_picture_with_it()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, _browsId, Png, "brows.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PhotoCountAsync(_studio.Id)).ShouldBe(1);

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            (await db.Services.Where(s => s.Id == _browsId).ExecuteDeleteAsync()).ShouldBe(1);
        }

        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task Another_salons_picture_is_not_found_and_cannot_be_changed()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, _cutId, Png, "cut.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var version = await VersionAsync(_studio.Id, _cutId);
        using var polishVisitor = factory.ClientFor(HostB);
        using var polishOwner = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);
        using var platform = factory.ClientFor("localhost");

        (await polishVisitor.GetAsync(new Uri($"/service-photo/{_cutId}?v={version}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await polishOwner.GetAsync(new Uri($"/service-photo/{_cutId}?v={version}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await platform.GetAsync(new Uri($"/service-photo/{_cutId}?v={version}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // The Polish owner's own form gives a valid token; Cut is still not theirs to touch.
        (await UploadWithTokenAsync(polishOwner, await TokenAsync(polishOwner, _strzyzenieId), _cutId, Jpeg)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostWithTokenOfAsync(polishOwner, _strzyzenieId, PhotoPath(_cutId) + "/remove")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PhotoAsync(_studio.Id, _cutId)).ShouldNotBeNull().Bytes.ShouldBe(Png);
        (await PhotoCountAsync(_polish.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task An_inactive_services_picture_is_not_served_to_a_visitor()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, _colourId, Png, "colour.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await UploadAsync(owner, _browsId, Png, "brows.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var colour = $"/service-photo/{_colourId}?v={await VersionAsync(_studio.Id, _colourId)}";
        var brows = $"/service-photo/{_browsId}?v={await VersionAsync(_studio.Id, _browsId)}";
        using var visitor = factory.ClientFor(HostA);

        (await visitor.GetAsync(new Uri(colour, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // The owner still sees it on the admin list, picture and all; that copy is theirs alone to keep.
        var forOwner = await owner.GetAsync(new Uri(colour, UriKind.Relative));
        forOwner.StatusCode.ShouldBe(HttpStatusCode.OK);
        forOwner.Headers.CacheControl.ShouldNotBeNull().Public.ShouldBeFalse();
        (await forOwner.Content.ReadAsByteArrayAsync()).ShouldBe(Png);
        Thumbs(await GetOkAsync(owner, "/admin/services")).ShouldBe([colour, brows], "in the order of the list");

        // A service switched off stops being shown at once.
        (await visitor.GetAsync(new Uri(brows, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.OK);
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            await db.Services.Where(s => s.Id == _browsId).ExecuteUpdateAsync(s => s.SetProperty(m => m.IsActive, false));
        }

        (await visitor.GetAsync(new Uri(brows, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_receptionist_cannot_upload_or_remove_and_a_manager_can()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        using var manager = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Manager);
        using var receptionist = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        (await UploadAsync(owner, _browsId, Png, "brows.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var token = IdentityTestClient.AntiForgeryToken(await GetOkAsync(receptionist, "/admin/appointments"));

        var upload = await UploadWithTokenAsync(receptionist, token, _cutId, Png);
        var remove = await receptionist.PostAsync(
            new Uri(PhotoPath(_browsId) + "/remove", UriKind.Relative),
            new FormUrlEncodedContent([new KeyValuePair<string, string>("__RequestVerificationToken", token)]));

        upload.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        upload.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        remove.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        remove.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");
        (await PhotoAsync(_studio.Id, _cutId)).ShouldBeNull();
        (await PhotoAsync(_studio.Id, _browsId)).ShouldNotBeNull();

        (await UploadAsync(manager, _cutId, Png, "cut.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PhotoAsync(_studio.Id, _cutId)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Without_a_sign_in_or_the_anti_forgery_token_nothing_is_stored()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        using var anonymous = factory.ClientFor(HostA);

        using var unsigned = FileForm(Png, "cut.png", "image/png");
        var noToken = await owner.PostAsync(new Uri(PhotoPath(_cutId), UriKind.Relative), unsigned);
        using var again = FileForm(Png, "cut.png", "image/png");
        var noSignIn = await anonymous.PostAsync(new Uri(PhotoPath(_cutId), UriKind.Relative), again);

        noToken.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        noSignIn.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        noSignIn.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");
        (await PhotoCountAsync(_studio.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task A_service_the_salon_does_not_have_is_not_found()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var nothing = Guid.NewGuid();

        (await UploadWithTokenAsync(owner, await TokenAsync(owner, _cutId), nothing, Png)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostWithTokenOfAsync(owner, _cutId, PhotoPath(nothing) + "/remove")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var visitor = factory.ClientFor(HostA);
        (await visitor.GetAsync(new Uri($"/service-photo/{nothing}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await visitor.GetAsync(new Uri($"/service-photo/{_cutId}", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound, "Cut has no picture yet");
        (await visitor.GetAsync(new Uri("/service-photo/not-an-id", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_database_itself_keeps_one_salons_pictures_from_another()
    {
        using var owner = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        (await UploadAsync(owner, _cutId, Png, "cut.png", "image/png")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        await AppRole.EnsureAsync();

        (await CountAsAppRoleAsync(_studio.Id)).ShouldBe(1);
        (await CountAsAppRoleAsync(_polish.Id)).ShouldBe(0);
        (await CountAsAppRoleAsync(null)).ShouldBe(0);

        await using var connection = new NpgsqlConnection(SalonWebApplicationFactory.TestConnectionString);
        await connection.OpenAsync();
        await using var applied = new NpgsqlCommand("SELECT count(*) FROM public.\"__EFMigrationsHistory\" WHERE migration_id LIKE '%\\_ServicePhotos'", connection);
        ((long)(await applied.ExecuteScalarAsync())!).ShouldBe(1, "the ServicePhotos migration is applied");
        await using var policy = new NpgsqlCommand(
            """
            SELECT c.relrowsecurity AND c.relforcerowsecurity, (SELECT string_agg(p.polname, ',') FROM pg_policy p WHERE p.polrelid = c.oid)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'salon' AND c.relname = 'service_photos'
            """, connection);
        await using var reader = await policy.ExecuteReaderAsync();
        (await reader.ReadAsync()).ShouldBeTrue("table salon.service_photos not found");
        reader.GetBoolean(0).ShouldBeTrue("row level security is enabled and forced");
        reader.GetString(1).ShouldBe("tenant_isolation");
    }

    private static Service Service(string name, int sortOrder, string? description = null, string? variantGroup = null, string? variantLabel = null, bool active = true)
        => new()
        {
            Name = name,
            Description = description,
            VariantGroup = variantGroup,
            VariantLabel = variantLabel,
            Duration = Duration.FromMinutes(30),
            Price = 20m,
            Currency = "GBP",
            SortOrder = sortOrder,
            IsActive = active,
        };

    private static string EditPath(Guid serviceId) => $"/admin/services/{serviceId}";

    private static string PhotoPath(Guid serviceId) => $"/admin/services/{serviceId}/photo";

    /// <summary>The picture with zero bytes after it up to <paramref name="length"/>: still that kind of file by its first bytes.</summary>
    private static byte[] Padded(byte[] start, int length)
    {
        var bytes = new byte[length];
        start.CopyTo(bytes, 0);
        return bytes;
    }

    /// <summary>The circle at the left of every row of the booking list, in order: "photo:" with its address or "letter:" with the letter.</summary>
    private static List<string> Dots(string html)
        => DotPattern().Matches(html)
            .Select(m => m.Groups["src"].Success ? "photo:" + WebUtility.HtmlDecode(m.Groups["src"].Value) : "letter:" + m.Groups["letter"].Value)
            .ToList();

    private static List<string> SheetPhotos(string html)
        => SheetPhotoPattern().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups["src"].Value)).ToList();

    private static List<string> Thumbs(string html)
        => ThumbPattern().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups["src"].Value)).ToList();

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

    private static async Task<string> TokenAsync(HttpClient client, Guid serviceId)
        => IdentityTestClient.AntiForgeryToken(await GetOkAsync(client, EditPath(serviceId)));

    private static MultipartFormDataContent FileForm(byte[] content, string fileName, string contentType)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "photo", fileName } };
    }

    private static async Task<HttpResponseMessage> UploadWithTokenAsync(HttpClient client, string token, Guid serviceId, byte[] content, string fileName = "photo.png", string contentType = "image/png")
    {
        using var form = FileForm(content, fileName, contentType);
        form.Add(new StringContent(token), "__RequestVerificationToken");
        return await client.PostAsync(new Uri(PhotoPath(serviceId), UriKind.Relative), form);
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid serviceId, byte[] content, string fileName, string contentType)
        => await UploadWithTokenAsync(client, await TokenAsync(client, serviceId), serviceId, content, fileName, contentType);

    /// <summary>Posts to <paramref name="path"/> with a token taken from the edit page of <paramref name="ownId"/>, a service the client may open.</summary>
    private static async Task<HttpResponseMessage> PostWithTokenOfAsync(HttpClient client, Guid ownId, string path)
        => await client.PostAsync(
            new Uri(path, UriKind.Relative),
            new FormUrlEncodedContent([new KeyValuePair<string, string>("__RequestVerificationToken", await TokenAsync(client, ownId))]));

    private async Task<ServicePhoto?> PhotoAsync(Guid tenantId, Guid serviceId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().ServicePhotos.AsNoTracking().FirstOrDefaultAsync(p => p.ServiceId == serviceId);
    }

    private async Task<string> VersionAsync(Guid tenantId, Guid serviceId)
        => PictureRules.VersionOf((await PhotoAsync(tenantId, serviceId)).ShouldNotBeNull().UpdatedAt);

    private async Task<int> PhotoCountAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().ServicePhotos.CountAsync();
    }

    private static async Task<long> CountAsAppRoleAsync(Guid? tenantId)
    {
        await using var connection = new NpgsqlConnection(AppRole.ConnectionString);
        await connection.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, false)", connection);
        set.Parameters.AddWithValue("tenant", tenantId?.ToString() ?? string.Empty);
        await set.ExecuteNonQueryAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM salon.service_photos", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [GeneratedRegex("<img src=\"(?<src>[^\"]+)\"[^>]*class=\"service-dot service-photo\"|<span class=\"service-dot\" aria-hidden=\"true\"(?: data-tint=\"\\d\")?>(?<letter>[^<]*)</span>")]
    private static partial Regex DotPattern();

    [GeneratedRegex("<img src=\"(?<src>[^\"]+)\"[^>]*data-testid=\"service-sheet-photo\"")]
    private static partial Regex SheetPhotoPattern();

    [GeneratedRegex("<img src=\"(?<src>[^\"]+)\"[^>]*data-testid=\"service-thumb\"")]
    private static partial Regex ThumbPattern();
}