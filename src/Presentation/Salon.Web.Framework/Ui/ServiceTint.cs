using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Salon.Web.Framework.Ui;

/// <summary>
/// Which of a few quiet variations of the salon's own button colour a service's letter tile wears on the public list
/// (ADR 0133), for a service without a picture: one of <see cref="Count"/>, the same for every service of one category,
/// so the list reads in groups. The stylesheet draws each as <c>.service-dot[data-tint="n"]</c> from the
/// <c>--color-brand-*</c> shades only, so the default salon stays purple and a salon that picked sage gets sage.
/// </summary>
/// <remarks>
/// Chosen from the category's name, never from <see cref="string.GetHashCode()"/> (which changes with every process):
/// the first four bytes of the SHA-256 of the trimmed, lower-cased name, read little-endian, modulo <see cref="Count"/>.
/// The same name is the same variation on every page, every visit, every server and in every salon.
/// </remarks>
public static class ServiceTint
{
    /// <summary>How many variations the stylesheet defines: <c>data-tint="1"</c> to <c>data-tint="4"</c>.</summary>
    public const int Count = 4;

    /// <summary>
    /// The variation of a row: its category's (the subcategory it is filed in, when it is), or without a category its
    /// own name's (the title the options of one service share).
    /// </summary>
    public static int For(string? categoryName, string? serviceName)
        => Of(string.IsNullOrWhiteSpace(categoryName) ? serviceName : categoryName);

    /// <summary>The variation of a name, 1 to <see cref="Count"/>; case and surrounding spaces do not matter.</summary>
    public static int Of(string? name)
    {
        var bytes = Encoding.UTF8.GetBytes((name ?? string.Empty).Trim().ToLowerInvariant());
        var hash = SHA256.HashData(bytes);
        return (int)(BinaryPrimitives.ReadUInt32LittleEndian(hash) % Count) + 1;
    }
}