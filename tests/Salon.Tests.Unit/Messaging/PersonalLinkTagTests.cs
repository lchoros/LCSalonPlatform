using Salon.Core.Messaging;

namespace Salon.Tests.Unit.Messaging;

/// <summary>
/// The tag that puts a client's personal link to "My bookings" into a message (ADR 0113): offered by the four messages
/// about a visit, required by the email that only carries the link, and, where a client cannot have a link, left out
/// of an email together with its line.
/// </summary>
public class PersonalLinkTagTests
{
    private const string Tag = MessageTemplateCatalog.MyBookingsUrlToken;

    [Theory]
    [InlineData("Booking.Confirmation")]
    [InlineData("Booking.Reminder")]
    [InlineData("Booking.Cancelled")]
    [InlineData("Booking.Rescheduled")]
    public void Every_message_about_a_visit_offers_the_link(string key)
    {
        Tag.ShouldBe("MyBookingsUrl");
        MessageTemplateCatalog.Get(key).AllowsToken(Tag).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Booking.Code")]
    [InlineData("Waitlist.TimeFreed")]
    [InlineData("Waitlist.TimeHeld")]
    public void A_code_or_a_waitlist_text_does_not(string key)
    {
        MessageTemplateCatalog.Get(key).AllowsToken(Tag).ShouldBeFalse();
    }

    [Fact]
    public void The_link_email_goes_by_email_only_and_must_keep_its_link()
    {
        var definition = MessageTemplateCatalog.Get(MessageTemplateCatalog.ClientPortalLink);

        MessageTemplateCatalog.ClientPortalLink.ShouldBe("ClientPortal.Link");
        definition.Channels.ShouldBe([MessageChannel.Email]);
        definition.TokenNames.Order(StringComparer.Ordinal).ShouldBe(["ClientFirstName", "MyBookingsUrl", "SalonName"]);
        definition.RequiredTokenNames.ShouldBe([Tag]);
        MessageTemplateRules.MissingRequired(definition, "Hi {{ClientFirstName}}").ShouldBe([Tag]);
    }

    [Theory]
    [InlineData("All your bookings: {{MyBookingsUrl}}", true)]
    [InlineData("All your bookings: {{ mybookingsurl }}", true)]
    [InlineData(@"All your bookings: \{{MyBookingsUrl}}", false)]
    [InlineData("All your bookings: {{CancelUrl}}", false)]
    [InlineData("", false)]
    public void A_text_uses_the_tag_only_where_it_would_be_filled_in(string text, bool uses)
    {
        MessageTemplateRenderer.Uses(text, Tag).ShouldBe(uses);
    }

    [Theory]
    [InlineData("Hi\nAll your bookings: {{MyBookingsUrl}}\nSee you soon.", "Hi\nSee you soon.")]
    [InlineData("Hi\nAll your bookings: {{MyBookingsUrl}}", "Hi")]
    [InlineData("All your bookings: {{MyBookingsUrl}}\nHi", "Hi")]
    [InlineData("Hi\nSee you soon.", "Hi\nSee you soon.")]
    [InlineData("Hi\nSee {{ MYBOOKINGSURL }} or {{CancelUrl}}\nBye", "Hi\nBye")]
    [InlineData("Hi\nType \\{{MyBookingsUrl}} to see it\nBye", "Hi\nType \\{{MyBookingsUrl}} to see it\nBye")]
    public void Without_a_link_the_lines_that_carry_the_tag_are_left_out(string text, string expected)
    {
        MessageTemplateRenderer.WithoutLinesUsing(text, Tag).ShouldBe(expected);
    }
}