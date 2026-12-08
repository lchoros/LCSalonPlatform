namespace Salon.Core.Catalog;

/// <summary>
/// Where a service of a top-level category could be filed, read from its name (ADR 0110). A salon that came over with
/// a flat list names its services like "HAIR KIDS 21: Boy's Haircut"; once Hair has Kids, Men and Women under it, the
/// name says where each one belongs. Pure: the filing page pre-sets its pickers from here and the owner decides.
/// </summary>
public static class ServiceFiling
{
    /// <summary>
    /// True when <paramref name="name"/> holds <paramref name="word"/> as a whole word (or words), in any case: the
    /// characters either side of it are not letters or digits. "Men" is in "HAIR MEN 17" and "Men's cut" but not in
    /// "Women" or "Menswear". A blank word is never found.
    /// </summary>
    public static bool Mentions(string name, string word)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(word);

        var wanted = word.Trim();
        if (wanted.Length == 0)
        {
            return false;
        }

        for (var at = name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase); at >= 0; at = name.IndexOf(wanted, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + wanted.Length;
            if ((at == 0 || !char.IsLetterOrDigit(name[at - 1])) && (end == name.Length || !char.IsLetterOrDigit(name[end])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The subcategory a service's name suggests, or null. Only a service filed directly under the top-level category
    /// (<paramref name="sitsIn"/> is <paramref name="topId"/>) gets a suggestion: one already in a subcategory, or
    /// anywhere else, stays where the owner put it. The candidates are the subcategories of that category that are
    /// switched on (a service filed under one that is off would leave the booking page); exactly one of them must be
    /// named, since two named at once ("Men and women consultation") leave the choice to the owner.
    /// </summary>
    /// <param name="name">The service's name.</param>
    /// <param name="sitsIn">The category the service is filed under now.</param>
    /// <param name="topId">The top-level category being filed.</param>
    /// <param name="subcategories">Its subcategories; any other category given is ignored.</param>
    public static ServiceCategory? Suggest(string name, Guid? sitsIn, Guid topId, IEnumerable<ServiceCategory> subcategories)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(subcategories);

        if (sitsIn != topId)
        {
            return null;
        }

        var named = subcategories.Where(c => c.ParentId == topId && c.IsActive && Mentions(name, c.Name)).Take(2).ToList();
        return named.Count == 1 ? named[0] : null;
    }
}