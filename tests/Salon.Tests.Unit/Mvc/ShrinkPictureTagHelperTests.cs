using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Salon.Core.Pictures;
using Salon.Services.Localization;
using Salon.Web.Framework.TagHelpers;

namespace Salon.Tests.Unit.Mvc;

/// <summary>
/// A picture input that opts in to being made smaller by the browser (ADR 0121): the server writes the cap and the
/// longest side from <see cref="PictureRules"/> and the words from the resource files, so the script holds neither a
/// number nor a sentence of its own. A face needs far fewer pixels than a photo of the salon a client may open whole.
/// </summary>
public class ShrinkPictureTagHelperTests
{
    [Fact]
    public void A_face_a_service_and_a_salon_photo_each_get_a_longest_side_and_a_face_the_least()
    {
        PictureRules.LongestSide(PictureUse.Face).ShouldBe(PictureRules.FaceLongestSide);
        PictureRules.LongestSide(PictureUse.Service).ShouldBe(PictureRules.ServiceLongestSide);
        PictureRules.LongestSide(PictureUse.Gallery).ShouldBe(PictureRules.GalleryLongestSide);
        PictureRules.FaceLongestSide.ShouldBeLessThan(PictureRules.ServiceLongestSide);
        PictureRules.ServiceLongestSide.ShouldBeLessThan(PictureRules.GalleryLongestSide);
        Should.Throw<ArgumentOutOfRangeException>(() => PictureRules.LongestSide((PictureUse)99));
    }

    [Theory]
    [InlineData(PictureUse.Face, "face", "640")]
    [InlineData(PictureUse.Service, "service", "960")]
    [InlineData(PictureUse.Gallery, "gallery", "1600")]
    [InlineData(PictureUse.Logo, "logo", "600")]
    public void The_input_carries_the_cap_the_side_and_the_line_that_says_what_happened(PictureUse use, string name, string side)
    {
        var html = Render(new ShrinkPictureTagHelper(new Words()) { ShrinkPicture = use, ShrinkStatus = "photo-shrunk" });

        html.ShouldStartWith("<input type=\"file\"");
        html.ShouldContain($"data-shrink-picture=\"{name}\"");
        html.ShouldContain($"data-shrink-max-bytes=\"{PictureRules.MaxBytes.ToString(CultureInfo.InvariantCulture)}\"");
        html.ShouldContain($"data-shrink-side=\"{side}\"");
        html.ShouldContain("data-shrink-status=\"photo-shrunk\"");
    }

    [Fact]
    public void Only_a_logo_asks_the_browser_to_keep_its_see_through_parts()
    {
        // ADR 0132: a logo on a clear background must stay clear; a photo is laid on white as before (ADR 0121).
        Render(new ShrinkPictureTagHelper(new Words()) { ShrinkPicture = PictureUse.Logo }).ShouldContain("data-shrink-keep-clear=\"true\"");
        foreach (var use in new[] { PictureUse.Face, PictureUse.Service, PictureUse.Gallery })
        {
            Render(new ShrinkPictureTagHelper(new Words()) { ShrinkPicture = use }).ShouldNotContain("data-shrink-keep-clear", customMessage: use.ToString());
        }
    }

    [Fact]
    public void The_words_come_from_the_resource_files_and_are_written_as_text()
    {
        var html = Render(new ShrinkPictureTagHelper(new Words()) { ShrinkPicture = PictureUse.Face });

        html.ShouldContain("data-shrink-working=\"Making the photo smaller…\"");
        html.ShouldContain("data-shrink-said=\"Photo made smaller: {0} → {1} &lt;b&gt;.\"", customMessage: "words are encoded, never markup");
        html.ShouldContain("data-shrink-kb=\"{0} KB\"");
        html.ShouldContain("data-shrink-mb=\"{0} MB\"");
        html.ShouldNotContain("data-shrink-status", customMessage: "no line named, no attribute");
    }

    private static string Render(ShrinkPictureTagHelper helper)
    {
        var context = new TagHelperContext([], new Dictionary<object, object>(), "input");
        var output = new TagHelperOutput("input", [new TagHelperAttribute("type", "file")], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()))
        {
            TagMode = TagMode.SelfClosing,
        };
        helper.Process(context, output);

        using var writer = new StringWriter();
        output.WriteTo(writer, HtmlEncoder.Create(UnicodeRanges.All));
        return writer.ToString();
    }

    /// <summary>The en-GB words of the line, one of them with markup in it to show it is encoded.</summary>
    private sealed class Words : ILocalizationService
    {
        private static readonly Dictionary<string, string> Values = new(StringComparer.Ordinal)
        {
            ["Common.Picture.Shrinking"] = "Making the photo smaller…",
            ["Common.Picture.Shrunk"] = "Photo made smaller: {0} → {1} <b>.",
            ["Common.Picture.Kilobytes"] = "{0} KB",
            ["Common.Picture.Megabytes"] = "{0} MB",
        };

        public IReadOnlyCollection<string> Cultures => ["en-GB"];

        public string Get(string key) => Values.GetValueOrDefault(key, key);

        public string Get(string key, string culture) => Get(key);

        public string Format(string key, params object?[] args) => string.Format(CultureInfo.InvariantCulture, Get(key), args);

        public bool Exists(string key, string culture) => Values.ContainsKey(key);
    }
}