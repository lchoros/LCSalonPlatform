using System.Security.Cryptography;
using System.Text;

namespace Salon.Web.Features.Appointments.Calendar;

/// <summary>
/// A short stamp of everything a diary page draws (ADR 0147): its view, days and people, each column's working hours,
/// visits and their parts, processing gaps and held times. An open diary asks for it again every half minute and
/// reloads only when it differs, so a visit booked online or at another desk appears by itself. The records print
/// their own values, so a field added to them later is covered without touching this. The stamp is only ever compared
/// with another made for the same salon and address, in the same language, so the culture in the text does not matter.
/// </summary>
public static class CalendarStamp
{
    private const int Length = 16;

    public static string Of(CalendarBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var text = new StringBuilder().AppendLine(board.ToString());
        foreach (var person in board.Staff)
        {
            text.AppendLine(person.ToString());
        }

        foreach (var column in board.Columns)
        {
            text.AppendLine(column.Date.ToString()).AppendLine(column.Staff.ToString());
            Lines(text, column.WorkingRanges);
            Lines(text, column.Blocks);
            Lines(text, column.Kept);
            Lines(text, column.Gaps);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..Length];
    }

    private static void Lines<T>(StringBuilder text, IEnumerable<T> items)
    {
        foreach (var item in items)
        {
            text.AppendLine(item?.ToString());
        }

        text.AppendLine("--");
    }
}