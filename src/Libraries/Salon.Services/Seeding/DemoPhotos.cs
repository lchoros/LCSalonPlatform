using System.Globalization;
using System.Text;

namespace Salon.Services.Seeding;

/// <summary>
/// Where the demo seed finds its pictures (ADR 0100): a file by its name, or nothing. The pictures are optional — a
/// person or a service without one keeps its letter — so the seed asks for each by name and goes on when none is there.
/// </summary>
public interface IDemoPhotoSource
{
    /// <summary>The bytes of the picture called <paramref name="fileName"/> (for example <c>staff-anna-kowalska.jpg</c>), or null when there is none.</summary>
    byte[]? Find(string fileName);
}

/// <summary>
/// The pictures embedded in this assembly from <c>Seeding/Photos/*.jpg</c> (see the README there). Each is stored
/// under <see cref="ResourcePrefix"/> and its file name, so a name is found exactly as it is written on disk.
/// </summary>
internal sealed class EmbeddedDemoPhotoSource : IDemoPhotoSource
{
    /// <summary>The logical name the project file gives each picture, before its file name.</summary>
    public const string ResourcePrefix = "Salon.Services.Seeding.Photos/";

    public byte[]? Find(string fileName)
    {
        using var stream = typeof(EmbeddedDemoPhotoSource).Assembly.GetManifestResourceStream(ResourcePrefix + fileName);
        if (stream is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}

/// <summary>
/// The names the demo pictures go by (ADR 0100): <c>staff-{slug}.jpg</c> for a person and <c>service-{slug}.jpg</c>
/// for a service, the slug made from the display name by <see cref="Slug"/>.
/// </summary>
public static class DemoPhotoNames
{
    public const string Extension = ".jpg";

    /// <summary>The file a staff member's face is looked for under, e.g. <c>staff-anna-kowalska.jpg</c>.</summary>
    public static string ForStaff(string displayName) => "staff-" + Slug(displayName) + Extension;

    /// <summary>The file a service's picture is looked for under, e.g. <c>service-hair-men-17-haircut-scissors.jpg</c>.</summary>
    public static string ForService(string name) => "service-" + Slug(name) + Extension;

    /// <summary>
    /// Lower-case letters and digits, every other run of characters one hyphen, none at either end; accents and
    /// apostrophes are dropped (é to e, "Boy's" to boys) and the Polish ł, which has no accent to drop, becomes l.
    /// "Anna Kowalska" is <c>anna-kowalska</c>; "HAIR MEN 17: Haircut Scissors" is <c>hair-men-17-haircut-scissors</c>.
    /// </summary>
    public static string Slug(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var slug = new StringBuilder(name.Length);
        var pendingHyphen = false;
        foreach (var character in name.Replace('ł', 'l').Replace('Ł', 'L').Normalize(NormalizationForm.FormD))
        {
            if (character is '\'' or '’' || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var lower = char.ToLowerInvariant(character);
            if (lower is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                if (pendingHyphen && slug.Length > 0)
                {
                    slug.Append('-');
                }

                slug.Append(lower);
                pendingHyphen = false;
            }
            else
            {
                pendingHyphen = true;
            }
        }

        return slug.ToString();
    }
}