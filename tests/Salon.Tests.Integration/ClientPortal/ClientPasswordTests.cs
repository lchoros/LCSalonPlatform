using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Booking;
using Salon.Core.Clients;
using Salon.Core.Messaging;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.ClientPortal;
using Salon.Services.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.ClientPortal;

/// <summary>
/// Clients sign in with an email address and a password (ADR 0159). A code proves the address once, when the password is
/// chosen; after that the pair is enough. No page tells who is a client here, a password never outlives the address it
/// was chosen for, and an address alone never opens the card of a number.
/// </summary>
[Collection(SharedDatabase.Name)]
public partial class ClientPasswordTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string HostA = "studio-20.localhost";
    private const string HostB = "warsaw.localhost";
    private const string SignInPath = "/my-bookings/password";
    private const string AccountPath = "/my-bookings/account";
    private const string ForgotPath = "/my-bookings/forgot-password";
    private const string ChoosePath = "/my-bookings/account/password";
    private const string VisitsPath = "/my-bookings";
    private const string ClientCookie = "salon.client";
    private const string Olivia = "olivia@example.com";
    private const string OliviaPhone = "+447700900111";
    private const string Password = "Correct-horse-9";
    private const string NewPassword = "Even-better-10";
    private const string Wrong = "This email address and password don't match.";

    private Tenant _studio = null!;
    private Tenant _warsaw = null!;
    private WebApplicationFactory<Program> _host = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _studio = await factory.CreateTenantAsync("studio-20", name: "Studio 20");
        _warsaw = await factory.CreateTenantAsync("warsaw", name: "Warsaw");
        _host = HostWith(new() { ["Features:ClientPasswords"] = "true", ["Features:TextCodes"] = "false" });
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Theory]
    [InlineData("false", "false")]
    [InlineData("true", "true")]
    public async Task Without_the_flag_or_with_codes_by_text_the_pages_do_not_exist_and_nothing_changes(string passwords, string textCodes)
    {
        await using var host = HostWith(new() { ["Features:ClientPasswords"] = passwords, ["Features:TextCodes"] = textCodes });
        using var browser = Browser(host);

        foreach (var path in new[] { SignInPath, AccountPath, ForgotPath, ChoosePath, $"{AccountPath}/{Guid.NewGuid()}", $"{AccountPath}/mobile/{Guid.NewGuid()}" })
        {
            (await browser.GetAsync(new Uri(path, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
        }

        (await browser.PostAsync(new Uri(SignInPath, UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await browser.GetAsync(new Uri(VisitsPath, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe("/my-bookings/link");
    }

    [Fact]
    public async Task Somebody_new_makes_an_account_and_the_password_opens_it_on_another_device_without_a_code()
    {
        using var browser = Browser();
        var form = await ProveAsync(browser, " Olivia@Example.com ");
        form.ShouldContain($"value=\"{Olivia}\"");
        form.ShouldContain("name=\"FirstName\"");
        form.ShouldContain("name=\"Phone\"");

        var saved = await PostAsync(browser, ChoosePath, form, NewClient());

        saved.Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        var page = await GetAsync(browser, VisitsPath);
        page.ShouldContain("Your password is saved.");
        var card = (await CardsAsync()).ShouldHaveSingleItem();
        (card.FirstName, card.LastName, card.Phone, card.PhoneUnproven, card.Email).ShouldBe(("Olivia", "Brown", OliviaPhone, true, Olivia));
        var login = (await LoginsAsync()).ShouldHaveSingleItem();
        login.ClientId.ShouldBe(card.Id);
        login.PasswordHash.ShouldNotContain(Password);
        login.ToString().ShouldNotContain(login.PasswordHash);
        Sms().ShouldBeEmpty();
        Emails().Count.ShouldBe(1);

        using var another = Browser();
        var signedIn = await SignInAsync(another, "OLIVIA@example.com", Password);
        signedIn.Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        (await GetAsync(another, VisitsPath)).ShouldContain("data-testid=\"portal-sign-out\"");
        Emails().Count.ShouldBe(1, "the code is asked once, not at every sign-in");
    }

    [Fact]
    public async Task A_client_the_salon_knows_only_chooses_a_password_for_their_own_card()
    {
        var cardId = await CardAsync("Olivia", OliviaPhone, Olivia);
        using var browser = Browser();

        var form = await ProveAsync(browser, Olivia);

        form.ShouldContain("This is the account of Olivia Brown.");
        form.ShouldNotContain("name=\"FirstName\"");
        form.ShouldNotContain("name=\"Phone\"");
        (await PostAsync(browser, ChoosePath, form, new() { ["Password"] = Password })).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        (await LoginsAsync()).ShouldHaveSingleItem().ClientId.ShouldBe(cardId);
        (await CardsAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Before_the_code_a_known_and_an_unknown_address_get_the_same_answers()
    {
        await WithPasswordAsync();
        foreach (var path in new[] { AccountPath, ForgotPath })
        {
            using var known = Browser();
            using var unknown = Browser();
            var first = await GetAsync(known, await AskAsync(known, Olivia, path));
            var second = await GetAsync(unknown, await AskAsync(unknown, "o.nobody@example.com", path));

            Neutral(first).ShouldBe(Neutral(second), path);
            first.ShouldNotContain("Olivia");
        }

        Emails().Count(m => m.To == "o.nobody@example.com").ShouldBe(2, "a code goes to either");
    }

    [Fact]
    public async Task A_wrong_address_a_wrong_password_and_a_locked_password_get_the_same_answer()
    {
        await WithPasswordAsync();
        await CardAsync("Emma", "+447700900222", "emma@example.com");
        using var browser = Browser();

        var wrongPassword = await RefusedAsync(browser, Olivia, "not-the-password");
        Neutral(await RefusedAsync(browser, "nobody@example.com", "not-the-password")).ShouldBe(Neutral(wrongPassword));
        Neutral(await RefusedAsync(browser, "emma@example.com", "not-the-password")).ShouldBe(Neutral(wrongPassword), "a card without a password");
        for (var i = 0; i < 4; i++)
        {
            await RefusedAsync(browser, Olivia, "not-the-password");
        }

        (await LoginsAsync()).Single().LockedOutUntil.ShouldNotBeNull();
        Neutral(await RefusedAsync(browser, Olivia, Password)).ShouldBe(Neutral(wrongPassword), "locked, and it does not say so");
        Cookies(await SignInAsync(browser, Olivia, Password), ClientCookie).ShouldBeEmpty();
    }

    [Fact]
    public async Task Five_wrong_tries_lock_the_password_for_a_quarter_of_an_hour_and_a_right_one_clears_the_count()
    {
        await WithPasswordAsync();
        using var browser = Browser();
        for (var i = 0; i < 4; i++)
        {
            await RefusedAsync(browser, Olivia, "not-the-password");
        }

        (await SignInAsync(browser, Olivia, Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "four are not five");
        (await LoginsAsync()).Single().FailedCount.ShouldBe(0);

        using var other = Browser();
        for (var i = 0; i < 5; i++)
        {
            await RefusedAsync(other, Olivia, "not-the-password");
        }

        var until = (await LoginsAsync()).Single().LockedOutUntil.ShouldNotBeNull();
        (until - SystemClock.Instance.GetCurrentInstant()).TotalMinutes.ShouldBeInRange(14, 15);
        await RefusedAsync(other, Olivia, Password);

        await InScopeAsync(db => db.ClientLogins.ExecuteUpdateAsync(s => s.SetProperty(l => l.LockedOutUntil, SystemClock.Instance.GetCurrentInstant() - Duration.FromSeconds(1))));
        (await SignInAsync(other, Olivia, Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await LoginsAsync()).Single().LockedOutUntil.ShouldBeNull();
    }

    [Fact]
    public async Task Guesses_sent_at_the_same_moment_are_all_counted()
    {
        await WithPasswordAsync();
        var browsers = Enumerable.Range(0, 5).Select(_ => Browser()).ToList();
        var pages = await Task.WhenAll(browsers.Select(b => GetAsync(b, SignInPath)));

        await Task.WhenAll(browsers.Select((b, i) => PostAsync(b, SignInPath, pages[i], new() { ["Email"] = Olivia, ["Password"] = "guess-number-" + i })));

        (await LoginsAsync()).Single().LockedOutUntil.ShouldNotBeNull();
        browsers.ForEach(b => b.Dispose());
    }

    [Fact]
    public async Task Forgot_password_signs_every_other_device_out_stops_the_links_and_lifts_the_lock_but_this_device_stays_in()
    {
        var cardId = await WithPasswordAsync();
        using var old = Browser();
        await SignInAsync(old, Olivia, Password, stay: true);
        string link;
        await using (var scope = factory.CreateTenantScope(_studio.Id))
        {
            link = new Uri((await scope.ServiceProvider.GetRequiredService<IClientAccessLinkService>().IssueForMessageAsync(cardId, MessageChannel.Email)).ShouldNotBeNull()).AbsolutePath;
        }

        using var guesser = Browser();
        for (var i = 0; i < 5; i++)
        {
            await RefusedAsync(guesser, Olivia, "not-the-password");
        }

        using var browser = Browser();
        var form = await ProveAsync(browser, Olivia, ForgotPath);
        (await PostAsync(browser, ChoosePath, form, new() { ["Password"] = NewPassword })).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await browser.GetAsync(new Uri(VisitsPath, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.OK, "this device is in");
        (await old.GetAsync(new Uri(VisitsPath, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(SignInPath, "the others are out");
        using var byLink = Browser();
        Cookies(await byLink.GetAsync(new Uri(link, UriKind.Relative)), ClientCookie).ShouldBeEmpty("a link from before opens nothing");
        await RefusedAsync(old, Olivia, Password);
        (await SignInAsync(old, Olivia, NewPassword)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "the lock is lifted");
        (await LoginsAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_emails_speak_of_an_account_and_a_changed_password_is_told_to_its_owner()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        using var browser = Browser();
        await PostAsync(browser, ChoosePath, await ProveAsync(browser, Olivia), new() { ["Password"] = Password });

        // The first password is no change: only the code went out, and it says what it is for.
        var code = Emails().ShouldHaveSingleItem();
        code.Subject.ShouldBe("Your code for Studio 20");
        code.TextBody!.ShouldContain("confirm your email address");
        code.TextBody!.ShouldNotContain("booking code");

        using var other = Browser();
        (await PostAsync(other, ChoosePath, await ProveAsync(other, Olivia, ForgotPath), new() { ["Password"] = NewPassword })).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        Emails().Count.ShouldBe(3);
        var told = Emails()[^1];
        told.To.ShouldBe(Olivia);
        told.Subject.ShouldBe("Your password at Studio 20 was changed");
        told.TextBody!.ShouldContain("Hi Olivia");
        told.TextBody!.ShouldContain("If it wasn't you");
        told.TextBody!.ShouldNotContain(NewPassword);
        told.TextBody!.ShouldNotContain("http", Case.Insensitive, "a link in an email like this is what a thief would copy");
    }

    [Fact]
    public async Task A_password_is_changed_even_when_the_email_about_it_cannot_be_sent()
    {
        await WithPasswordAsync();
        using var browser = Browser();
        var form = await ProveAsync(browser, Olivia, ForgotPath);
        _host.Services.GetRequiredService<RecordingEmailSender>().Fail = true;
        try
        {
            (await PostAsync(browser, ChoosePath, form, new() { ["Password"] = NewPassword })).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }
        finally
        {
            _host.Services.GetRequiredService<RecordingEmailSender>().Fail = false;
        }

        using var again = Browser();
        (await SignInAsync(again, Olivia, NewPassword)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task A_code_sets_one_password_only_and_every_other_proof_of_the_address_is_spent_with_it()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        using var thief = Browser();
        var theirs = await ProveAsync(thief, Olivia);
        using var browser = Browser();
        var form = await ProveAsync(browser, Olivia);
        var proof = Cookies(await VerifyLastAsync(browser), "salon.account");
        proof.ShouldBeEmpty("a code that was used gives no second proof");
        await PostAsync(browser, ChoosePath, form, new() { ["Password"] = Password });

        var again = await PostAsync(thief, ChoosePath, theirs, new() { ["Password"] = NewPassword });

        again.Headers.Location!.OriginalString.ShouldBe(AccountPath);
        (await browser.GetAsync(new Uri(ChoosePath, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(AccountPath);
        await RefusedAsync(thief, Olivia, NewPassword);
    }

    [Fact]
    public async Task The_password_page_needs_a_proof_that_is_fresh_whole_and_from_this_salon()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        using var browser = Browser();
        (await browser.GetAsync(new Uri(ChoosePath, UriKind.Relative))).Headers.Location!.OriginalString.ShouldBe(AccountPath);

        var form = await ProveAsync(browser, Olivia);
        var proof = _lastProof.ShouldNotBeNull();
        proof.ShouldContain("path=/my-bookings");
        proof.ShouldContain("httponly");
        var value = proof.Split(';')[0];
        (await WithCookieAsync(HostA, value)).StatusCode.ShouldBe(HttpStatusCode.OK, "the test sends it as the browser does");
        (await WithCookieAsync(HostA, value[..^4] + "AAAA")).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await WithCookieAsync(HostB, value)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "another salon");

        await InScopeAsync(db => db.PhoneVerifications.ExecuteUpdateAsync(s => s.SetProperty(v => v.VerifiedAt, SystemClock.Instance.GetCurrentInstant() - Duration.FromMinutes(31))));
        (await PostAsync(browser, ChoosePath, form, new() { ["Password"] = Password })).Headers.Location!.OriginalString.ShouldBe(AccountPath);
        (await LoginsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_code_made_for_a_booking_opens_no_account()
    {
        using var browser = Browser();
        var codePage = await AskAsync(browser, Olivia);
        await InScopeAsync(db => db.PhoneVerifications.ExecuteUpdateAsync(s => s.SetProperty(v => v.Purpose, PhoneVerificationPurpose.ClientPortal)));

        (await browser.GetAsync(new Uri(codePage, UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_mobile_on_another_card_is_proven_by_text_and_then_that_card_gets_the_password()
    {
        var known = await CardAsync("Olivia", OliviaPhone, null);
        using var browser = Browser();
        var form = await ProveAsync(browser, Olivia);

        var asked = await PostAsync(browser, ChoosePath, form, NewClient());

        var codePath = asked.Headers.Location!.OriginalString;
        codePath.ShouldStartWith("/my-bookings/account/mobile/");
        (await LoginsAsync()).ShouldBeEmpty("the address alone never opens the card of a number");
        Cookies(asked, ClientCookie).ShouldBeEmpty();
        // Skipping the text leads nowhere: the page still asks for the number.
        (await GetAsync(browser, ChoosePath)).ShouldContain("name=\"Phone\"");

        var codePage = await GetAsync(browser, codePath);
        codePage.ShouldNotContain(OliviaPhone);
        var text = Sms().ShouldHaveSingleItem();
        text.ToE164.ShouldBe(OliviaPhone);
        await PostAsync(browser, codePath, codePage, new() { ["Code"] = SixDigits().Match(text.Body).Value });
        var last = await GetAsync(browser, ChoosePath);
        last.ShouldNotContain("name=\"Phone\"");
        last.ShouldNotContain("name=\"FirstName\"");
        (await PostAsync(browser, ChoosePath, last, new() { ["Password"] = Password })).Headers.Location!.OriginalString.ShouldBe(VisitsPath);

        var card = (await CardsAsync()).ShouldHaveSingleItem();
        (card.Id, card.Email).ShouldBe((known, Olivia));
        (await SignInAsync(Browser(), Olivia, Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task A_texted_code_counts_only_with_the_address_it_was_asked_for_with()
    {
        await CardAsync("Olivia", OliviaPhone, null);
        using var owner = Browser();
        var asked = await PostAsync(owner, ChoosePath, await ProveAsync(owner, Olivia), NewClient());
        var codePath = asked.Headers.Location!.OriginalString;

        // Somebody else, with their own address proven, enters the code of that text.
        using var other = Browser();
        await ProveAsync(other, "mallory@example.com");
        await PostAsync(other, codePath, await GetAsync(other, codePath), new() { ["Code"] = SixDigits().Match(Sms().Single().Body).Value });

        (await GetAsync(other, ChoosePath)).ShouldContain("name=\"Phone\"", Case.Sensitive, "it proves nothing for this address");
    }

    [Fact]
    public async Task A_number_on_a_card_with_another_address_is_for_the_salon_to_put_right()
    {
        await CardAsync("Olivia", OliviaPhone, "olivia.work@example.com");
        using var browser = Browser();

        var refused = await PostAsync(browser, ChoosePath, await ProveNumberAsync(browser, await ProveAsync(browser, Olivia)), new() { ["Password"] = Password });

        WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()).ShouldContain("data-testid=\"account-refused\"");
        (await LoginsAsync()).ShouldBeEmpty();
        (await CardsAsync()).ShouldHaveSingleItem().Email.ShouldBe("olivia.work@example.com");
    }

    [Fact]
    public async Task A_number_somebody_else_typed_by_mistake_goes_to_the_person_who_proves_it()
    {
        var stranger = await CardAsync("Emma", OliviaPhone, "emma@example.com", unproven: true);
        var mine = await CardAsync("Olivia", null, Olivia);
        using var browser = Browser();
        var form = await ProveAsync(browser, Olivia);
        form.ShouldNotContain("name=\"FirstName\"", Case.Sensitive, "the card has a name");

        var saved = await PostAsync(browser, ChoosePath, await ProveNumberAsync(browser, form), new() { ["Password"] = Password });

        saved.Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        var cards = (await CardsAsync()).ToDictionary(c => c.Id);
        (cards[stranger].Phone, cards[mine].Phone, cards[mine].PhoneUnproven).ShouldBe(((string?)null, OliviaPhone, false));
        (await LoginsAsync()).ShouldHaveSingleItem().ClientId.ShouldBe(mine);
    }

    [Fact]
    public async Task A_card_without_a_mobile_is_asked_for_one_because_it_cannot_be_signed_in_without()
    {
        var cardId = await CardAsync("Olivia", null, Olivia);
        using var browser = Browser();
        var form = await ProveAsync(browser, Olivia);
        form.ShouldContain("name=\"Phone\"");

        var without = await PostAsync(browser, ChoosePath, form, new() { ["Password"] = Password });
        WebUtility.HtmlDecode(await without.Content.ReadAsStringAsync()).ShouldContain("Enter your mobile number.");

        await PostAsync(browser, ChoosePath, form, new() { ["Password"] = Password, ["Phone"] = "07700 900111" });
        (await GetAsync(browser, VisitsPath)).ShouldContain("data-testid=\"portal-sign-out\"");
        var card = (await CardsAsync()).ShouldHaveSingleItem();
        (card.Id, card.Phone, card.PhoneUnproven).ShouldBe((cardId, OliviaPhone, true));

        // The salon takes the number off again: the password is right, and the way to add one is shown.
        await UpdateAsync(cardId, null, Olivia);
        using var later = Browser();
        var signIn = await SignInAsync(later, Olivia, Password);
        signIn.Headers.Location!.OriginalString.ShouldBe(AccountPath);
        Cookies(signIn, ClientCookie).ShouldBeEmpty();
        (await GetAsync(later, AccountPath)).ShouldContain("We need your mobile number to sign you in.");
    }

    [Fact]
    public async Task When_the_salon_changes_the_address_the_old_password_stops_for_the_old_and_the_new_address()
    {
        var cardId = await WithPasswordAsync();

        await UpdateAsync(cardId, "+447700900333", Olivia);
        (await LoginsAsync()).Count.ShouldBe(1, "a new number leaves the password alone");
        await UpdateAsync(cardId, "+447700900333", "olivia.new@example.com");

        (await LoginsAsync()).ShouldBeEmpty();
        using var browser = Browser();
        await RefusedAsync(browser, Olivia, Password);
        await RefusedAsync(browser, "olivia.new@example.com", Password);
    }

    [Fact]
    public async Task A_password_works_in_its_own_salon_only()
    {
        await WithPasswordAsync();
        using var elsewhere = Browser(_host, HostB);

        await RefusedAsync(elsewhere, Olivia, Password);

        await using var scope = factory.CreateTenantScope(_warsaw.Id);
        (await scope.ServiceProvider.GetRequiredService<SalonDbContext>().ClientLogins.CountAsync()).ShouldBe(0);
        (await LoginsAsync()).Single().FailedCount.ShouldBe(0, "another salon's guess counts nothing here");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_merge_moves_the_password_only_with_its_address(bool keptHasAddress)
    {
        var source = await WithPasswordAsync();
        var target = await CardAsync("Olivia", "+447700900444", keptHasAddress ? "olivia.kept@example.com" : null);

        await InServiceAsync<IClientService>(s => s.MergeAsync(target, source, null));

        var logins = await LoginsAsync();
        if (keptHasAddress)
        {
            logins.ShouldBeEmpty("the kept card has its own address");
        }
        else
        {
            logins.ShouldHaveSingleItem().ClientId.ShouldBe(target);
            (await SignInAsync(Browser(), Olivia, Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }
    }

    [Fact]
    public async Task A_merge_keeps_the_kept_cards_own_password()
    {
        var target = await WithPasswordAsync();
        var source = await CardAsync("Olivia", "+447700900444", "olivia.old@example.com");
        await InScopeAsync(async db =>
        {
            db.ClientLogins.Add(new ClientLogin { ClientId = source, PasswordHash = "other" });
            await db.SaveChangesAsync();
        });

        await InServiceAsync<IClientService>(s => s.MergeAsync(target, source, null));

        (await LoginsAsync()).ShouldHaveSingleItem().ClientId.ShouldBe(target);
        (await SignInAsync(Browser(), Olivia, Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task The_data_copy_says_that_a_password_exists_and_erasing_the_client_removes_it()
    {
        var cardId = await WithPasswordAsync();
        var other = await CardAsync("Emma", "+447700900222", "emma@example.com");

        await InServiceAsync<IClientDataService>(async s =>
        {
            var copy = (await s.GetCopyAsync(cardId, null)).ShouldNotBeNull();
            copy.HasPassword.ShouldBeTrue();
            (await s.GetCopyAsync(other, null)).ShouldNotBeNull().HasPassword.ShouldBeFalse();
            (await s.EraseAsync(cardId, null)).Outcome.ShouldBe(ErasureOutcome.Erased);
        });

        (await LoginsAsync()).ShouldBeEmpty();
        using var browser = Browser();
        await RefusedAsync(browser, Olivia, Password);
    }

    [Fact]
    public async Task Short_and_endless_passwords_are_refused_and_never_shown_again()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        using var browser = Browser();
        var form = await ProveAsync(browser, Olivia);

        var shortOne = WebUtility.HtmlDecode(await (await PostAsync(browser, ChoosePath, form, new() { ["Password"] = "short-7" })).Content.ReadAsStringAsync());
        shortOne.ShouldContain("Use at least 8 characters.");
        shortOne.ShouldNotContain("short-7");
        var longOne = WebUtility.HtmlDecode(await (await PostAsync(browser, ChoosePath, form, new() { ["Password"] = new string('x', 129) })).Content.ReadAsStringAsync());
        longOne.ShouldContain("Use at most 128 characters.");
        (await LoginsAsync()).ShouldBeEmpty();

        var signIn = await RefusedAsync(browser, Olivia, "typed-in-vain");
        signIn.ShouldNotContain("typed-in-vain");
    }

    [Fact]
    public async Task Staying_signed_in_outlives_the_browser_only_when_ticked()
    {
        await WithPasswordAsync();

        Cookies(await SignInAsync(Browser(), Olivia, Password, stay: true), ClientCookie).ShouldAllBe(c => c.Contains("expires=", StringComparison.OrdinalIgnoreCase));
        var session = Cookies(await SignInAsync(Browser(), Olivia, Password), ClientCookie);
        session.Count.ShouldBe(2);
        session.ShouldAllBe(c => !c.Contains("expires=", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Signing_out_leads_to_the_password_page_which_leads_to_every_other_way_in()
    {
        await WithPasswordAsync();
        using var browser = Browser();
        await SignInAsync(browser, Olivia, Password);
        var visits = await GetAsync(browser, VisitsPath);
        visits.ShouldContain($"href=\"{ForgotPath}\" data-testid=\"portal-password\"");

        (await PostAsync(browser, "/my-bookings/sign-out", visits, [])).Headers.Location!.OriginalString.ShouldBe(SignInPath);

        var page = await GetAsync(browser, SignInPath);
        page.ShouldContain("You have signed out.");
        page.ShouldContain($"href=\"{AccountPath}\"");
        page.ShouldContain($"href=\"{ForgotPath}\"");
        page.ShouldContain("href=\"/my-bookings/link\"");
        page.ShouldContain("autocomplete=\"username\"");
        page.ShouldContain("autocomplete=\"current-password\"");
    }

    [Fact]
    public async Task Only_a_step_of_the_booking_is_kept_as_the_way_back()
    {
        await WithPasswordAsync();
        const string step = "/book/abc/details?start=1";
        using var browser = Browser();

        var page = await GetAsync(browser, $"{SignInPath}?return={Uri.EscapeDataString(step)}");
        page.ShouldContain($"href=\"{AccountPath}?return={Uri.EscapeDataString(step)}\"");
        (await PostAsync(browser, SignInPath, page, new() { ["Email"] = Olivia, ["Password"] = Password, ["return"] = step })).Headers.Location!.OriginalString.ShouldBe(step);

        foreach (var outside in new[] { "https://evil.example", "//evil.example", "/admin" })
        {
            using var fresh = Browser();
            var form = await GetAsync(fresh, $"{SignInPath}?return={Uri.EscapeDataString(outside)}");
            form.ShouldNotContain(outside);
            (await PostAsync(fresh, SignInPath, form, new() { ["Email"] = Olivia, ["Password"] = Password, ["return"] = outside })).Headers.Location!.OriginalString.ShouldBe(VisitsPath);
        }
    }

    [Fact]
    public async Task Tries_from_one_address_are_limited_and_so_are_codes_to_one_mailbox()
    {
        await using var host = HostWith(new() { ["Features:ClientPasswords"] = "true", ["Features:TextCodes"] = "false", ["Auth:LoginRateLimit:PermitLimit"] = "2" });
        using var browser = Browser(host);
        await RefusedAsync(browser, "one@example.com", "guess-number-1");
        await RefusedAsync(browser, "two@example.com", "guess-number-1");
        (await SignInAsync(browser, "three@example.com", "guess-number-1")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        using var asking = Browser();
        for (var i = 0; i < 3; i++)
        {
            await AskAsync(asking, "nobody@example.com");
        }

        var fourth = await PostAsync(asking, ForgotPath, await GetAsync(asking, ForgotPath), new() { ["Email"] = "nobody@example.com" });
        WebUtility.HtmlDecode(await fourth.Content.ReadAsStringAsync()).ShouldContain("already sent several codes to this email address");
    }

    [Fact]
    public async Task Typing_mistakes_on_the_password_page_do_not_use_up_the_codes_of_everybody_on_the_same_network()
    {
        await CardAsync("Olivia", OliviaPhone, Olivia);
        await _host.DisposeAsync();
        _host = HostWith(new()
        {
            ["Features:ClientPasswords"] = "true",
            ["Features:TextCodes"] = "false",
            ["PublicBooking:SmsCodeRateLimit:PermitLimit"] = "2",
            ["PublicBooking:AccountFormRateLimit:PermitLimit"] = "3",
        });
        using var browser = Browser();
        var form = await ProveAsync(browser, Olivia);
        for (var i = 0; i < 3; i++)
        {
            (await PostAsync(browser, ChoosePath, form, new() { ["Password"] = "short-7" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // The page has a limit of its own, and somebody else here still gets their code.
        (await PostAsync(browser, ChoosePath, form, new() { ["Password"] = "short-7" })).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        using var neighbour = Browser();
        await AskAsync(neighbour, "neighbour@example.com");
    }

    [Fact]
    public async Task The_pages_speak_polish_too()
    {
        await factory.CreateTenantAsync("gdansk", "pl-PL", "PLN", "Gdańsk");
        using var browser = Browser(_host, "gdansk.localhost");
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pl-PL");

        (await GetAsync(browser, SignInPath)).ShouldContain("Nie pamiętasz hasła?");
    }

    private string? _lastProof;

    private WebApplicationFactory<Program> HostWith(Dictionary<string, string?> settings)
        => factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings)));

    private HttpClient Browser(WebApplicationFactory<Program>? host = null, string hostName = HostA, bool cookies = true)
    {
        var client = (host ?? _host).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{hostName}"), HandleCookies = cookies });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        return client;
    }

    private IReadOnlyList<EmailMessage> Emails() => _host.Services.GetRequiredService<RecordingEmailSender>().Messages;

    private IReadOnlyList<SmsMessage> Sms() => _host.Services.GetRequiredService<RecordingSmsSender>().Messages;

    private static Dictionary<string, string> NewClient() => new()
    {
        ["FirstName"] = "Olivia",
        ["LastName"] = "Brown",
        ["Phone"] = "07700 900111",
        ["Password"] = Password,
    };

    /// <summary>A card with a mobile and an address, and the password chosen through the pages.</summary>
    private async Task<Guid> WithPasswordAsync()
    {
        var id = await CardAsync("Olivia", OliviaPhone, Olivia);
        using var browser = Browser();
        (await PostAsync(browser, ChoosePath, await ProveAsync(browser, Olivia), new() { ["Password"] = Password })).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return id;
    }

    /// <summary>Asks for a code and answers with the address of its page.</summary>
    private static async Task<string> AskAsync(HttpClient browser, string email, string path = AccountPath)
    {
        var asked = await PostAsync(browser, path, await GetAsync(browser, path), new() { ["Email"] = email });
        asked.StatusCode.ShouldBe(HttpStatusCode.Redirect, await asked.Content.ReadAsStringAsync());
        return _lastCodePage = asked.Headers.Location!.OriginalString;
    }

    private static string? _lastCodePage;

    /// <summary>The address and its code; answers with the page that takes the password.</summary>
    private async Task<string> ProveAsync(HttpClient browser, string email, string path = AccountPath)
    {
        await AskAsync(browser, email, path);
        var proved = await VerifyLastAsync(browser);
        proved.Headers.Location.ShouldNotBeNull(await proved.Content.ReadAsStringAsync()).OriginalString.ShouldBe(ChoosePath);
        _lastProof = Cookies(proved, "salon.account").ShouldHaveSingleItem();
        return await GetAsync(browser, ChoosePath);
    }

    private async Task<HttpResponseMessage> VerifyLastAsync(HttpClient browser)
    {
        var page = await browser.GetAsync(new Uri(_lastCodePage!, UriKind.Relative));
        var html = await page.Content.ReadAsStringAsync();
        if (!html.Contains("data-testid=\"code\"", StringComparison.Ordinal))
        {
            return page;
        }

        return await PostAsync(browser, _lastCodePage!, html, new() { ["Code"] = SixDigits().Match(Emails()[^1].TextBody!).Value });
    }

    /// <summary>Types the number of <see cref="NewClient"/>, enters the texted code, and answers with the page that takes the password.</summary>
    private async Task<string> ProveNumberAsync(HttpClient browser, string form)
    {
        var codePath = (await PostAsync(browser, ChoosePath, form, NewClient())).Headers.Location!.OriginalString;
        await PostAsync(browser, codePath, await GetAsync(browser, codePath), new() { ["Code"] = SixDigits().Match(Sms()[^1].Body).Value });
        return await GetAsync(browser, ChoosePath);
    }

    private static async Task<HttpResponseMessage> SignInAsync(HttpClient browser, string email, string password, bool stay = false)
    {
        var fields = new Dictionary<string, string> { ["Email"] = email, ["Password"] = password };
        if (stay)
        {
            fields["StaySignedIn"] = "true";
        }

        return await PostAsync(browser, SignInPath, await GetAsync(browser, SignInPath), fields);
    }

    private static async Task<string> RefusedAsync(HttpClient browser, string email, string password)
    {
        using var response = await SignInAsync(browser, email, password);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Cookies(response, ClientCookie).ShouldBeEmpty();
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.ShouldContain(Wrong);
        return html;
    }

    private async Task<HttpResponseMessage> WithCookieAsync(string hostName, string cookie)
    {
        using var browser = Browser(_host, hostName, cookies: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(ChoosePath, UriKind.Relative));
        request.Headers.Add("Cookie", cookie);
        return await browser.SendAsync(request);
    }

    /// <summary>The page without what differs between any two requests, and without the address that was typed.</summary>
    private static string Neutral(string html) => Varying().Replace(html, "*");

    private static Task<HttpResponseMessage> PostAsync(HttpClient browser, string path, string pageWithToken, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = IdentityTestClient.AntiForgeryToken(pageWithToken);
        return browser.PostAsync(new Uri(path, UriKind.Relative), new FormUrlEncodedContent(fields));
    }

    private static async Task<string> GetAsync(HttpClient browser, string path)
    {
        using var response = await browser.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static List<string> Cookies(HttpResponseMessage response, string name)
        => response.Headers.TryGetValues("Set-Cookie", out var values)
            ? [.. values.Where(v => v.StartsWith(name + "=", StringComparison.Ordinal) && !v.StartsWith(name + "=;", StringComparison.Ordinal))]
            : [];

    private async Task<Guid> CardAsync(string firstName, string? phone, string? email, bool unproven = false)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await scope.ServiceProvider.GetRequiredService<IClientService>().CreateAsync(new CreateClientRequest(firstName, "Brown", phone, email) { PhoneUnproven = unproven });
    }

    private Task UpdateAsync(Guid cardId, string? phone, string? email)
        => InServiceAsync<IClientService>(s => s.UpdateDetailsAsync(cardId, "Olivia", "Brown", phone, email, null));

    private Task<List<Client>> CardsAsync() => ReadAsync(db => db.Clients.AsNoTracking().ToListAsync());

    private Task<List<ClientLogin>> LoginsAsync() => ReadAsync(db => db.ClientLogins.AsNoTracking().ToListAsync());

    private async Task<T> ReadAsync<T>(Func<SalonDbContext, Task<T>> read)
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        return await read(scope.ServiceProvider.GetRequiredService<SalonDbContext>());
    }

    private async Task InScopeAsync(Func<SalonDbContext, Task> act) => await InServiceAsync(act);

    private async Task InServiceAsync<TService>(Func<TService, Task> act)
        where TService : notnull
    {
        await using var scope = factory.CreateTenantScope(_studio.Id);
        await act(scope.ServiceProvider.GetRequiredService<TService>());
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigits();

    [GeneratedRegex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}|name=\"__RequestVerificationToken\"[^>]*value=\"[^\"]*\"|nonce=\"[^\"]*\"|[a-z.]+@example\\.com")]
    private static partial Regex Varying();
}