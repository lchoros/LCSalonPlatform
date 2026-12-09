using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;
using Salon.Web.Framework.Ui;

namespace Salon.Tests.Integration.Booking;

/// <summary>
/// The soft colour of a service's letter tile on <c>/book</c> (ADR 0133): a row without a picture carries its
/// category's tint as <c>data-tint</c> beside its letter, every row of one category the same; a row with a picture is
/// as it was; a service without a category takes its own name's; nothing is drawn with an inline style.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class ServiceTintTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Host = "studio-20.localhost";

    private Tenant _studio = null!;
    private Guid _browTintId;

    /// <summary>
    /// Hair with its subcategory Women (a cut, and Keratin in two lengths), Brows (a tint with a picture, a lamination),
    /// and a consultation filed nowhere. Seven services: no filters, one page.
    /// </summary>
    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");

        await using var scope = factory.CreateTenantScope(_studio.Id);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var hair = new ServiceCategory { Name = "Hair", SortOrder = 1 };
        var women = new ServiceCategory { Name = "Women", SortOrder = 1, ParentId = hair.Id };
        var brows = new ServiceCategory { Name = "Brows", SortOrder = 2 };
        db.ServiceCategories.AddRange(hair, women, brows);

        var browTint = Service("Brow tint", brows.Id, 4);
        db.Services.AddRange(
            Service("Ladies cut", women.Id, 1),
            Service("Keratin" + ServiceRules.VariantSeparator + "Medium hair", women.Id, 2, "Keratin", "Medium hair"),
            Service("Keratin" + ServiceRules.VariantSeparator + "Long hair", women.Id, 3, "Keratin", "Long hair"),
            browTint,
            Service("Brow lamination", brows.Id, 5),
            Service("Consultation", null, 6));
        db.ServicePhotos.Add(new ServicePhoto
        {
            ServiceId = browTint.Id,
            ContentType = "image/png",
            Bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="),
            UpdatedAt = SystemClock.Instance.GetCurrentInstant(),
        });
        await db.SaveChangesAsync();
        _browTintId = browTint.Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_row_without_a_picture_wears_its_categorys_tint_under_its_letter_and_one_with_a_picture_is_as_it_was()
    {
        using var visitor = factory.ClientFor(Host);

        var book = await GetOkAsync(visitor, "/book");

        Tiles(book).ShouldBe(
        [
            $"tint {ServiceTint.Of("Women")}: L",
            $"tint {ServiceTint.Of("Women")}: K",
            "photo",
            $"tint {ServiceTint.Of("Brows")}: B",
            $"tint {ServiceTint.Of("Consultation")}: C",
        ],
        "Women's cut and its Keratin options share Women's tint; the brow tint keeps its picture; the lamination wears Brows'; the consultation its own name's");
        ServiceTint.Of("Women").ShouldNotBe(ServiceTint.Of("Brows"), "the fixture's two categories are told apart");
        book.ShouldContain($"<img src=\"/service-photo/{_browTintId}?v=", Case.Sensitive);
        PhotoTag(book).ShouldNotContain("data-tint", Case.Sensitive, "a picture is untouched");
    }

    [Fact]
    public async Task The_list_draws_its_tints_without_an_inline_style()
    {
        using var visitor = factory.ClientFor(Host);

        var book = await GetOkAsync(visitor, "/book");

        var lists = ListPattern().Matches(book).Select(m => m.Value).ToList();
        lists.ShouldNotBeEmpty();
        lists.ShouldAllBe(list => list.Contains("data-tint=\"", StringComparison.Ordinal));
        lists.ShouldAllBe(list => !list.Contains("style=", StringComparison.OrdinalIgnoreCase), "CSP: the stylesheet draws the tint, never a style attribute");
    }

    private static Service Service(string name, Guid? categoryId, int sortOrder, string? variantGroup = null, string? variantLabel = null)
        => new() { Name = name, Currency = "GBP", Duration = Duration.FromMinutes(30), Price = 20m, SortOrder = sortOrder, CategoryId = categoryId, VariantGroup = variantGroup, VariantLabel = variantLabel };

    private static async Task<string> GetOkAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>The tile at the left of every row, in order: "photo", or its tint and its letter.</summary>
    private static List<string> Tiles(string html)
        => [.. TilePattern().Matches(html).Select(m => m.Groups["tint"].Success ? $"tint {m.Groups["tint"].Value}: {m.Groups["letter"].Value}" : "photo")];

    private static string PhotoTag(string html) => PhotoPattern().Match(html).ShouldNotBeNull().Value;

    [GeneratedRegex("<img [^>]*class=\"service-dot service-photo\"[^>]*>|<span class=\"service-dot\" aria-hidden=\"true\" data-tint=\"(?<tint>\\d)\">(?<letter>[^<]*)</span>")]
    private static partial Regex TilePattern();

    [GeneratedRegex("<img [^>]*class=\"service-dot service-photo\"[^>]*>")]
    private static partial Regex PhotoPattern();

    [GeneratedRegex("<ul class=\"service-rows\".*?</ul>\\s*</section>", RegexOptions.Singleline)]
    private static partial Regex ListPattern();
}