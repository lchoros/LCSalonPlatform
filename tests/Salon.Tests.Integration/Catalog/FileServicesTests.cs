using System.Net;
using System.Text.RegularExpressions;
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
/// Filing a category's services under its subcategories in one go (ADR 0110) over HTTP: the categories page links to
/// it only for a category that has subcategories; the page lists the whole family (the category's own services and
/// its subcategories', in use or not, in the list's order) with a picker per service, pre-set where the name says a
/// subcategory and badged "Suggested"; Save moves exactly the services whose answer changed and says how many; a
/// second Save changes nothing. Nothing of another salon, no place outside the family and no service outside it is
/// accepted; the gates are the categories page's (Catalog.Manage, sign-in, anti-forgery); Polish words for a Polish
/// salon.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class FileServicesTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";
    private const string CategoriesPath = "/admin/services/categories";

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private Guid _hair;
    private Guid _nails;
    private Guid _kids;
    private Guid _men;
    private Guid _women;
    private Guid _teens;
    private Guid _polishTop;
    private Guid _polishSub;
    private Guid _polishService;
    private readonly Dictionary<string, Guid> _services = new(StringComparer.Ordinal);

    private string FilePath => $"{CategoriesPath}/{_hair}/file";

    /// <summary>
    /// Studio 20: Hair with Kids, Men, Women and Teens (switched off). Under Hair itself: three services named like the
    /// pilot salon's price list, one naming two subcategories, one naming a longer word, and a Kids service out of use.
    /// Under Women: one service, and one whose name says Men (already filed, so never suggested elsewhere). Under
    /// Teens: one. Nails has no subcategories and one service. The Polish salon has Fryzjerstwo with Damskie under it
    /// and one service of its own under Fryzjerstwo.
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
            var kids = new ServiceCategory { Name = "Kids", SortOrder = 1, ParentId = hair.Id };
            var men = new ServiceCategory { Name = "Men", SortOrder = 2, ParentId = hair.Id };
            var women = new ServiceCategory { Name = "Women", SortOrder = 3, ParentId = hair.Id };
            var teens = new ServiceCategory { Name = "Teens", SortOrder = 4, ParentId = hair.Id, IsActive = false };
            db.ServiceCategories.AddRange(hair, nails, kids, men, women, teens);
            (_hair, _nails, _kids, _men, _women, _teens) = (hair.Id, nails.Id, kids.Id, men.Id, women.Id, teens.Id);

            var order = 0;
            foreach (var (name, category, active) in new[]
            {
                ("HAIR KIDS 21: Boy's Haircut", hair.Id, true),
                ("HAIR MEN 17: Haircut Scissors", hair.Id, true),
                ("HAIR WOMEN 01: Full Colour", hair.Id, true),
                ("Men and women consultation", hair.Id, true),
                ("Womenswear styling", hair.Id, true),
                ("HAIR KIDS 22: Girl's Haircut", hair.Id, false),
                ("Ladies colour", women.Id, true),
                ("HAIR MEN 30: Mislabelled", women.Id, true),
                ("Teen cut", teens.Id, true),
                ("Manicure", nails.Id, true),
            })
            {
                var service = Service(name, category, ++order);
                service.IsActive = active;
                db.Services.Add(service);
                _services[name] = service.Id;
            }

            await db.SaveChangesAsync();
        }

        await using (var scope = factory.CreateTenantScope(_polish.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var top = new ServiceCategory { Name = "Fryzjerstwo", SortOrder = 1 };
            var sub = new ServiceCategory { Name = "Damskie", SortOrder = 1, ParentId = top.Id };
            db.ServiceCategories.AddRange(top, sub);
            var service = Service("STRZYŻENIE DAMSKIE 1", top.Id, 1);
            service.Currency = "PLN";
            db.Services.Add(service);
            await db.SaveChangesAsync();
            (_polishTop, _polishSub, _polishService) = (top.Id, sub.Id, service.Id);
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_categories_page_links_to_filing_only_for_a_category_with_subcategories()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        var html = await GetAsync(client, CategoriesPath);

        Count(html, "data-testid=\"file-services-link\"").ShouldBe(1, "Hair has subcategories, Nails has none");
        html.ShouldContain($"href=\"{CategoriesPath}/{_hair}/file\"");
        html.ShouldNotContain($"href=\"{CategoriesPath}/{_nails}/file\"");
        html.ShouldNotContain($"href=\"{CategoriesPath}/{_women}/file\"");
        html.ShouldContain("File services under subcategories");
    }

    [Fact]
    public async Task The_page_lists_the_family_in_order_with_the_suggestions_pre_set_and_badged()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        var html = await GetAsync(client, FilePath);

        html.ShouldContain("File the services of Hair");
        Rows(html).Select(r => r.Name).ShouldBe(
        [
            "HAIR KIDS 21: Boy's Haircut",
            "HAIR MEN 17: Haircut Scissors",
            "HAIR WOMEN 01: Full Colour",
            "Men and women consultation",
            "Womenswear styling",
            "HAIR KIDS 22: Girl's Haircut",
            "Ladies colour",
            "HAIR MEN 30: Mislabelled",
            "Teen cut",
        ], "Hair's own services, then each subcategory's in its order; Nails is not part of the family");

        var chosen = Rows(html).ToDictionary(r => r.Name, r => r.Chosen);
        chosen["HAIR KIDS 21: Boy's Haircut"].ShouldBe(_kids);
        chosen["HAIR MEN 17: Haircut Scissors"].ShouldBe(_men);
        chosen["HAIR WOMEN 01: Full Colour"].ShouldBe(_women, "Men is not found inside Women");
        chosen["Men and women consultation"].ShouldBe(_hair, "two subcategories named: no suggestion");
        chosen["Womenswear styling"].ShouldBe(_hair, "a longer word is not Women");
        chosen["HAIR KIDS 22: Girl's Haircut"].ShouldBe(_kids, "a service out of use is filed too");
        chosen["Ladies colour"].ShouldBe(_women);
        chosen["HAIR MEN 30: Mislabelled"].ShouldBe(_women, "a service already in a subcategory is never suggested elsewhere");
        chosen["Teen cut"].ShouldBe(_teens);

        Rows(html).Where(r => r.Suggested).Select(r => r.Name).ShouldBe(
            ["HAIR KIDS 21: Boy's Haircut", "HAIR MEN 17: Haircut Scissors", "HAIR WOMEN 01: Full Colour", "HAIR KIDS 22: Girl's Haircut"]);
        Count(html, "data-testid=\"badge-suggested\"").ShouldBe(4);
        Count(html, "data-testid=\"badge-not-in-use\"").ShouldBe(1);

        Options(html, _services["Ladies colour"]).ShouldBe(["Hair", "Kids", "Men", "Women", "Teens (inactive)"], "a subcategory switched off is offered, marked");
        html.ShouldContain($"<label for=\"file-{_services["Ladies colour"]}\"", Case.Sensitive, "each picker is named by its service");
        html.ShouldContain("name=\"__RequestVerificationToken\"");
        html.ShouldNotContain("STRZYŻENIE");
    }

    [Fact]
    public async Task Save_moves_exactly_the_changed_services_and_a_second_save_changes_nothing()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);
        var before = await ServicesAsync(_studio.Id);

        var response = await PostAsync(client, FilePath, AnswersAsShown(await GetAsync(client, FilePath)));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(CategoriesPath);
        (await GetAsync(client, CategoriesPath)).ShouldContain("4 services filed.");
        var after = (await ServicesAsync(_studio.Id)).ToDictionary(s => s.Name);
        after["HAIR KIDS 21: Boy's Haircut"].CategoryId.ShouldBe(_kids);
        after["HAIR MEN 17: Haircut Scissors"].CategoryId.ShouldBe(_men);
        after["HAIR WOMEN 01: Full Colour"].CategoryId.ShouldBe(_women);
        after["HAIR KIDS 22: Girl's Haircut"].CategoryId.ShouldBe(_kids);
        after["HAIR KIDS 22: Girl's Haircut"].IsActive.ShouldBeFalse("only the category changes");
        after["Men and women consultation"].CategoryId.ShouldBe(_hair);
        after["HAIR MEN 30: Mislabelled"].CategoryId.ShouldBe(_women);
        after["Manicure"].CategoryId.ShouldBe(_nails);
        foreach (var service in before)
        {
            var now = after[service.Name];
            (now.Name, now.Price, now.Duration, now.SortOrder, now.IsActive).ShouldBe((service.Name, service.Price, service.Duration, service.SortOrder, service.IsActive));
        }

        var again = await GetAsync(client, FilePath);
        Count(again, "data-testid=\"badge-suggested\"").ShouldBe(0, "nothing is left to suggest");
        var second = await PostAsync(client, FilePath, AnswersAsShown(again));
        second.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, CategoriesPath)).ShouldContain("Nothing changed.");
        (await ServicesAsync(_studio.Id)).ToDictionary(s => s.Id, s => s.CategoryId).ShouldBe(after.Values.ToDictionary(s => s.Id, s => s.CategoryId));
    }

    [Fact]
    public async Task The_owner_may_overrule_a_suggestion_and_move_a_service_back_up_or_across()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);
        var answers = AnswersAsShown(await GetAsync(client, FilePath));
        SetAnswer(answers, _services["HAIR KIDS 21: Boy's Haircut"], _hair);
        SetAnswer(answers, _services["HAIR MEN 17: Haircut Scissors"], _hair);
        SetAnswer(answers, _services["HAIR WOMEN 01: Full Colour"], _hair);
        SetAnswer(answers, _services["HAIR KIDS 22: Girl's Haircut"], _hair);
        SetAnswer(answers, _services["Ladies colour"], _hair);
        SetAnswer(answers, _services["Teen cut"], _men);

        var response = await PostAsync(client, FilePath, answers);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, CategoriesPath)).ShouldContain("2 services filed.");
        var after = (await ServicesAsync(_studio.Id)).ToDictionary(s => s.Name, s => s.CategoryId);
        after["HAIR KIDS 21: Boy's Haircut"].ShouldBe(_hair, "the owner said no to the suggestion");
        after["Ladies colour"].ShouldBe(_hair);
        after["Teen cut"].ShouldBe(_men);
    }

    [Fact]
    public async Task One_service_filed_says_one_service()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);
        var answers = AnswersAsShown(await GetAsync(client, FilePath));
        foreach (var name in new[] { "HAIR MEN 17: Haircut Scissors", "HAIR WOMEN 01: Full Colour", "HAIR KIDS 22: Girl's Haircut" })
        {
            SetAnswer(answers, _services[name], _hair);
        }

        (await PostAsync(client, FilePath, answers)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await GetAsync(client, CategoriesPath)).ShouldContain("1 service filed.");
    }

    [Fact]
    public async Task A_place_outside_the_family_is_refused_and_nothing_moves()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        foreach (var elsewhere in new[] { _nails, _polishSub, Guid.NewGuid() })
        {
            var answers = AnswersAsShown(await GetAsync(client, FilePath));
            SetAnswer(answers, _services["Men and women consultation"], elsewhere);

            var response = await PostAsync(client, FilePath, answers);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            html.ShouldContain("Each service can only go under this category or one of its subcategories. Nothing was moved.");
            html.ShouldContain("data-testid=\"filing-error\"");
        }

        (await ServicesAsync(_studio.Id)).Single(s => s.Name == "Men and women consultation").CategoryId.ShouldBe(_hair);
        (await ServicesAsync(_studio.Id)).Single(s => s.Name == "HAIR KIDS 21: Boy's Haircut").CategoryId.ShouldBe(_hair, "the whole save is refused, not just the bad line");
    }

    [Fact]
    public async Task A_service_outside_the_family_or_of_another_salon_is_refused_and_not_moved()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);

        foreach (var stranger in new[] { _services["Manicure"], _polishService, Guid.NewGuid() })
        {
            var answers = AnswersAsShown(await GetAsync(client, FilePath));
            var index = answers.Count / 2;
            answers.Add(new($"Answers[{index}].ServiceId", stranger.ToString()));
            answers.Add(new($"Answers[{index}].CategoryId", _women.ToString()));

            var response = await PostAsync(client, FilePath, answers);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()).ShouldContain("The list has changed since the page was opened. Nothing was moved; check it and save again.");
        }

        (await ServicesAsync(_studio.Id)).Single(s => s.Name == "Manicure").CategoryId.ShouldBe(_nails);
        (await ServicesAsync(_studio.Id)).Single(s => s.Name == "HAIR KIDS 21: Boy's Haircut").CategoryId.ShouldBe(_hair);
        (await ServicesAsync(_polish.Id)).Single().CategoryId.ShouldBe(_polishTop);
    }

    [Fact]
    public async Task Another_salons_category_a_subcategory_a_category_without_subcategories_or_an_unknown_id_is_not_found()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);
        var token = IdentityTestClient.AntiForgeryToken(await GetAsync(client, FilePath));

        foreach (var id in new[] { _polishTop, _women, _nails, Guid.NewGuid() })
        {
            var path = $"{CategoriesPath}/{id}/file";
            (await client.GetAsync(new Uri(path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
            var post = await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", token),
                new("Answers[0].ServiceId", _polishService.ToString()),
                new("Answers[0].CategoryId", _polishSub.ToString()),
            ]));
            post.StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
        }

        (await ServicesAsync(_polish.Id)).Single().CategoryId.ShouldBe(_polishTop);
    }

    [Fact]
    public async Task A_post_without_the_anti_forgery_token_is_refused()
    {
        using var client = await OwnerClientAsync(HostA, _studio.Id);
        var answers = AnswersAsShown(await GetAsync(client, FilePath));

        var response = await client.PostAsync(new Uri(FilePath, UriKind.Relative), new FormUrlEncodedContent(answers));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ServicesAsync(_studio.Id)).Single(s => s.Name == "HAIR KIDS 21: Boy's Haircut").CategoryId.ShouldBe(_hair);
    }

    [Fact]
    public async Task A_receptionist_is_denied_a_manager_may_file_and_an_anonymous_visitor_is_asked_to_sign_in()
    {
        using var receptionist = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Receptionist);
        using var manager = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Manager);
        using var anonymous = factory.ClientFor(HostA);

        var denied = await receptionist.GetAsync(new Uri(FilePath, UriKind.Relative));
        denied.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        denied.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/denied");

        (await manager.GetAsync(new Uri(FilePath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.OK);

        var login = await anonymous.GetAsync(new Uri(FilePath, UriKind.Relative));
        login.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        login.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/login");
    }

    [Fact]
    public async Task A_Polish_salon_files_its_services_in_Polish()
    {
        using var client = await OwnerClientAsync(HostB, _polish.Id);
        var path = $"{CategoriesPath}/{_polishTop}/file";

        var categories = await GetAsync(client, CategoriesPath);
        categories.ShouldContain("Przypisz usługi do podkategorii");
        var html = await GetAsync(client, path);
        html.ShouldContain("<html lang=\"pl-PL\"");
        html.ShouldContain("Usługi kategorii Fryzjerstwo");
        html.ShouldContain("data-testid=\"badge-suggested\">Propozycja<");
        html.ShouldContain(">Zapisz<");
        Rows(html).ShouldHaveSingleItem().Chosen.ShouldBe(_polishSub, "the name says Damskie");

        var response = await PostAsync(client, path, AnswersAsShown(html));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, CategoriesPath)).ShouldContain("Przypisano usługi: 1.");
        (await ServicesAsync(_polish.Id)).Single().CategoryId.ShouldBe(_polishSub);
        (await PostAsync(client, path, AnswersAsShown(await GetAsync(client, path)))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await GetAsync(client, CategoriesPath)).ShouldContain("Nic się nie zmieniło.");
    }

    /// <summary>The rows of the page in order: the service's name (its label), the place its picker has chosen, and whether that is a suggestion.</summary>
    private static List<(Guid Id, string Name, Guid Chosen, bool Suggested)> Rows(string html)
        => [.. RowPattern().Matches(html).Select(m =>
        {
            var body = m.Groups["body"].Value;
            var chosen = Regex.Match(body, "<option value=\"(?<id>[0-9a-f-]{36})\" selected=\"selected\"");
            chosen.Success.ShouldBeTrue($"no option is chosen for {m.Groups["id"].Value}");
            var name = Regex.Match(body, "<label for=\"file-[^\"]+\"[^>]*>(?<name>[^<]+)</label>");
            return (Guid.Parse(m.Groups["id"].Value), name.Groups["name"].Value.Trim(), Guid.Parse(chosen.Groups["id"].Value), m.Groups["suggested"].Value == "true");
        })];

    private static List<string> Options(string html, Guid serviceId)
        => [.. Regex.Matches(
                Regex.Match(html, $"<select[^>]*id=\"file-{serviceId}\"[^>]*>(?<options>.*?)</select>", RegexOptions.Singleline).Groups["options"].Value,
                "<option[^>]*>(?<label>[^<]+)</option>")
            .Select(m => m.Groups["label"].Value.Trim())];

    /// <summary>What the form would post untouched: each row's service id and the place its picker shows.</summary>
    private static List<KeyValuePair<string, string>> AnswersAsShown(string html)
    {
        var answers = new List<KeyValuePair<string, string>>();
        foreach (var (row, index) in Rows(html).Select((r, i) => (r, i)))
        {
            Regex.IsMatch(html, $"<input[^>]*name=\"Answers\\[{index}\\].ServiceId\"[^>]*value=\"{row.Id}\"").ShouldBeTrue($"row {index} posts its service id");
            html.ShouldContain($"name=\"Answers[{index}].CategoryId\"");
            answers.Add(new($"Answers[{index}].ServiceId", row.Id.ToString()));
            answers.Add(new($"Answers[{index}].CategoryId", row.Chosen.ToString()));
        }

        return answers;
    }

    private static void SetAnswer(List<KeyValuePair<string, string>> answers, Guid serviceId, Guid categoryId)
    {
        var at = answers.FindIndex(a => a.Value == serviceId.ToString());
        at.ShouldBeGreaterThanOrEqualTo(0);
        answers[at + 1] = new(answers[at + 1].Key, categoryId.ToString());
    }

    private static int Count(string html, string text) => Regex.Count(html, Regex.Escape(text));

    private static async Task<string> GetAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    /// <summary>GETs the filing page for its anti-forgery token (the cookie half rides on the client) and POSTs the answers with it.</summary>
    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, List<KeyValuePair<string, string>> answers)
    {
        var token = IdentityTestClient.AntiForgeryToken(await GetAsync(client, path));
        return await client.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent([.. answers, new("__RequestVerificationToken", token)]));
    }

    private Task<HttpClient> OwnerClientAsync(string host, Guid tenantId) => factory.SignedInClientAsync(host, tenantId, Role.Owner);

    private async Task<List<Service>> ServicesAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Services.AsNoTracking().ToListAsync();
    }

    private static Service Service(string name, Guid categoryId, int sortOrder)
        => new() { Name = name, Currency = "GBP", Duration = Duration.FromMinutes(30), Price = 20m, SortOrder = sortOrder, CategoryId = categoryId };

    [GeneratedRegex("data-testid=\"filing-row\" data-service=\"(?<id>[0-9a-f-]{36})\" data-suggested=\"(?<suggested>true|false)\"(?<body>.*?)</li>", RegexOptions.Singleline)]
    private static partial Regex RowPattern();
}