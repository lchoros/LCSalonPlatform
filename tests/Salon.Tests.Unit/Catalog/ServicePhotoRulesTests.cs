using NodaTime;
using Salon.Core.Pictures;
using Salon.Web.Framework.Ui;

namespace Salon.Tests.Unit.Catalog;

/// <summary>
/// The picture of a service (ADR 0100) follows the rule of a staff photo (ADR 0088), now named <see cref="PictureRules"/>:
/// the first bytes decide, at most 512 KB, and a replacing picture always has a later version. Its address carries the
/// version and caches the way a face does.
/// </summary>
public class ServicePhotoRulesTests
{
    private static readonly Guid Cut = Guid.Parse("01939a4e-0000-7000-8000-000000000001");

    [Fact]
    public void A_jpeg_a_png_and_a_webp_are_pictures_and_text_named_jpg_is_not()
    {
        PictureRules.Check([0xFF, 0xD8, 0xFF, 0xE0]).ShouldBeNull();
        PictureRules.Check([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]).ShouldBeNull();
        PictureRules.Check([.. "RIFF"u8, 0x24, 0x00, 0x00, 0x00, .. "WEBP"u8]).ShouldBeNull();
        PictureRules.Check("a price list, renamed cut.jpg"u8).ShouldBe(PictureProblem.NotAPicture);
        PictureRules.Check([]).ShouldBe(PictureProblem.Empty);
    }

    [Fact]
    public void The_cap_is_512_KB_and_judged_before_the_bytes_are_read()
    {
        var justRight = new byte[PictureRules.MaxBytes];
        justRight[0] = 0xFF;
        justRight[1] = 0xD8;
        justRight[2] = 0xFF;

        PictureRules.Check(justRight).ShouldBeNull();
        PictureRules.Check(new byte[PictureRules.MaxBytes + 1]).ShouldBe(PictureProblem.TooLarge, "too large comes first, whatever the bytes are");
        PictureRules.MaxKilobytes.ShouldBe(512);
    }

    [Fact]
    public void A_replacing_picture_is_stamped_later_than_the_one_it_replaces_even_when_the_clock_has_not_moved()
    {
        var now = Instant.FromUnixTimeMilliseconds(1_795_168_800_000);

        PictureRules.NextStamp(now, null).ShouldBe(now);
        PictureRules.NextStamp(now, now.Minus(Duration.FromMinutes(1))).ShouldBe(now);
        PictureRules.NextStamp(now, now).ShouldBe(now + Duration.FromMilliseconds(1));
        PictureRules.VersionOf(PictureRules.NextStamp(now, now)).ShouldNotBe(PictureRules.VersionOf(now));
    }

    [Fact]
    public void The_address_of_a_service_picture_carries_its_version_and_a_service_without_one_has_none()
    {
        ServicePhotoAddress.For(Cut, "1795168800000").ShouldBe($"/service-photo/{Cut}?v=1795168800000");
        ServicePhotoAddress.For(Cut, (string?)null).ShouldBeNull();
        ServicePhotoAddress.For(Cut, string.Empty).ShouldBeNull();

        var versions = new Dictionary<Guid, string> { [Cut] = "7" };
        ServicePhotoAddress.For(Cut, versions).ShouldBe($"/service-photo/{Cut}?v=7");
        ServicePhotoAddress.For(Guid.NewGuid(), versions).ShouldBeNull();
        ServicePhotoAddress.Route.ShouldBe("service-photo/{serviceId:guid}");
    }

    [Theory]
    [InlineData(true, true, false, "public, max-age=31536000, immutable")]
    [InlineData(true, true, true, "private, max-age=31536000, immutable")]
    [InlineData(true, false, false, "no-cache")]
    [InlineData(true, false, true, "private, no-cache")]
    [InlineData(false, true, true, "private, no-cache")]
    [InlineData(false, false, true, "private, no-cache")]
    [InlineData(false, true, false, "private, no-cache")]
    public void A_service_picture_caches_exactly_like_a_face(bool serviceIsActive, bool isCurrentVersion, bool signedIn, string expected)
    {
        ServicePhotoAddress.CacheControlFor(serviceIsActive, isCurrentVersion, signedIn).ShouldBe(expected);
        StaffPhotoAddress.CacheControlFor(serviceIsActive, isCurrentVersion, signedIn).ShouldBe(expected);
    }
}