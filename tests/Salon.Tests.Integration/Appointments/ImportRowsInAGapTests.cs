using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Import;
using Salon.Core.Staff;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Appointments;
using Salon.Services.Appointments.Import;
using Salon.Tests.Integration.Clients;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Appointments;

/// <summary>
/// ADR 0135 step 6, second half: the diary file (ADR 0067) brings over a visit that sits in another visit's processing
/// gap, as the old system's own diary holds it, instead of leaving it out as a clash. A clash is a clash of staff time:
/// the active parts of each visit. Anna works every day 09:00–17:00; a colour takes 3 hours with a gap of an hour after
/// the first hour (10:00 gives 10:00–11:00, gap 11:00–12:00, 12:00–13:00); a cut takes 30 minutes. Sarah, Olivia and
/// Maya are clients; the visits are a few days ahead.
/// </summary>
[Collection(SharedDatabase.Name)]
public class ImportRowsInAGapTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private const string SarahPhone = "+447700900111";
    private const string OliviaPhone = "+447700900222";
    private const string MayaPhone = "+447700900333";
    private static readonly DateTimeZone London = DateTimeZoneProviders.Tzdb["Europe/London"];
    private static readonly LocalDate Day = SystemClock.Instance.GetCurrentInstant().InZone(London).Date.PlusDays(3);

    private Tenant _tenant = null!;
    private Guid _anna;
    private Guid _colour;
    private Guid _sarah;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _tenant = await factory.CreateTenantAsync("gap-import");
        await using (var scope = factory.CreateTenantScope(_tenant.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var now = SystemClock.Instance.GetCurrentInstant();
            var anna = new StaffMember { DisplayName = "Anna", SortOrder = 1, CreatedAt = now };
            db.StaffMembers.Add(anna);
            foreach (var day in WorkingHoursRules.Week)
            {
                db.WorkingHours.Add(new WorkingHours { StaffMemberId = anna.Id, Day = day, Start = new LocalTime(9, 0), End = new LocalTime(17, 0) });
            }

            var colour = new Service { Name = "Colour", Duration = Duration.FromMinutes(180), Price = 90m, Currency = "GBP", SortOrder = 1, ProcessingMinutes = 60, ProcessingStartsAfterMinutes = 60 };
            var cut = new Service { Name = "Cut", Duration = Duration.FromMinutes(30), Price = 20m, Currency = "GBP", SortOrder = 2 };
            db.Services.AddRange(colour, cut);
            await db.SaveChangesAsync();
            (_anna, _colour) = (anna.Id, colour.Id);
        }

        _sarah = await VisitSeed.ClientAsync(factory, _tenant.Id, "Sarah", "Smith", SarahPhone);
        await VisitSeed.ClientAsync(factory, _tenant.Id, "Olivia", "Brown", OliviaPhone);
        await VisitSeed.ClientAsync(factory, _tenant.Id, "Maya", "Green", MayaPhone);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_row_inside_the_gap_of_a_visit_in_the_diary_is_brought_over()
    {
        await BookColourForSarahAsync(At(10, 0));

        var preview = await PreviewAsync(Csv($"{D(Day)},11:00,,Olivia Brown,,Cut,Anna,,"));

        preview.NewCount.ShouldBe(1, string.Join(", ", preview.Rows.SelectMany(r => r.Problems)));
        var result = await CommitAsync(preview);
        result.Added.ShouldBe(1);
        (await VisitsAsync()).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_row_over_a_busy_part_is_still_left_out()
    {
        await BookColourForSarahAsync(At(10, 0));

        var preview = await PreviewAsync(Csv(
            $"{D(Day)},10:30,,Olivia Brown,,Cut,Anna,,",
            $"{D(Day)},11:45,,Maya Green,,Cut,Anna,,"));

        preview.NewCount.ShouldBe(0);
        preview.Rows.ShouldAllBe(r => r.Problems.Contains(AppointmentImportProblem.ClashesWithDiary));
    }

    [Fact]
    public async Task Two_colours_woven_together_in_one_file_are_both_brought_over()
    {
        // The old system's diary: Sarah's second part sits in Olivia's gap, Olivia's first part in Sarah's.
        var preview = await PreviewAsync(Csv(
            $"{D(Day)},10:00,,Sarah Smith,,Colour,Anna,,",
            $"{D(Day)},11:00,,Olivia Brown,,Colour,Anna,,"));

        preview.NewCount.ShouldBe(2, string.Join(", ", preview.Rows.SelectMany(r => r.Problems)));
        (await CommitAsync(preview)).Added.ShouldBe(2);
        var visits = await VisitsAsync();
        visits.Select(v => (v.GapStart, v.GapEnd)).ShouldBe(
        [
            ((Instant?)At(11, 0), (Instant?)At(12, 0)),
            ((Instant?)At(12, 0), (Instant?)At(13, 0)),
        ]);
    }

    [Fact]
    public async Task A_row_whose_own_gap_holds_a_visit_in_the_diary_is_brought_over()
    {
        await InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_sarah, _anna, CutId(sp), At(11, 15), AppointmentSource.Admin)));

        var preview = await PreviewAsync(Csv($"{D(Day)},10:00,,Olivia Brown,,Colour,Anna,,"));

        preview.NewCount.ShouldBe(1, string.Join(", ", preview.Rows.SelectMany(r => r.Problems)));
    }

    [Fact]
    public async Task Two_rows_in_the_same_gap_that_overlap_each_other_clash_in_the_file()
    {
        var preview = await PreviewAsync(Csv(
            $"{D(Day)},10:00,,Sarah Smith,,Colour,Anna,,",
            $"{D(Day)},11:00,,Olivia Brown,,Cut,Anna,,",
            $"{D(Day)},11:15,,Maya Green,,Cut,Anna,,"));

        preview.NewCount.ShouldBe(2);
        preview.Rows[^1].Problems.ShouldBe([AppointmentImportProblem.ClashesInFile]);
    }

    private Task<Appointment> BookColourForSarahAsync(Instant start)
        => InTenantAsync(sp => sp.GetRequiredService<IBookingService>().BookAsync(
            new BookAppointmentRequest(_sarah, _anna, _colour, start, AppointmentSource.Admin)));

    private static Guid CutId(IServiceProvider sp)
        => sp.GetRequiredService<SalonDbContext>().Services.AsNoTracking().Single(s => s.Name == "Cut").Id;

    private static string D(LocalDate day) => day.ToString("dd/MM/yyyy", null);

    private static Instant At(int hour, int minute) => London.AtStrictly(Day + new LocalTime(hour, minute)).ToInstant();

    private static string Csv(params string[] rows) => "Date,Start time,End time,Client,Phone,Service,Staff,Price,Status\n" + string.Join('\n', rows) + "\n";

    private async Task<AppointmentImportPreview> PreviewAsync(string csv)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        var imports = scope.ServiceProvider.GetRequiredService<IAppointmentImportService>();
        var parsed = scope.ServiceProvider.GetRequiredService<IAppointmentImportProvider>().Parse(Encoding.UTF8.GetBytes(csv), await imports.FirstDayAsync());
        parsed.IsSuccess.ShouldBeTrue(parsed.FileError?.ToString() ?? parsed.Error?.ToString());
        return await imports.PreviewAsync(parsed, "diary.csv");
    }

    /// <summary>In a transaction, as the request pipeline runs every command; the database's own rule has the last word.</summary>
    private async Task<AppointmentImportResult> CommitAsync(AppointmentImportPreview preview)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        await using var transaction = await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Database.BeginTransactionAsync();
        var result = await scope.ServiceProvider.GetRequiredService<IAppointmentImportService>().CommitAsync(preview, null);
        await transaction.CommitAsync();
        return result;
    }

    private Task<List<Appointment>> VisitsAsync()
        => InTenantAsync(sp => sp.GetRequiredService<SalonDbContext>().Appointments.AsNoTracking().OrderBy(a => a.Start).ToListAsync());

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.CreateTenantScope(_tenant.Id);
        return await action(scope.ServiceProvider);
    }
}