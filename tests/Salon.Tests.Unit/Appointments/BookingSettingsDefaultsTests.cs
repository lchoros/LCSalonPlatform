using Salon.Core.Settings;

namespace Salon.Tests.Unit.Appointments;

/// <summary>ADR 0012 adds the slot step and the buffer to <see cref="BookingSettings"/>; a salon that never saved settings gets these.</summary>
public class BookingSettingsDefaultsTests
{
    [Fact]
    public void Slots_are_every_fifteen_minutes_with_no_buffer_by_default()
    {
        var settings = new BookingSettings();

        settings.SlotStepMinutes.ShouldBe(15);
        settings.BufferAfterMinutes.ShouldBe(0);
        settings.MinNoticeMinutes.ShouldBe(60);
        settings.MaxAdvanceDays.ShouldBe(60);
        settings.OnlineAdvanceDays().ShouldBe(60);
    }

    /// <summary>ADR 0171: a stored number no page would save counts as the nearest one it would.</summary>
    [Theory]
    [InlineData(int.MinValue, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(365, 365)]
    [InlineData(366, 365)]
    [InlineData(int.MaxValue, 365)]
    public void Clients_book_from_one_day_to_the_desks_year_ahead(int stored, int days)
        => new BookingSettings { MaxAdvanceDays = stored }.OnlineAdvanceDays().ShouldBe(days);
}