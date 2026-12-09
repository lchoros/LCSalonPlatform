namespace Salon.Core.Settings;

/// <summary>Which way a photo moves in the gallery: up is towards the first place.</summary>
public enum SalonPhotoMove
{
    Up,
    Down,
}

/// <summary>
/// The rules of the photos of the salon on its "About us" page (ADR 0117). Pure. The file itself is judged by
/// <see cref="Pictures.PictureRules"/>, the rule every picture a salon uploads follows.
/// </summary>
public static class SalonPhotoRules
{
    /// <summary>
    /// A gallery, not an album: enough to show the room, few enough that a phone on a slow line can take the page.
    /// Each photo may be up to 512 KB and nothing shrinks it.
    /// </summary>
    public const int MaxPhotos = 8;

    /// <summary>A short sentence: alt text a screen reader reads out in one breath.</summary>
    public const int DescriptionMaxLength = 150;

    /// <summary>True while the salon has room for one more photo.</summary>
    public static bool CanAdd(int count) => count < MaxPhotos;

    /// <summary>The description as kept: trimmed, every run of spaces and line breaks one space; null when blank.</summary>
    public static string? Description(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>True when the text says something and, as kept, is at most <see cref="DescriptionMaxLength"/> characters.</summary>
    public static bool IsDescription(string? text) => Description(text) is { Length: <= DescriptionMaxLength };

    /// <summary>
    /// The gallery's order after moving <paramref name="photoId"/> one place: it swaps with its neighbour. The first
    /// photo moved up and the last moved down stay where they are. Null when the photo is not in the gallery.
    /// </summary>
    public static IReadOnlyList<Guid>? Move(IReadOnlyList<Guid> order, Guid photoId, SalonPhotoMove move)
    {
        ArgumentNullException.ThrowIfNull(order);
        var index = IndexOf(order, photoId);
        if (index < 0)
        {
            return null;
        }

        var other = move == SalonPhotoMove.Up ? index - 1 : index + 1;
        var moved = order.ToArray();
        if (other >= 0 && other < moved.Length)
        {
            (moved[index], moved[other]) = (moved[other], moved[index]);
        }

        return moved;
    }

    private static int IndexOf(IReadOnlyList<Guid> order, Guid photoId)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i] == photoId)
            {
                return i;
            }
        }

        return -1;
    }
}
