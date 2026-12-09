namespace Salon.Mobile.Core.Look;

/// <summary>
/// The app's one type scale (ADR 0115), at the phone's ordinary text size, and which step each part of a service row
/// takes (ADR 0134). The pages name the steps (<c>TextTitle</c>, <c>TextLabel</c>, ...) as resources of the same value
/// in <c>Resources/Styles/Styles.xaml</c>; a test holds the two together. Pure.
/// </summary>
public static class TypeScale
{
    /// <summary>Every page's and sheet's heading.</summary>
    public const double Title = 22;

    /// <summary>A heading inside a page.</summary>
    public const double Heading = 17;

    /// <summary>Sentences, and names and values outside a list.</summary>
    public const double Body = 15;

    /// <summary>Labels of fields and chips, and a list row's name and price (the web's <c>text-sm</c>).</summary>
    public const double Label = 14;

    /// <summary>Lengths, hints, captions and a row's description: a step under its name.</summary>
    public const double Small = 13;

    /// <summary>The letter in a service's circle and a chip's count: marks, not reading (the web's <c>text-xs</c>).</summary>
    public const double Mark = 12;

    /// <summary>The steps, largest first.</summary>
    public static IReadOnlyList<double> Steps { get; } = [Title, Heading, Body, Label, Small, Mark];

    /// <summary>
    /// A service row on the list (the web's <c>.service-rows</c>): the name and the price the same size and weight, so
    /// the price does not out-shout the name; the length and what the salon wrote a step smaller; compact chips.
    /// </summary>
    public static class ServiceRow
    {
        public const double Name = Label;

        public const double Price = Label;

        public const double Length = Small;

        public const double Description = Small;

        public const double Book = Small;

        public const double Chip = Label;

        public const double ChipCount = Mark;

        /// <summary>
        /// The widest the price and the length may be, so that at a large text size a long price breaks at its space
        /// ("£55.00 –" over "£147.00") rather than squeezing the name; at the ordinary size every price fits on one line.
        /// </summary>
        public const double FiguresWidth = 128;

        /// <summary>A longer name ends in "…" after this many lines; it is read out whole and shown whole on the next step.</summary>
        public const int NameLines = 2;
    }
}