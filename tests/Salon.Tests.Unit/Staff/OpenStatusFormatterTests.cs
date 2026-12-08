using System.Globalization;
using NodaTime;
using Salon.Core.Staff;
using Salon.Services.Formatting;
using Salon.Services.Localization;

namespace Salon.Tests.Unit.Staff;

/// <summary>
/// "Open now" on the salon's "About us" page (ADR 0108): the line a client reads, worked out from the usual week at the
/// salon's local time. The words are the en-GB resources; the page's integration tests check the real files.
/// </summary>
public class OpenStatusFormatterTests
{
    /// <summary>Tom weekdays 09:00–17:00, Anna Tuesday to Saturday 09:30–18:00; nobody on Sunday.</summary>
    private static readonly IReadOnlyList<OpeningDay> Week = OpeningHours.Week(
    [
        .. WorkingHoursRules.Week.Take(5).Select(day => Row(day, 9, 0, 17, 0)),
        .. WorkingHoursRules.Week.Skip(1).Take(5).Select(day => Row(day, 9, 30, 18, 0)),
    ]);

    [Theory]
    // Tuesday 8 December 2026 at noon: open until Anna leaves.
    [InlineData(8, 12, 0, "Open now · closes 18:00")]
    // Monday, Tom alone: closes when he leaves.
    [InlineData(7, 16, 59, "Open now · closes 17:00")]
    // Tuesday, a quarter to nine: later the same day.
    [InlineData(8, 8, 45, "Closed now · opens at 09:00")]
    // Tuesday at six, the minute Anna leaves: Wednesday morning.
    [InlineData(8, 18, 0, "Closed now · opens Wed 09:00")]
    // Saturday at six: Sunday is closed, so Monday.
    [InlineData(12, 18, 0, "Closed now · opens Mon 09:00")]
    // Across midnight into the closed Sunday, and all through it.
    [InlineData(12, 23, 59, "Closed now · opens Mon 09:00")]
    [InlineData(13, 0, 0, "Closed now · opens Mon 09:00")]
    [InlineData(13, 12, 0, "Closed now · opens Mon 09:00")]
    // Just after midnight on Monday: later the same day.
    [InlineData(14, 0, 5, "Closed now · opens at 09:00")]
    // Saturday before Anna starts: Saturday has her alone.
    [InlineData(12, 9, 0, "Closed now · opens at 09:30")]
    public void The_line_says_open_or_closed_and_when_that_changes(int day, int hour, int minute, string expected)
    {
        var state = OpeningHours.At(Week, new LocalDateTime(2026, 12, day, hour, minute)).ShouldNotBeNull();

        state.ToOpenStatus(new EnglishWords()).ShouldBe(expected);
    }

    private static WorkingHours Row(IsoDayOfWeek day, int startHour, int startMinute, int endHour, int endMinute)
        => new() { StaffMemberId = Guid.Empty, Day = day, Start = new LocalTime(startHour, startMinute), End = new LocalTime(endHour, endMinute) };

    /// <summary>The en-GB words of the status line and the short weekdays, nothing else.</summary>
    private sealed class EnglishWords : ILocalizationService
    {
        private static readonly Dictionary<string, string> Words = new(StringComparer.Ordinal)
        {
            ["Booking.About.OpenNow"] = "Open now · closes {0}",
            ["Booking.About.OpensToday"] = "Closed now · opens at {0}",
            ["Booking.About.OpensOn"] = "Closed now · opens {0} {1}",
            ["Common.DayShort.Monday"] = "Mon",
            ["Common.DayShort.Tuesday"] = "Tue",
            ["Common.DayShort.Wednesday"] = "Wed",
            ["Common.DayShort.Thursday"] = "Thu",
            ["Common.DayShort.Friday"] = "Fri",
            ["Common.DayShort.Saturday"] = "Sat",
            ["Common.DayShort.Sunday"] = "Sun",
        };

        public IReadOnlyCollection<string> Cultures => ["en-GB"];

        public string Get(string key) => Words.GetValueOrDefault(key, key);

        public string Get(string key, string culture) => Get(key);

        public string Format(string key, params object?[] args) => string.Format(CultureInfo.InvariantCulture, Get(key), args);

        public bool Exists(string key, string culture) => Words.ContainsKey(key);
    }
}