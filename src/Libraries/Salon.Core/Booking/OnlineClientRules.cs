using Salon.Core.Clients;
using Salon.Core.Import;

namespace Salon.Core.Booking;

/// <summary>
/// Whether what somebody typed on a public form is the person on a card already there (ADR 0155). No database: the
/// caller has found the card by the address or by the number, and says which was proven.
/// </summary>
public static class OnlineClientRules
{
    /// <summary>
    /// The card holds the address that was proven. It is this person's when the first name or the number agrees; with
    /// neither it is somebody else who uses the same address, as families do.
    /// </summary>
    public static bool IsHolderOfAddress(Client card, PhoneVerification typed)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(typed);
        return card.Phone == typed.PhoneE164 || ImportNames.SamePerson($"{typed.FirstName} {typed.LastName}", card.FirstName);
    }

    /// <summary>
    /// The card carries the number, and a text has just proven whose number it is. When nobody had proven it on the card
    /// and the full name is another, it was typed there by mistake. The full name and not the first only: a wrong yes
    /// opens a stranger's card, a wrong no makes a second card that the salon can merge.
    /// </summary>
    public static bool WasTypedByMistake(Client card, PhoneVerification proven)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(proven);
        return card.PhoneUnproven && !ImportNames.FullName($"{proven.FirstName} {proven.LastName}", card.FirstName, card.LastName);
    }

    /// <summary>Whether a texted code has proven the number of this row. One booked with codes off has proven nothing.</summary>
    public static bool ProvesNumber(PhoneVerification row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Channel == CodeChannel.Text && row.VerifiedAt is not null;
    }
}