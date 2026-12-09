using NodaTime;
using Salon.Core.Pictures;
using Salon.Core.Settings;
using Salon.Web.Framework.Ui;

namespace Salon.Tests.Unit.Settings;

/// <summary>
/// The photos of the salon on its "About us" page (ADR 0117): at most eight, each with a short description that is its
/// alt text, moved one place at a time; the address carries the version and caches the way every uploaded picture does.
/// </summary>
public class SalonPhotoRulesTests
{
    private static readonly Guid First = Guid.Parse("01939a4e-0000-7000-8000-000000000001");
    private static readonly Guid Second = Guid.Parse("01939a4e-0000-7000-8000-000000000002");
    private static readonly Guid Third = Guid.Parse("01939a4e-0000-7000-8000-000000000003");

    [Fact]
    public void Eight_photos_is_the_most_a_salon_may_have()
    {
        SalonPhotoRules.MaxPhotos.ShouldBe(8);
        SalonPhotoRules.CanAdd(0).ShouldBeTrue();
        SalonPhotoRules.CanAdd(7).ShouldBeTrue();
        SalonPhotoRules.CanAdd(8).ShouldBeFalse();
        SalonPhotoRules.CanAdd(9).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   \n\t ", null)]
    [InlineData("  The reception desk  ", "The reception desk")]
    [InlineData("Two chairs\r\nby the  window", "Two chairs by the window")]
    public void A_description_is_trimmed_and_kept_on_one_line(string? typed, string? kept)
        => SalonPhotoRules.Description(typed).ShouldBe(kept);

    [Fact]
    public void A_description_is_required_and_at_most_150_characters_as_kept()
    {
        SalonPhotoRules.IsDescription(null).ShouldBeFalse();
        SalonPhotoRules.IsDescription("  ").ShouldBeFalse();
        SalonPhotoRules.IsDescription("The basin at the back").ShouldBeTrue();
        SalonPhotoRules.IsDescription(new string('a', 150)).ShouldBeTrue();
        SalonPhotoRules.IsDescription(new string('a', 151)).ShouldBeFalse();
        SalonPhotoRules.IsDescription("  " + new string('a', 150) + "  ").ShouldBeTrue("the spaces around it are not kept");
    }

    [Fact]
    public void Moving_a_photo_swaps_it_with_its_neighbour()
    {
        SalonPhotoRules.Move([First, Second, Third], Second, SalonPhotoMove.Up).ShouldBe([Second, First, Third]);
        SalonPhotoRules.Move([First, Second, Third], Second, SalonPhotoMove.Down).ShouldBe([First, Third, Second]);
        SalonPhotoRules.Move([First, Second, Third], First, SalonPhotoMove.Down).ShouldBe([Second, First, Third]);
    }

    [Fact]
    public void The_first_photo_moved_up_and_the_last_moved_down_stay_put()
    {
        SalonPhotoRules.Move([First, Second, Third], First, SalonPhotoMove.Up).ShouldBe([First, Second, Third]);
        SalonPhotoRules.Move([First, Second, Third], Third, SalonPhotoMove.Down).ShouldBe([First, Second, Third]);
        SalonPhotoRules.Move([First], First, SalonPhotoMove.Down).ShouldBe([First]);
    }

    [Fact]
    public void A_photo_that_is_not_in_the_gallery_cannot_be_moved()
    {
        SalonPhotoRules.Move([First, Second], Third, SalonPhotoMove.Up).ShouldBeNull();
        SalonPhotoRules.Move([], First, SalonPhotoMove.Down).ShouldBeNull();
    }

    [Fact]
    public void The_address_carries_the_version_and_is_kept_for_good_only_under_the_current_one()
    {
        var version = PictureRules.VersionOf(Instant.FromUtc(2026, 12, 9, 10, 0));

        SalonPhotoAddress.For(First, version).ShouldBe($"/salon-photo/{First}?v={version}");
        SalonPhotoAddress.Route.ShouldBe("salon-photo/{photoId:guid}");
        SalonPhotoAddress.CacheControlFor(isCurrentVersion: true, signedIn: false).ShouldBe("public, max-age=31536000, immutable");
        SalonPhotoAddress.CacheControlFor(isCurrentVersion: true, signedIn: true).ShouldBe("private, max-age=31536000, immutable");
        SalonPhotoAddress.CacheControlFor(isCurrentVersion: false, signedIn: false).ShouldBe("no-cache");
        SalonPhotoAddress.CacheControlFor(isCurrentVersion: false, signedIn: true).ShouldBe("private, no-cache");
    }
}
