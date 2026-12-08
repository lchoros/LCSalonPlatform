using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Identity;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Staff;

/// <summary>
/// The role line and the bio on the staff edit form (ADR 0109): shown, saved trimmed with one kind of line break,
/// emptied to nothing, and refused next to their fields when too long or written as markup, in the salon's language.
/// </summary>
[Collection(SharedDatabase.Name)]
public class EditStaffProfileTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "salon-pl.localhost";

    private Tenant _studio = null!;
    private Tenant _polish = null!;
    private StaffMember _anna = null!;
    private StaffMember _kasia = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _polish = await factory.CreateTenantAsync("salon-pl", "pl-PL", "PLN", "Salon PL");
        _anna = new StaffMember { DisplayName = "Anna Kowalska", SortOrder = 1, Title = "Colourist", Bio = "Ten years of colour.\nBalayage." };
        await AddAsync(_studio.Id, _anna);
        _kasia = new StaffMember { DisplayName = "Kasia Nowak", SortOrder = 1 };
        await AddAsync(_polish.Id, _kasia);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task The_form_shows_the_role_line_and_the_bio()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        var html = WebUtility.HtmlDecode(await GetFormAsync(client, _anna.Id));

        html.ShouldContain("Role line on the team page");
        html.ShouldContain("value=\"Colourist\"");
        html.ShouldContain("maxlength=\"60\"");
        html.ShouldContain("About this person");
        // The tag helper writes a line break after the opening tag, which the browser drops.
        html.ShouldContain("Ten years of colour.\nBalayage.</textarea>");
        html.ShouldContain("maxlength=\"400\"");
    }

    [Fact]
    public async Task Both_are_saved_trimmed_and_emptied_to_nothing()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        (await PostAsync(client, _anna.Id, Fields("  Senior stylist ", "  Cuts and colour.\r\nWeekends too. "))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var saved = await StaffAsync(_studio.Id, _anna.Id);
        saved.Title.ShouldBe("Senior stylist");
        saved.Bio.ShouldBe("Cuts and colour.\nWeekends too.");

        (await PostAsync(client, _anna.Id, Fields("  ", "\r\n "))).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var emptied = await StaffAsync(_studio.Id, _anna.Id);
        emptied.Title.ShouldBeNull();
        emptied.Bio.ShouldBeNull();
    }

    [Fact]
    public async Task Four_hundred_characters_with_a_line_break_fit()
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);

        (await PostAsync(client, _anna.Id, Fields(new string('t', 60), new string('a', 398) + "\r\nb"))).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await StaffAsync(_studio.Id, _anna.Id)).Bio!.Length.ShouldBe(400);
    }

    [Theory]
    [InlineData("Title", "TOO_LONG", "The role line can have at most 60 characters.")]
    [InlineData("Title", "<b>Boss</b>", "Write plain text: tags such as <b> are not shown on the page.")]
    [InlineData("Bio", "TOO_LONG", "Use at most 400 characters.")]
    [InlineData("Bio", "Hello <script>alert(1)</script>", "Write plain text: tags such as <b> are not shown on the page.")]
    public async Task What_cannot_be_saved_is_named_and_nothing_changes(string field, string value, string message)
    {
        using var client = await factory.SignedInClientAsync(HostA, _studio.Id, Role.Owner);
        var fields = Fields("Stylist", "Hello");
        fields[field] = value == "TOO_LONG" ? (field == "Title" ? new string('t', 61) : new string('a', 399) + "\r\nb") : value;

        var response = await PostAsync(client, _anna.Id, fields);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()).ShouldContain(message);
        var unchanged = await StaffAsync(_studio.Id, _anna.Id);
        unchanged.Title.ShouldBe("Colourist");
        unchanged.Bio.ShouldBe("Ten years of colour.\nBalayage.");
    }

    [Fact]
    public async Task The_polish_salon_reads_it_in_polish()
    {
        using var client = await factory.SignedInClientAsync(HostB, _polish.Id, Role.Owner);

        var html = WebUtility.HtmlDecode(await GetFormAsync(client, _kasia.Id));
        html.ShouldContain("Rola na stronie zespołu");

        var refused = await PostAsync(client, _kasia.Id, new() { ["DisplayName"] = "Kasia Nowak", ["Colour"] = "#78716C", ["IsBookable"] = "true", ["IsActive"] = "true", ["Title"] = new string('t', 61) });
        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()).ShouldContain("Rola może mieć najwyżej 60 znaków.");
    }

    private static Dictionary<string, string> Fields(string title, string bio) => new()
    {
        ["DisplayName"] = "Anna Kowalska",
        ["Colour"] = "#BE185D",
        ["IsBookable"] = "true",
        ["IsActive"] = "true",
        ["Title"] = title,
        ["Bio"] = bio,
    };

    private async Task AddAsync(Guid tenantId, StaffMember person)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        db.StaffMembers.Add(person);
        await db.SaveChangesAsync();
    }

    private async Task<StaffMember> StaffAsync(Guid tenantId, Guid id)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<SalonDbContext>().StaffMembers.AsNoTracking().SingleAsync(s => s.Id == id);
    }

    private static async Task<string> GetFormAsync(HttpClient client, Guid id)
    {
        var response = await client.GetAsync(new Uri($"/admin/staff/{id}/edit", UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, Guid id, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(await GetFormAsync(client, id));
        return await client.PostAsync(new Uri($"/admin/staff/{id}/edit", UriKind.Relative), new FormUrlEncodedContent(fields));
    }
}