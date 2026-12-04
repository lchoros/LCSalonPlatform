using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Catalog;

/// <summary>
/// Subcategories (ADR 0101) over HTTP: the owner adds, renames and switches off subcategories under a category (names
/// unique among siblings, two levels only, nothing of another salon); the service forms offer "Hair › Women"; the admin
/// list names a subcategory under its parent; <c>/book</c> shows a second, smaller row of tiles under a category that has
/// subcategories with active services, and a subcategory address narrows the list and marks both rows, through search,
/// pages and "add another service"; the price list file reads and writes "Hair &gt; Women".
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class SubcategoriesTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string CategoriesPath = "/admin/services/categories";
    private const string ImportPath = "/admin/services/import";

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _hair;
    private Guid _nails;
    private Guid _women;
    private Guid _men;
    private Guid _kids;
    private Guid _teens;
    private Guid _polishCategory;
    private readonly Dictionary<string, Guid> _services = new(StringComparer.Ordinal);

    /// <summary>
    /// Studio 20: Hair (Consultation, Blow-dry) with Women (Ladies cut, Ladies colour), Men (Gents cut), Kids (only a
    /// service out of use) and Teens (switched off, with Teen cut); Nails with four services. Ten active services, so
    /// <c>/book</c> shows its filters. The Polish salon has a category of its own.
    /// </summary>
    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");

        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var hair = new ServiceCategory { Name = "Hair", SortOrder = 1 };
            var nails = new ServiceCategory { Name = "Nails", SortOrder = 2 };
            var women = new ServiceCategory { Name = "Women", SortOrder = 1, ParentId = hair.Id };
            var men = new ServiceCategory { Name = "Men", SortOrder = 2, ParentId = hair.Id };
            var kids = new ServiceCategory { Name = "Kids", SortOrder = 3, ParentId = hair.Id };
            var teens = new ServiceCategory { Name = "Teens", SortOrder = 4, ParentId = hair.Id, IsActive = false };
            db.ServiceCategories.AddRange(hair, nails, women, men, kids, teens);
            (_hair, _nails, _women, _men, _kids, _teens) = (hair.Id, nails.Id, women.Id, men.Id, kids.Id, teens.Id);

            var order = 0;
            foreach (var (name, category) in new[]
            {
                ("Gents cut", men.Id), ("Ladies cut", women.Id), ("Consultation", hair.Id), ("Ladies colour", women.Id), ("Teen cut", teens.Id),
                ("Blow-dry", hair.Id), ("Manicure", nails.Id), ("Pedicure", nails.Id), ("Gel nails", nails.Id), ("Nail art", nails.Id),
            })
            {
                var service = Service(name, category, ++order);
                db.Services.Add(service);
                _services[name] = service.Id;
            }

            var retired = Service("Kids cut", kids.Id, ++order);
            retired.IsActive = false;
            db.Services.Add(retired);
            _services[retired.Name] = retired.Id;
            await db.SaveChangesAsync();
        }

        await using (var scope = factory.CreateTenantScope(_polish.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var category = new ServiceCategory { Name = "Fryzjerstwo", SortOrder = 1 };
            db.ServiceCategories.Add(category);
            await db.SaveChangesAsync();
            _polishCategory = category.Id;
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_categories_page_shows_subcategories_indented_under_their_parent_in_order()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        var html = await GetAsync(client, CategoriesPath);

        RowNames(html).ShouldBe(["Hair", "Women", "Men", "Kids", "Teens", "Nails"], "each parent followed by its subcategories");
        Count(html, "data-testid=\"category-row\"").ShouldBe(2, "the top-level rows are what they were");
        Count(html, "data-testid=\"subcategory-row\"").ShouldBe(4);
        Count(html, "data-testid=\"add-subcategory-form\"").ShouldBe(2, "only a top-level category takes a subcategory");
        html.ShouldContain($"action=\"/admin/services/categories/{_hair}/subcategories\"");
        html.ShouldNotContain($"action=\"/admin/services/categories/{_women}/subcategories\"");
        html.ShouldContain($"action=\"/admin/services/categories/{_women}/rename\"");
        html.ShouldContain($"action=\"/admin/services/categories/{_women}/deactivate\"");
        html.ShouldContain($"action=\"/admin/services/categories/{_teens}/activate\"");
        html.ShouldContain("data-testid=\"subcategory-service-count\">2 services<");
        html.ShouldContain("New subcategory under Hair");
        html.ShouldNotContain("Fryzjerstwo");
    }

    [Fact]
    public async Task The_owner_adds_a_subcategory_last_under_its_parent_with_a_flash()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        var response = await PostAsync(client, $"{CategoriesPath}/{_hair}/subcategories", new() { ["Name"] = "  Brides  " });

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(CategoriesPath);
        var brides = (await CategoriesAsync(_studio.Id)).Single(c => c.Name == "Brides");
        (brides.ParentId, brides.SortOrder, brides.IsActive, brides.TenantId).ShouldBe(((Guid?)_hair, 5, true, _studio.Id));

        var nail = await PostAsync(client, $"{CategoriesPath}/{_nails}/subcategories", new() { ["Name"] = "Gel" });
        nail.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await CategoriesAsync(_studio.Id)).Single(c => c.Name == "Gel").SortOrder.ShouldBe(1, "first under its own parent");

        var html = await GetAsync(client, CategoriesPath);
        html.ShouldContain("Subcategory “Gel” has been added.");
        RowNames(html).ShouldBe(["Hair", "Women", "Men", "Kids", "Teens", "Brides", "Nails", "Gel"]);
    }

    [Fact]
    public async Task A_name_is_unique_among_siblings_only()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        var twin = await PostAsync(client, $"{CategoriesPath}/{_hair}/subcategories", new() { ["Name"] = " women " });
        twin.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = WebUtility.HtmlDecode(await twin.Content.ReadAsStringAsync());
        html.ShouldContain("This category already has a subcategory with this name.");
        Regex.Match(html, $"<input[^>]*id=\"new-subcategory-{_hair}\"[^>]*>").Value.ShouldContain("input-validation-error");
        Regex.Match(html, $"<input[^>]*id=\"new-subcategory-{_hair}\"[^>]*>").Value.ShouldContain("value=\" women \"");
        Regex.Match(html, $"<input[^>]*id=\"new-subcategory-{_nails}\"[^>]*>").Value.ShouldNotContain("input-validation-error");

        // Another parent may have one of the same name; so may the top level; a subcategory may be called like a category.
        (await PostAsync(client, $"{CategoriesPath}/{_nails}/subcategories", new() { ["Name"] = "Women" })).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PostAsync(client, CategoriesPath, new() { ["Name"] = "Women" })).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await PostAsync(client, $"{CategoriesPath}/{_nails}/subcategories", new() { ["Name"] = "Hair" })).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await CategoriesAsync(_studio.Id)).Count(c => c.Name == "Women").ShouldBe(3);

        // ... but two top-level categories still cannot share one.
        var top = await PostAsync(client, CategoriesPath, new() { ["Name"] = "NAILS" });
        top.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await top.Content.ReadAsStringAsync()).ShouldContain("A category with this name already exists.");

        // Renaming follows the same rule: a sibling's name is refused, a name used under another parent is fine.
        var clash = await PostAsync(client, $"{CategoriesPath}/{_men}/rename", new() { ["Name"] = "WOMEN" });
        clash.StatusCode.ShouldBe(HttpStatusCode.OK);
        var clashHtml = await clash.Content.ReadAsStringAsync();
        clashHtml.ShouldContain("A category with this name already exists.");
        Regex.Match(clashHtml, $"<input[^>]*id=\"rename-{_men}\"[^>]*>").Value.ShouldContain("input-validation-error");
        (await PostAsync(client, $"{CategoriesPath}/{_men}/rename", new() { ["Name"] = "Nails" })).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await CategoriesAsync(_studio.Id)).Single(c => c.Id == _men).Name.ShouldBe("Nails");
    }

    [Fact]
    public async Task There_is_no_third_level_and_another_salons_category_is_no_parent()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);
        var before = (await CategoriesAsync(_studio.Id)).Count;

        (await PostAsync(client, $"{CategoriesPath}/{_women}/subcategories", new() { ["Name"] = "Long hair" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostAsync(client, $"{CategoriesPath}/{_polishCategory}/subcategories", new() { ["Name"] = "Hijacked" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostAsync(client, $"{CategoriesPath}/{Guid.NewGuid()}/subcategories", new() { ["Name"] = "Nowhere" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // The top-level form cannot be talked into it either.
        var crafted = await PostAsync(client, CategoriesPath, new() { ["Name"] = "Long hair", ["ParentId"] = _women.ToString() });
        crafted.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await crafted.Content.ReadAsStringAsync()).ShouldContain("Subcategories can only be added under one of your top-level categories.");

        (await CategoriesAsync(_studio.Id)).Count.ShouldBe(before);
        (await CategoriesAsync(_polish.Id)).ShouldHaveSingleItem().Name.ShouldBe("Fryzjerstwo");
    }

    [Fact]
    public async Task A_subcategory_is_switched_off_and_on_and_a_parent_switched_off_hides_its_subcategories()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        (await PostAsync(client, $"{CategoriesPath}/{_men}/deactivate", new())).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await CategoriesAsync(_studio.Id)).Single(c => c.Id == _men).IsActive.ShouldBeFalse();
        (await GetAsync(client, "/admin/services/new")).ShouldNotContain("Hair › Men");
        (await PostAsync(client, $"{CategoriesPath}/{_men}/activate", new())).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, "/admin/services/new")).ShouldContain("Hair › Men");

        (await PostAsync(client, $"{CategoriesPath}/{_hair}/deactivate", new())).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var page = await GetAsync(client, CategoriesPath);
        page.ShouldContain("data-testid=\"subcategories-hidden\"");
        var form = await GetAsync(client, "/admin/services/new");
        form.ShouldNotContain("Hair › Women");
        form.ShouldNotContain(">Hair<");
        using var visitor = factory.ClientFor(HostA);
        var book = await GetAsync(visitor, $"/book?category={_hair}");
        book.ShouldNotContain("data-testid=\"subfilter-tiles\"", Case.Sensitive, "a parent switched off hides its subcategories from clients");
        (await CategoriesAsync(_studio.Id)).Single(c => c.Id == _women).IsActive.ShouldBeTrue("its own switch is left as it was");
    }

    [Fact]
    public async Task The_service_forms_offer_subcategories_under_their_parent_and_a_service_is_filed_under_one()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        var form = await GetAsync(client, "/admin/services/new");
        Options(form).ShouldBe(["No category", "Hair", "Hair › Women", "Hair › Men", "Hair › Kids", "Nails"], "Teens is switched off");

        var created = await PostAsync(client, "/admin/services/new", new()
        {
            ["Name"] = "Beard trim",
            ["Description"] = string.Empty,
            ["CategoryId"] = _men.ToString(),
            ["DurationMinutes"] = "15",
            ["Price"] = "10.00",
            ["BufferAfterMinutes"] = "0",
            ["ProcessingMinutes"] = "0",
            ["ProcessingStartsAfterMinutes"] = "0",
        }, "/admin/services/new");
        created.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await ServicesAsync(_studio.Id)).Single(s => s.Name == "Beard trim").CategoryId.ShouldBe(_men);

        // A service in a subcategory that is switched off keeps it on its form, named with its parent.
        var edit = await GetAsync(client, $"/admin/services/{_services["Teen cut"]}");
        Options(edit).ShouldBe(["No category", "Hair", "Hair › Women", "Hair › Men", "Hair › Kids", "Hair › Teens", "Nails"]);
        edit.ShouldContain($"<option selected=\"selected\" value=\"{_teens}\">Hair › Teens</option>");
    }

    [Fact]
    public async Task The_admin_list_names_each_subcategory_under_its_parent_and_keeps_one_tile_per_category()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        var all = await GetAsync(client, "/admin/services");
        Count(all, "data-testid=\"filter-tile\"").ShouldBe(3, "All, Hair and Nails");
        Regex.Matches(all, "data-testid=\"group-heading\">\\s*<span>(?<name>[^<]+)</span>").Select(m => m.Groups["name"].Value).ShouldBe(["Hair", "Nails"]);
        Regex.Matches(all, "data-testid=\"subgroup\" data-subcategory=\"(?<name>[^\"]+)\"").Select(m => m.Groups["name"].Value).ShouldBe(["Women", "Men", "Kids", "Teens"]);
        CardNames(all).Take(7).ShouldBe(["Consultation", "Blow-dry", "Ladies cut", "Ladies colour", "Gents cut", "Kids cut", "Teen cut"]);
        all.ShouldContain("data-testid=\"badge-subcategory-inactive\"");

        var hair = await GetAsync(client, $"/admin/services?category={_hair}");
        CardNames(hair).ShouldBe(["Consultation", "Blow-dry", "Ladies cut", "Ladies colour", "Gents cut", "Kids cut", "Teen cut"], "Hair is all of Hair");
        hair.ShouldContain($"href=\"/admin/services?category={_hair}\" class=\"filter-tile accent-0 is-on\" aria-current=\"true\"");
    }

    [Fact]
    public async Task On_book_a_category_with_subcategories_gets_a_second_row_of_its_shown_subcategories_with_active_services()
    {
        using var client = factory.ClientFor(HostA);

        var all = await GetAsync(client, "/book");
        all.ShouldNotContain("data-testid=\"subfilter-tiles\"", Case.Sensitive, "nothing chosen yet");
        Count(all, "data-testid=\"filter-tile\"").ShouldBe(3, "All, Hair and Nails: one row of top-level categories");
        BookedNames(all).ShouldBe(["Consultation", "Blow-dry", "Ladies cut", "Ladies colour", "Gents cut", "Teen cut", "Manicure", "Pedicure", "Gel nails", "Nail art"], "category order, then subcategory order, then service order");
        all.ShouldNotContain("data-testid=\"service-category\"");

        var hair = await GetAsync(client, $"/book?category={_hair}");
        hair.ShouldContain($"aria-current=\"true\" data-testid=\"filter-tile\" data-key=\"{_hair}\">Hair<");
        hair.ShouldContain("<nav aria-label=\"Subcategories of Hair\" class=\"filter-pills\" data-testid=\"subfilter-tiles\" data-swap>", Case.Sensitive, "the second row swaps in place like the first (ADR 0103)");
        SubTiles(hair).ShouldBe(["All Hair", "Women", "Men"], "Kids has nothing bookable and Teens is switched off");
        hair.ShouldContain($"href=\"/book?category={_hair}\" class=\"filter-pill is-on\" aria-current=\"true\" data-testid=\"subfilter-tile\" data-key=\"all\">All Hair<");
        hair.ShouldContain($"href=\"/book?category={_women}\" class=\"filter-pill \" data-testid=\"subfilter-tile\" data-key=\"{_women}\">Women<");
        BookedNames(hair).ShouldBe(["Consultation", "Blow-dry", "Ladies cut", "Ladies colour", "Gents cut", "Teen cut"]);

        (await GetAsync(client, $"/book?category={_nails}")).ShouldNotContain("data-testid=\"subfilter-tiles\"", Case.Sensitive, "Nails has no subcategories");
    }

    [Fact]
    public async Task A_subcategory_address_narrows_the_list_and_marks_both_rows_and_the_search_keeps_it()
    {
        using var client = factory.ClientFor(HostA);

        var women = await GetAsync(client, $"/book?category={_women}");

        BookedNames(women).ShouldBe(["Ladies cut", "Ladies colour"]);
        women.ShouldContain($"aria-current=\"true\" data-testid=\"filter-tile\" data-key=\"{_hair}\">Hair<");
        women.ShouldContain($"aria-current=\"true\" data-testid=\"subfilter-tile\" data-key=\"{_women}\">Women<");
        women.ShouldContain($"href=\"/book?category={_hair}\" class=\"filter-pill \" data-testid=\"subfilter-tile\" data-key=\"all\">All Hair<");
        women.ShouldContain($"<input type=\"hidden\" name=\"category\" value=\"{_women}\" />", Case.Sensitive, "a search stays inside the subcategory");

        var searched = await GetAsync(client, $"/book?category={_women}&q=colour");
        BookedNames(searched).ShouldBe(["Ladies colour"]);
        searched.ShouldContain($"href=\"/book?category={_men}&q=colour\"", Case.Sensitive, "another pill keeps the search");
        searched.ShouldContain($"href=\"/book?category={_women}\" class=\"search-clear\"", Case.Sensitive, "clearing the search keeps the subcategory");

        // A subcategory the row does not offer chooses its parent; another salon's id chooses nothing.
        BookedNames(await GetAsync(client, $"/book?category={_teens}")).ShouldBe(["Consultation", "Blow-dry", "Ladies cut", "Ladies colour", "Gents cut", "Teen cut"]);
        (await GetAsync(client, $"/book?category={_polishCategory}")).ShouldContain("aria-current=\"true\" data-testid=\"filter-tile\" data-key=\"all\">All<");
    }

    [Fact]
    public async Task Pages_of_a_subcategory_keep_it()
    {
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            for (var i = 1; i <= 12; i++)
            {
                db.Services.Add(Service($"Women extra {i:00}", _women, 100 + i));
            }

            await db.SaveChangesAsync();
        }

        using var client = factory.ClientFor(HostA);

        var first = await GetAsync(client, $"/book?category={_women}");
        first.ShouldContain($"href=\"/book?category={_women}&page=2\" rel=\"next\"");
        var second = await GetAsync(client, $"/book?category={_women}&page=2");
        BookedNames(second).ShouldBe(["Women extra 11", "Women extra 12"]);
        second.ShouldContain($"aria-current=\"true\" data-testid=\"subfilter-tile\" data-key=\"{_women}\">Women<");
    }

    [Fact]
    public async Task Adding_another_service_keeps_the_second_row_in_its_mode()
    {
        using var host = factory.WithWebHostBuilder(b => b.UseSetting("Features:SeveralServices", "true"));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{HostA}") });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        var first = _services["Manicure"];

        var hair = await GetAsync(client, $"/book?add={first}&category={_hair}");

        hair.ShouldContain("data-testid=\"adding-title\"");
        hair.ShouldContain($"href=\"/book?category={_women}&add={first}\" class=\"filter-pill \" data-testid=\"subfilter-tile\"");
        var women = await GetAsync(client, $"/book?category={_women}&add={first}");
        women.ShouldContain("data-testid=\"adding-title\"");
        Count(women, "data-testid=\"book-service\"").ShouldBe(2);
        women.ShouldContain($"href=\"/book/{first}/staff?also={_services["Ladies cut"]}\" data-testid=\"book-service\"");
        women.ShouldContain($"href=\"/book/{first}/staff?also={_services["Ladies colour"]}\" data-testid=\"book-service\"", Case.Sensitive, "an added service is asked who with first (ADR 0104)");
        women.ShouldContain($"aria-current=\"true\" data-testid=\"subfilter-tile\" data-key=\"{_women}\">Women<");
        women.ShouldContain($"<input type=\"hidden\" name=\"add\" value=\"{first}\" />");
    }

    [Fact]
    public async Task The_price_list_file_writes_and_reads_a_subcategory_as_parent_and_name()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        var file = await client.GetAsync(new Uri("/admin/services/price-list.csv", UriKind.Relative));
        file.StatusCode.ShouldBe(HttpStatusCode.OK);
        var bytes = await file.Content.ReadAsByteArrayAsync();
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n");
        lines.Select(l => l.Split(',')[0] + "|" + l.Split(',').ElementAtOrDefault(1)).Take(12).ShouldBe(
        [
            "Category|Service",
            "Hair|Consultation",
            "Hair|Blow-dry",
            "Hair > Women|Ladies cut",
            "Hair > Women|Ladies colour",
            "Hair > Men|Gents cut",
            "Hair > Kids|Kids cut",
            "Hair > Teens|Teen cut",
            "Nails|Manicure",
            "Nails|Pedicure",
            "Nails|Gel nails",
            "Nails|Nail art",
        ]);

        // Read back as it is: nothing to do, and no heading added.
        var same = await GetAsync(client, (await UploadAsync(client, bytes)).Headers.Location!.OriginalString);
        (Figure(same, "count-new"), Figure(same, "count-changed"), Figure(same, "count-unchanged"), Figure(same, "count-left-out")).ShouldBe(("0", "0", "11", "0"));
        var countBefore = (await CategoriesAsync(_studio.Id)).Count;

        // New services under an existing subcategory, a new one under an existing parent, and a new parent with one.
        var csv = "Category,Service,Minutes,Price\n" +
                  "hair > women,Bridal hair,90,95\n" +
                  "Hair>Kids,Kids fringe,10,5\n" +
                  "Hair > Brides,Trial,60,40\n" +
                  "Brows > Tint,Brow tint,15,12\n" +
                  "Nails,Nail repair,15,8\n";
        var preview = (await UploadAsync(client, Encoding.UTF8.GetBytes(csv))).Headers.Location!.OriginalString;
        (await ConfirmAsync(client, preview)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var categories = await CategoriesAsync(_studio.Id);
        categories.Count.ShouldBe(countBefore + 3, "Brides, Brows and Tint");
        var brows = categories.Single(c => c.Name == "Brows");
        brows.ParentId.ShouldBeNull();
        var services = await ServicesAsync(_studio.Id);
        services.Single(s => s.Name == "Bridal hair").CategoryId.ShouldBe(_women);
        services.Single(s => s.Name == "Kids fringe").CategoryId.ShouldBe(_kids);
        services.Single(s => s.Name == "Trial").CategoryId.ShouldBe(categories.Single(c => c.Name == "Brides" && c.ParentId == _hair).Id);
        services.Single(s => s.Name == "Brow tint").CategoryId.ShouldBe(categories.Single(c => c.Name == "Tint" && c.ParentId == brows.Id).Id);
        services.Single(s => s.Name == "Nail repair").CategoryId.ShouldBe(_nails, "a plain heading is a top-level category as before");
    }

    private static List<string> RowNames(string html)
        => [.. RowNamePattern().Matches(html).Select(m => m.Groups["name"].Value)];

    private static List<string> Options(string html)
        => [.. Regex.Match(html, "<select[^>]*data-testid=\"category-select\"[^>]*>(?<options>.*?)</select>", RegexOptions.Singleline).Groups["options"].Value
            .Split("</option>", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(o => o.StartsWith("<option", StringComparison.Ordinal))
            .Select(o => o[(o.IndexOf('>', StringComparison.Ordinal) + 1)..])];

    private static List<string> SubTiles(string html)
        => [.. Regex.Matches(html, "data-testid=\"subfilter-tile\" data-key=\"[^\"]+\">(?<name>[^<]+)<").Select(m => m.Groups["name"].Value)];

    private static List<string> CardNames(string html)
        => [.. Regex.Matches(html, "data-testid=\"service-name\">(?<name>[^<]+)<").Select(m => m.Groups["name"].Value)];

    /// <summary>The services a visitor can tap, in the order of the page, by the address each row leads to.</summary>
    private List<string> BookedNames(string html)
    {
        var byId = _services.ToDictionary(p => p.Value, p => p.Key);
        return [.. Regex.Matches(html, "href=\"/book/(?<id>[0-9a-f-]{36})[^\"]*\" data-testid=\"book-service\"").Select(m => byId.GetValueOrDefault(Guid.Parse(m.Groups["id"].Value)) ?? ExtraName(m.Groups["id"].Value))];
    }

    private string ExtraName(string id)
    {
        using var scope = factory.CreateTenantScope(_studio.Id);
        return scope.ServiceProvider.GetRequiredService<SalonDbContext>().Services.AsNoTracking().Single(s => s.Id == Guid.Parse(id)).Name;
    }

    private static int Count(string html, string text) => Regex.Count(html, Regex.Escape(text));

    private static string Figure(string html, string testId)
    {
        var match = Regex.Match(html, $"data-testid=\"{testId}\"[^>]*>\\s*(?<value>\\d+)\\s*<");
        match.Success.ShouldBeTrue($"no {testId} in the page");
        return match.Groups["value"].Value;
    }

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    /// <summary>GETs a page for its anti-forgery token (the cookie half rides on the client) and POSTs the fields with it.</summary>
    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, Dictionary<string, string> fields, string tokenFrom = CategoriesPath)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await GetAsync(client, tokenFrom));
        return await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(fields));
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] content)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(IdentityTestClient.AntiForgeryToken(await GetAsync(client, ImportPath))), "__RequestVerificationToken");
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "File", "prices.csv");
        return await client.PostAsync(new Uri(ImportPath, UriKind.Relative), form);
    }

    private static async Task<HttpResponseMessage> ConfirmAsync(HttpClient client, string previewPath)
    {
        var token = IdentityTestClient.AntiForgeryToken(await GetAsync(client, previewPath));
        return await client.PostAsync(
            new Uri(previewPath + "/confirm", UriKind.Relative),
            new FormUrlEncodedContent([new KeyValuePair<string, string>("__RequestVerificationToken", token)]));
    }

    private Task<HttpClient> OwnerClientAsync(string host, Guid tenantId) => factory.SignedInClientAsync(host, tenantId, Role.Owner);

    private async Task<List<ServiceCategory>> CategoriesAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().ServiceCategories.AsNoTracking().ToListAsync();
    }

    private async Task<List<Service>> ServicesAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Services.AsNoTracking().ToListAsync();
    }

    private static Service Service(string name, Guid categoryId, int sortOrder)
        => new() { Name = name, Currency = "GBP", Duration = Duration.FromMinutes(30), Price = 20m, SortOrder = sortOrder, CategoryId = categoryId };

    /// <summary>The value of the rename input in each row, in document order.</summary>
    [GeneratedRegex("<input id=\"rename-[^\"]+\" name=\"Name\" type=\"text\" value=\"(?<name>[^\"]*)\"")]
    private static partial Regex RowNamePattern();
}