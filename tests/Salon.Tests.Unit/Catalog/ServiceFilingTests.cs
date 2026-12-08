using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Salon.Core.Catalog;

namespace Salon.Tests.Unit.Catalog;

/// <summary>
/// Filing a category's services under its subcategories (ADR 0110): the place a service's name suggests. A name
/// suggests a subcategory when it holds the subcategory's name as a whole word, in any case; "Men" is not found inside
/// "Women", nor "Women" inside "Womenswear". Two subcategories named at once suggest nothing, and a service already in
/// a subcategory (or anywhere but the top-level category itself) is never suggested elsewhere.
/// </summary>
public class ServiceFilingTests
{
    private static readonly ServiceCategory Hair = new() { Name = "Hair", SortOrder = 1 };
    private static readonly ServiceCategory Kids = new() { Name = "Kids", SortOrder = 1, ParentId = Hair.Id };
    private static readonly ServiceCategory Men = new() { Name = "Men", SortOrder = 2, ParentId = Hair.Id };
    private static readonly ServiceCategory Women = new() { Name = "Women", SortOrder = 3, ParentId = Hair.Id };
    private static readonly ServiceCategory LongHair = new() { Name = "Long hair", SortOrder = 4, ParentId = Hair.Id };

    private static readonly ServiceCategory[] Subcategories = [Kids, Men, Women, LongHair];

    [Theory]
    [InlineData("HAIR KIDS 21: Boy's Haircut", "Kids")]
    [InlineData("HAIR MEN 17: Haircut Scissors", "Men")]
    [InlineData("HAIR WOMEN 01: Full Colour", "Women")]
    [InlineData("hair women 02: root colour", "Women")]
    [InlineData("Men's cut", "Men")]
    [InlineData("Cut (men)", "Men")]
    [InlineData("Women-only blow-dry", "Women")]
    [InlineData("Treatment for LONG HAIR", "Long hair")]
    [InlineData("Kids", "Kids")]
    public void A_name_that_holds_one_subcategory_as_a_whole_word_suggests_it(string name, string expected)
        => ServiceFiling.Suggest(name, Hair.Id, Hair.Id, Subcategories).ShouldNotBeNull().Name.ShouldBe(expected);

    [Fact]
    public void Men_is_not_found_inside_Women()
    {
        ServiceFiling.Mentions("HAIR WOMEN 01: Full Colour", "Men").ShouldBeFalse();
        ServiceFiling.Suggest("HAIR WOMEN 01: Full Colour", Hair.Id, Hair.Id, [Kids, Men]).ShouldBeNull("only Men is offered, and Women is not Men");
    }

    [Theory]
    [InlineData("Womenswear styling")]
    [InlineData("Menswear fitting")]
    [InlineData("Kidsplay party")]
    [InlineData("Long-hairs")]
    [InlineData("Consultation")]
    public void A_subcategory_inside_a_longer_word_is_not_found(string name)
        => ServiceFiling.Suggest(name, Hair.Id, Hair.Id, Subcategories).ShouldBeNull();

    [Fact]
    public void Two_subcategories_named_at_once_suggest_nothing()
    {
        ServiceFiling.Suggest("Men and women cut", Hair.Id, Hair.Id, Subcategories).ShouldBeNull();
        ServiceFiling.Suggest("Kids & Men buzz cut", Hair.Id, Hair.Id, Subcategories).ShouldBeNull();
    }

    [Fact]
    public void The_same_subcategory_named_twice_is_still_one_match()
        => ServiceFiling.Suggest("Men: men's cut", Hair.Id, Hair.Id, Subcategories).ShouldNotBeNull().Name.ShouldBe("Men");

    [Fact]
    public void A_service_already_in_a_subcategory_is_never_suggested_elsewhere()
    {
        ServiceFiling.Suggest("HAIR KIDS 21: Boy's Haircut", Women.Id, Hair.Id, Subcategories).ShouldBeNull();
        ServiceFiling.Suggest("HAIR KIDS 21: Boy's Haircut", Kids.Id, Hair.Id, Subcategories).ShouldBeNull("it is already where its name says");
        ServiceFiling.Suggest("HAIR KIDS 21: Boy's Haircut", null, Hair.Id, Subcategories).ShouldBeNull("only a service filed directly under the category is suggested a place");
    }

    [Fact]
    public void A_subcategory_switched_off_or_under_another_parent_is_not_suggested()
    {
        var offMen = new ServiceCategory { Name = "Men", ParentId = Hair.Id, IsActive = false };
        ServiceFiling.Suggest("HAIR MEN 17: Haircut Scissors", Hair.Id, Hair.Id, [Kids, offMen, Women]).ShouldBeNull();

        var nailsMen = new ServiceCategory { Name = "Men", ParentId = Guid.NewGuid() };
        ServiceFiling.Suggest("HAIR MEN 17: Haircut Scissors", Hair.Id, Hair.Id, [nailsMen]).ShouldBeNull();
    }

    [Fact]
    public void Polish_letters_are_matched_without_case()
    {
        var meskie = new ServiceCategory { Name = "Męskie", ParentId = Hair.Id };
        ServiceFiling.Suggest("STRZYŻENIE MĘSKIE 3", Hair.Id, Hair.Id, [meskie]).ShouldBe(meskie);
        ServiceFiling.Mentions("strzyżenie męskie", "MĘSKIE").ShouldBeTrue();
        ServiceFiling.Mentions("niemęskie", "męskie").ShouldBeFalse();
    }

    [Fact]
    public void Blank_words_and_names_never_match()
    {
        ServiceFiling.Mentions("Haircut", "  ").ShouldBeFalse();
        ServiceFiling.Mentions(string.Empty, "Men").ShouldBeFalse();
    }

    [Property]
    public Property A_word_between_any_separators_is_found_in_any_case(PositiveInt seed, bool upper)
    {
        string[] words = ["Kids", "Men", "Women", "Long hair", "Brides"];
        string[] separators = [" ", ": ", "-", "(", ")", "'s ", ", ", "/", "1"];
        var word = words[seed.Get % words.Length];
        var before = separators[seed.Get % separators.Length];
        var after = separators[(seed.Get / 7) % separators.Length];
        var name = "HAIR" + before + (upper ? word.ToUpperInvariant() : word.ToLowerInvariant()) + after + "cut";

        return (before == "1" || after == "1" || ServiceFiling.Mentions(name, word)).ToProperty();
    }

    [Property]
    public Property A_word_glued_to_a_letter_is_never_found(PositiveInt seed, char glue)
    {
        string[] words = ["Kids", "Men", "Women", "Long hair", "Brides"];
        var word = words[seed.Get % words.Length];
        var letter = char.IsLetterOrDigit(glue) ? glue : 'x';

        return (!ServiceFiling.Mentions(letter + word, word) && !ServiceFiling.Mentions(word + letter, word)).ToProperty();
    }
}