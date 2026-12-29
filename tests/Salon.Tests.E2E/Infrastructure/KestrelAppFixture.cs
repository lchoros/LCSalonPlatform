using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Playwright;
using NodaTime;
using Salon.Core.Appointments;
using Salon.Core.Catalog;
using Salon.Core.Identity;
using Salon.Core.Messaging;
using Salon.Core.Settings;
using Salon.Core.Tenancy;
using Salon.Data;
using Salon.Services.Identity;
using Salon.Services.Seeding;
using Salon.Services.Settings;

namespace Salon.Tests.E2E.Infrastructure;

/// <summary>Starts Salon.Web on a real Kestrel port and a headless Chromium so Playwright can drive the pages.</summary>
public class KestrelAppFixture : IAsyncLifetime, IAsyncDisposable
{
    private readonly WebApplicationFactory<Program> _factory;

    public KestrelAppFixture() => _factory = new HostFactory(ConfigureHost);

    /// <summary>
    /// What a fixture for one feature adds to the host before it starts: a flag that is off for every other class, a
    /// pretend gateway in place of a real one. Nothing by default.
    /// </summary>
    protected virtual void ConfigureHost(IWebHostBuilder builder)
    {
    }

    /// <summary>The host's services, for a derived fixture that arranges its own givens.</summary>
    protected IServiceProvider HostServices => _factory.Services;
    private IPlaywright? _playwright;

    public IBrowser Browser { get; private set; } = null!;

    /// <summary>
    /// A second Chromium that draws classic scrollbars, which headless Chromium hides by default: for walks about what a
    /// scrollbar does to the layout (a page that grows must not shift sideways). Launched on first use.
    /// </summary>
    public async Task<IBrowser> BrowserWithScrollbarsAsync()
        => _browserWithScrollbars ??= await _playwright!.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true, IgnoreDefaultArgs = ["--hide-scrollbars"], Args = ["--force-prefers-reduced-motion"] });

    private IBrowser? _browserWithScrollbars;

    /// <summary>The platform site, e.g. http://127.0.0.1:54321.</summary>
    public string BaseUrl { get; private set; } = string.Empty;

    /// <summary>Every SMS the host "sent" (ADR 0014); the booking test reads the code from here.</summary>
    public RecordingSmsSender Sms => _factory.Services.GetRequiredService<RecordingSmsSender>();

    /// <summary>Every email the host "sent"; nothing reaches an SMTP server.</summary>
    public RecordingEmailSender Emails => _factory.Services.GetRequiredService<RecordingEmailSender>();

    /// <summary>
    /// Removes the salon's client account lines, appointments, status history, phone verifications and clients (in that order, for the foreign
    /// keys), so <see cref="EnsureTenantAsync"/> and <see cref="EnsureDemoStaffAsync"/> can replace services and staff after
    /// a booking run left rows behind. No-op when the salon does not exist yet.
    /// </summary>
    public async Task ClearBookingDataAsync(string slug)
    {
        Guid? tenantId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            tenantId = await db.Tenants.Where(t => t.Slug == slug).Select(t => (Guid?)t.Id).SingleOrDefaultAsync();
        }

        if (tenantId is null)
        {
            return;
        }

        using var tenantScope = _factory.Services.CreateScope();
        tenantScope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var tenantDb = tenantScope.ServiceProvider.GetRequiredService<SalonDbContext>();
        await ClearSalesAsync(tenantDb);
        await tenantDb.ClientAccountEntries.ExecuteDeleteAsync();
        // The salon's own payment methods go after the lines that were paid by them (ADR 0060).
        await tenantDb.SalonPaymentMethods.ExecuteDeleteAsync();
        await tenantDb.CashUps.ExecuteDeleteAsync();
        await tenantDb.AppointmentStatusChanges.ExecuteDeleteAsync();
        await tenantDb.Appointments.ExecuteDeleteAsync();
        await tenantDb.PhoneVerifications.ExecuteDeleteAsync();
        await tenantDb.Clients.ExecuteDeleteAsync();
    }

    /// <summary>
    /// Products on bills point at the account lines and the visits that are about to go (ADR 0037), and so do the stock
    /// lines of their sales: the bill lines are removed and the stock lines let go of their visit. The shelves keep
    /// their totals and their history.
    /// </summary>
    private static async Task ClearSalesAsync(SalonDbContext db)
    {
        await db.VisitProductLines.ExecuteDeleteAsync();
        // So do the lines of sales made at the counter (ADR 0053).
        await db.CounterSaleLines.ExecuteDeleteAsync();
        // Gift vouchers point at the lines of money that sold them (ADR 0057).
        await db.GiftVouchers.ExecuteDeleteAsync();
        // Waiting clients point at the clients, services and staff that are about to go (ADR 0041).
        await db.WaitlistEntries.ExecuteDeleteAsync();
        // Consultation forms point at the clients that are about to go (ADR 0058).
        await db.ConsultationRecords.ExecuteDeleteAsync();
        await db.StockMovements.Where(m => m.AppointmentId != null).ExecuteUpdateAsync(s => s.SetProperty(m => m.AppointmentId, (Guid?)null));
    }

    /// <summary>
    /// Puts a product with a price on the salon's shelf, counted to <paramref name="onHand"/> through the stock service
    /// like the app does. The name should be one no earlier run can have left behind.
    /// </summary>
    public async Task<Guid> AddProductAsync(Guid tenantId, string name, decimal price, int onHand, decimal? cost = null)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var product = new Core.Products.Product { Name = name, RetailPrice = price, CostPrice = cost, Currency = "GBP" };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<Salon.Services.Products.IStockService>().RecordAsync(product.Id, Core.Products.StockMovementKind.Counted, onHand, null, null);
        return product.Id;
    }

    /// <summary>Screenshots land in tests/Salon.Tests.E2E/screenshots so CI can upload them and PRs can attach them.</summary>
    public static string ScreenshotDirectory { get; } =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "screenshots"));

    /// <summary>
    /// The same server addressed as a salon: "{slug}.localhost" resolves to the loopback address in Chromium (and in
    /// Windows and glibc resolvers), so the tenant middleware sees the subdomain exactly as in production.
    /// </summary>
    public string TenantUrl(string slug) => new UriBuilder(BaseUrl) { Host = $"{slug}.localhost" }.Uri.ToString().TrimEnd('/');

    public async Task InitializeAsync()
    {
        // Port 0: xUnit runs test classes in parallel and each class owns a fixture, so two hosts must not share a port.
        _factory.UseKestrel(0);
        _factory.StartServer();
        var addresses = _factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
        BaseUrl = (addresses?.FirstOrDefault() ?? throw new InvalidOperationException("Kestrel did not report an address.")).TrimEnd('/');

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Database.MigrateAsync();
        }

        Directory.CreateDirectory(ScreenshotDirectory);
        _playwright = await Playwright.CreateAsync();
        // Headless by default; set E2E_HEADED=1 to watch the run in a visible browser, E2E_SLOWMO=<ms> to slow each action down.
        var headed = Environment.GetEnvironmentVariable("E2E_HEADED") is "1" or "true";
        var slowMo = float.TryParse(Environment.GetEnvironmentVariable("E2E_SLOWMO"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms) ? ms : (headed ? 400f : 0f);
        // The walks ask for reduced motion (ADR 0092): pages cross-fade for people, and a walk or its screenshot must
        // never catch one mid-fade. Every animation in the stylesheet steps aside for this preference.
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = !headed, SlowMo = slowMo, Args = ["--force-prefers-reduced-motion"] });
    }

    /// <summary>
    /// Makes sure the salon exists (en-GB, GBP, Europe/London unless told otherwise) and that its catalogue holds exactly
    /// <paramref name="services"/>, in the given order. Safe to call repeatedly and after an integration run left other
    /// rows behind: the tenant row is kept, its services are replaced (appointments go first, they hold the services).
    /// </summary>
    public async Task<Guid> EnsureTenantAsync(
        string slug,
        string name,
        IReadOnlyList<(string Name, int Minutes, decimal Price)> services,
        string culture = "en-GB",
        string currency = "GBP")
    {
        Guid tenantId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Slug == slug);
            if (tenant is null)
            {
                tenant = new Tenant
                {
                    Slug = slug,
                    Name = name,
                    TimeZoneId = culture == "pl-PL" ? "Europe/Warsaw" : "Europe/London",
                    Culture = culture,
                    Currency = currency,
                    CreatedAt = SystemClock.Instance.GetCurrentInstant(),
                };
                db.Tenants.Add(tenant);
                await db.SaveChangesAsync();
            }

            tenantId = tenant.Id;
        }

        // A fresh scope with the tenant set before the connection opens, so the filter and RLS setting are both right.
        using (var scope = _factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            await ClearSalesAsync(db);
            await db.ClientAccountEntries.ExecuteDeleteAsync();
            // The salon's own payment methods go after the lines that were paid by them (ADR 0060).
            await db.SalonPaymentMethods.ExecuteDeleteAsync();
            await db.CashUps.ExecuteDeleteAsync();
            // Codes sent to people who asked for the waitlist point at the services that are about to go (ADR 0055).
            await db.PhoneVerifications.ExecuteDeleteAsync();
            db.Appointments.RemoveRange(await db.Appointments.ToListAsync());
            db.Services.RemoveRange(await db.Services.ToListAsync());
            var sortOrder = 0;
            foreach (var (serviceName, minutes, price) in services)
            {
                db.Services.Add(new Service
                {
                    Name = serviceName,
                    // One service says something about itself, so the walks can open "More" (ADR 0094).
                    Description = serviceName == "Cut & blow-dry" ? "A wash, a cut to the shape you want and a blow-dry to finish. Bring a picture if you have one in mind; allow a little longer for very long or very thick hair." : null,
                    Duration = Duration.FromMinutes(minutes),
                    Price = price,
                    Currency = currency,
                    SortOrder = ++sortOrder,
                });
            }

            await db.SaveChangesAsync();
        }

        return tenantId;
    }

    /// <summary>
    /// Replaces the salon's staff with the three demo people of the walks and their rota (ADR 0010), then runs the real
    /// DemoSeeder, which only adds staff, clients and appointments to a salon that has none of each; the salon must be
    /// the demo slug. The walks keep the first three of the demo team (Anna, Tom, Priya) and add them here: the seeder's
    /// own team is six since ADR 0100, and many walks count three columns or three faces. The seeder still adds its
    /// overrides for the people it finds (Anna's price, Priya not cutting hair). Safe to call repeatedly: appointments,
    /// staff and clients left by an earlier run go first, so the demo data is the same every time.
    /// </summary>
    public async Task EnsureDemoStaffAsync(Guid tenantId)
    {
        using (var scope = _factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            // Consultation forms point at the clients that are about to go (ADR 0058).
            await db.ConsultationRecords.ExecuteDeleteAsync();
            db.Appointments.RemoveRange(await db.Appointments.ToListAsync());
            db.StaffMembers.RemoveRange(await db.StaffMembers.ToListAsync());
            db.Clients.RemoveRange(await db.Clients.ToListAsync());
            await db.SaveChangesAsync();
            AddWalkTeam(db);
            await db.SaveChangesAsync();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
        }
    }

    /// <summary>
    /// Anna Kowalska (a colourist, Tuesday to Saturday 10–18), Tom Reed (a barber with a lunch break, weekdays 9–13 and
    /// 14–17) and Priya Shah (Monday, Wednesday and Friday 9–15): the first three of the demo team, exactly as the
    /// seeder makes them.
    /// </summary>
    private static void AddWalkTeam(SalonDbContext db)
    {
        IsoDayOfWeek[] annaDays = [IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday, IsoDayOfWeek.Saturday];
        IsoDayOfWeek[] tomDays = [IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday];
        IsoDayOfWeek[] priyaDays = [IsoDayOfWeek.Monday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Friday];
        var team = new (string Name, string Colour, IsoDayOfWeek[] Days, (int From, int To)[] Hours)[]
        {
            ("Anna Kowalska", "#BE185D", annaDays, [(10, 18)]),
            ("Tom Reed", "#1D4ED8", tomDays, [(9, 13), (14, 17)]),
            ("Priya Shah", "#047857", priyaDays, [(9, 15)]),
        };
        var now = SystemClock.Instance.GetCurrentInstant();
        var sortOrder = 0;
        foreach (var (name, colour, days, hours) in team)
        {
            var member = new Core.Staff.StaffMember { DisplayName = name, Colour = colour, SortOrder = ++sortOrder, CreatedAt = now };
            db.StaffMembers.Add(member);
            var rangeOrder = 0;
            foreach (var day in days)
            {
                foreach (var (from, to) in hours)
                {
                    db.WorkingHours.Add(new Core.Staff.WorkingHours { StaffMemberId = member.Id, Day = day, Start = new LocalTime(from, 0), End = new LocalTime(to, 0), SortOrder = ++rangeOrder });
                }
            }
        }
    }

    /// <summary>
    /// Replaces the salon's services and categories with a catalogue that has categories and variants (ADR 0032). Call
    /// after <see cref="EnsureDemoStaffAsync"/>; pair with <see cref="RemoveCategoriesAsync"/> so later tests find the
    /// salon without categories again.
    /// </summary>
    public async Task SetCatalogueAsync(Guid tenantId, IReadOnlyList<(string Category, string Name, string? VariantGroup, string? VariantLabel, int Minutes, decimal Price)> services)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        db.Appointments.RemoveRange(await db.Appointments.ToListAsync());
        db.Services.RemoveRange(await db.Services.ToListAsync());
        db.ServiceCategories.RemoveRange(await db.ServiceCategories.ToListAsync());
        await db.SaveChangesAsync();

        // A category is a top-level name or "Hair > Women" (ADR 0101): the parent is added first, the subcategory under it.
        var categories = new Dictionary<string, ServiceCategory>(StringComparer.Ordinal);
        ServiceCategory CategoryFor(string path)
        {
            if (categories.TryGetValue(path, out var known))
            {
                return known;
            }

            var (parentName, subcategoryName) = CategoryPath.Parse(path)!.Value;
            var parent = subcategoryName is null ? null : CategoryFor(parentName);
            var category = new ServiceCategory
            {
                Name = subcategoryName ?? parentName,
                ParentId = parent?.Id,
                SortOrder = categories.Values.Count(c => c.ParentId == parent?.Id) + 1,
            };
            categories[path] = category;
            return category;
        }

        foreach (var service in services)
        {
            CategoryFor(service.Category);
        }

        db.ServiceCategories.AddRange(categories.Values);
        var sortOrder = 0;
        foreach (var service in services)
        {
            db.Services.Add(new Service
            {
                Name = service.Name,
                VariantGroup = service.VariantGroup,
                VariantLabel = service.VariantLabel,
                Duration = Duration.FromMinutes(service.Minutes),
                Price = service.Price,
                Currency = "GBP",
                SortOrder = ++sortOrder,
                CategoryId = categories[service.Category].Id,
            });
        }

        await db.SaveChangesAsync();
    }

    /// <summary>Removes every category of the salon; its services stay and become uncategorised.</summary>
    public async Task RemoveCategoriesAsync(Guid tenantId)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        db.ServiceCategories.RemoveRange(await db.ServiceCategories.ToListAsync());
        await db.SaveChangesAsync();
    }

    /// <summary>Sets the share of the price the salon asks for as a deposit on every booking (ADR 0023).</summary>
    public async Task AskForDepositAsync(Guid tenantId, decimal percent)
    {
        using var scope = HostServices.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        var booking = await settings.LoadAsync<BookingSettings>();
        booking.DefaultDepositPercent = percent;
        await settings.SaveAsync(booking);
    }

    /// <summary>A client the salon knows by that number, with a deposit percentage of their own (ADR 0023).</summary>
    public async Task AddClientWithOwnDepositAsync(Guid tenantId, string firstName, string lastName, string phoneE164, decimal percent)
    {
        using var scope = HostServices.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var clients = scope.ServiceProvider.GetRequiredService<Salon.Services.Clients.IClientService>();
        var id = await clients.CreateAsync(new Salon.Services.Clients.CreateClientRequest(firstName, lastName, phoneE164));
        await clients.SetDepositPercentAsync(id, percent);
    }

    /// <summary>
    /// Puts the salon's booking, reminder and cancellation-policy settings back to their defaults. The salon row is shared with whatever ran
    /// before on this database (an integration test may have switched SMS verification off), and a test that walks the
    /// public flow must not depend on that.
    /// </summary>
    public async Task UseDefaultSettingsAsync(Guid tenantId)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var settings = scope.ServiceProvider.GetRequiredService<ISettingService>();
        await settings.SaveAsync(new BookingSettings());
        await settings.SaveAsync(new NotificationSettings());
        await settings.SaveAsync(new CancellationPolicySettings());
        await settings.SaveAsync(new RebookSettings());
        await settings.SaveAsync(new DailySummarySettings());
        await settings.SaveAsync(new Salon.Core.Payments.PaymentMethodSettings());
        await settings.SaveAsync(new PrivacyNoticeSettings());
        await settings.SaveAsync(new LookSettings());
    }

    /// <summary>
    /// Gives the salon a login with exactly this role and password. Any earlier user with the email (left by an
    /// integration run, possibly locked out) is removed first, so the test never depends on what ran before.
    /// </summary>
    public async Task EnsureUserAsync(Guid tenantId, string email, string displayName, Role role, string password)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var normalized = email.ToLowerInvariant();
        db.Users.RemoveRange(await db.Users.Where(u => u.Email == normalized).ToListAsync());
        await db.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<IUserService>().CreateAsync(email, displayName, password, role);
    }

    /// <summary>
    /// A visit three days ago that nobody marked: a new client with <paramref name="firstName"/> and
    /// <paramref name="lastName"/>, the salon's first service and first bookable person, still "booked". Written straight
    /// to the tables because the past has no free slots to book through the service.
    /// </summary>
    public Task<(Guid AppointmentId, Guid ClientId, decimal Price)> AddUnmarkedPastVisitAsync(Guid tenantId, string firstName, string lastName)
        => AddVisitAsync(tenantId, firstName, lastName, -Duration.FromDays(3), deposit: 0m);

    /// <summary>
    /// A booked visit of a new client <paramref name="fromNow"/> away (negative for the past) that asks for
    /// <paramref name="deposit"/>, written straight to the tables. Call after <see cref="EnsureDemoStaffAsync"/>, which
    /// clears earlier visits, so two runs never overlap. The demo data books its own visits into the first free times
    /// from now on, so a time ahead may be taken at some hours of the day: the visit is then moved further away, in
    /// the same direction, until the person is free. A test that needs "a visit coming up" gets one whatever the hour.
    /// </summary>
    public async Task<(Guid AppointmentId, Guid ClientId, decimal Price)> AddVisitAsync(Guid tenantId, string firstName, string lastName, Duration fromNow, decimal deposit, string? email = null, string? phoneE164 = null)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var service = await db.Services.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).FirstAsync();
        var staffId = await db.StaffMembers.AsNoTracking().Where(s => s.IsActive && s.IsBookable).OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();
        var client = new Core.Clients.Client { FirstName = firstName, LastName = lastName, Email = email, Phone = phoneE164, CreatedAt = now, UpdatedAt = now };
        var start = now + fromNow;

        // The same statuses, and the same range, as the exclusion constraint on a person's time.
        var holding = AppointmentStateMachine.Active.ToArray();
        var step = (service.Duration + Duration.FromMinutes(15)) * (fromNow < Duration.Zero ? -1 : 1);
        for (var attempt = 0; attempt < 48; attempt++)
        {
            var end = start + service.Duration;
            if (!await db.Appointments.AnyAsync(a => a.StaffMemberId == staffId && holding.Contains(a.Status) && a.Start < end && a.End > start))
            {
                break;
            }

            start += step;
        }

        var appointment = new Appointment
        {
            TenantId = tenantId,
            ClientId = client.Id,
            StaffMemberId = staffId,
            ServiceId = service.Id,
            Start = start,
            End = start + service.Duration,
            Status = AppointmentStatus.Booked,
            Source = AppointmentSource.Admin,
            PriceAmount = service.Price,
            DepositAmount = deposit,
            Currency = service.Currency,
            DurationMinutes = (int)service.Duration.TotalMinutes,
            CreatedAt = start - Duration.FromDays(1),
            // A client with a number gets the link of their own that every booking has (ADR 0029), for "My bookings" (ADR 0083).
            PublicToken = phoneE164 is null ? null : Core.Booking.PublicBookingToken.Generate(),
        };
        db.Clients.Add(client);
        db.Appointments.Add(appointment);
        db.AppointmentStatusChanges.Add(new AppointmentStatusChange { TenantId = tenantId, AppointmentId = appointment.Id, To = AppointmentStatus.Booked, At = appointment.CreatedAt });
        await db.SaveChangesAsync();
        return (appointment.Id, client.Id, service.Price);
    }

    /// <summary>
    /// A booked visit of a new client that began a minute ago and is still on, with the first person who takes
    /// bookings and is free for it, written straight to the tables. "Somebody is due right now" whatever the hour the
    /// test runs at: a time later today does not exist late in the evening, and <see cref="AddVisitAsync"/> moves a
    /// visit away from now when the first person is busy. Call after <see cref="EnsureDemoStaffAsync"/>.
    /// </summary>
    public async Task<(Guid AppointmentId, string StaffName, string ServiceName, decimal Price)> AddVisitDueNowAsync(Guid tenantId, string firstName, string lastName)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var service = await db.Services.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).FirstAsync();
        var start = now - Duration.FromMinutes(1);
        var end = start + service.Duration;

        // The same statuses, and the same range, as the exclusion constraint on a person's time.
        var holding = AppointmentStateMachine.Active.ToArray();
        var person = await db.StaffMembers.AsNoTracking()
            .Where(s => s.IsActive && s.IsBookable && !db.Appointments.Any(a => a.StaffMemberId == s.Id && holding.Contains(a.Status) && a.Start < end && a.End > start))
            .OrderBy(s => s.SortOrder)
            .Select(s => new { s.Id, s.DisplayName })
            .FirstAsync();
        var client = new Core.Clients.Client { FirstName = firstName, LastName = lastName, CreatedAt = now, UpdatedAt = now };
        var appointment = new Appointment
        {
            TenantId = tenantId,
            ClientId = client.Id,
            StaffMemberId = person.Id,
            ServiceId = service.Id,
            Start = start,
            End = end,
            Status = AppointmentStatus.Booked,
            Source = AppointmentSource.Admin,
            PriceAmount = service.Price,
            Currency = service.Currency,
            DurationMinutes = (int)service.Duration.TotalMinutes,
            CreatedAt = start - Duration.FromDays(1),
        };
        db.Clients.Add(client);
        db.Appointments.Add(appointment);
        db.AppointmentStatusChanges.Add(new AppointmentStatusChange { TenantId = tenantId, AppointmentId = appointment.Id, To = AppointmentStatus.Booked, At = appointment.CreatedAt });
        await db.SaveChangesAsync();
        return (appointment.Id, person.DisplayName, service.Name, service.Price);
    }

    /// <summary>
    /// A freed time kept for a waiting client (ADR 0065), as a given: the salon texts its waiting clients at any hour
    /// and keeps freed times for them; the client is on the waitlist for the first service; somebody else's visit, at
    /// the first time that can be booked from the day after tomorrow, was cancelled; and the service that offers
    /// freed times has just run for it. Returns the address in the client's text and the time that is kept.
    /// </summary>
    public async Task<(string LinkPath, Instant Start, string ServiceName)> KeepFreedTimeAsync(Guid tenantId, string firstName, string lastName, string phone)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<SalonDbContext>();
        var settings = services.GetRequiredService<ISettingService>();
        var booking = await settings.LoadAsync<BookingSettings>();
        booking.TellWaitlistWhenFreed = true;
        await settings.SaveAsync(booking);

        // No quiet hours, so the test does not depend on the hour it runs at.
        var notifications = await settings.LoadAsync<NotificationSettings>();
        (notifications.QuietHoursStartMinute, notifications.QuietHoursEndMinute) = (0, 0);
        await settings.SaveAsync(notifications);

        var now = SystemClock.Instance.GetCurrentInstant();
        var service = await db.Services.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).FirstAsync();
        var staffId = await db.StaffMembers.AsNoTracking().Where(s => s.IsActive && s.IsBookable).OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();
        var waiting = new Core.Clients.Client { FirstName = firstName, LastName = lastName, Phone = phone, CreatedAt = now, UpdatedAt = now };
        var gaveUp = new Core.Clients.Client { FirstName = "Gave", LastName = "Up" + lastName, CreatedAt = now, UpdatedAt = now };
        db.Clients.AddRange(waiting, gaveUp);
        await db.SaveChangesAsync();
        var added = await services.GetRequiredService<Salon.Services.Appointments.IWaitlistService>()
            .AddAsync(new Salon.Services.Appointments.WaitlistRequest(waiting.Id, service.Id, null, null, null, null), null);
        added.ShouldBe(Salon.Services.Appointments.WaitlistAddOutcome.Added);

        var zone = DateTimeZoneProviders.Tzdb["Europe/London"];
        var from = now.InZone(zone).Date.PlusDays(2);
        var slot = (await services.GetRequiredService<Salon.Services.Availability.IAvailabilityService>().GetSlotsAsync(service.Id, staffId, from, from.PlusDays(14)))[0];
        var cancelled = new Appointment
        {
            TenantId = tenantId,
            ClientId = gaveUp.Id,
            StaffMemberId = staffId,
            ServiceId = service.Id,
            Start = slot.Start,
            End = slot.Start + service.Duration,
            Status = AppointmentStatus.CancelledByClient,
            Source = AppointmentSource.Online,
            PriceAmount = service.Price,
            Currency = service.Currency,
            DurationMinutes = (int)service.Duration.TotalMinutes,
            CreatedAt = now - Duration.FromDays(1),
            CancelledAt = now,
        };
        db.Appointments.Add(cancelled);
        await db.SaveChangesAsync();

        var offers = services.GetRequiredService<Salon.Services.Appointments.IWaitlistOfferService>();
        (await offers.OfferFreedTimeAsync(cancelled.Id, now)).ShouldBe(Salon.Services.Appointments.WaitlistOfferOutcome.Told);
        var token = await db.WaitlistOffers.AsNoTracking().Where(o => o.FreedByAppointmentId == cancelled.Id).Select(o => o.Token).SingleAsync();
        return ("/w/" + token, slot.Start, service.Name);
    }

    /// <summary>
    /// Says what became of a visit, written straight to the table: for a visit in the past whose outcome a test needs
    /// as a given, not as something to click through.
    /// </summary>
    public async Task SetVisitStatusAsync(Guid tenantId, Guid appointmentId, AppointmentStatus status)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        await db.Appointments.Where(a => a.Id == appointmentId).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status));
    }

    /// <summary>
    /// Runs <paramref name="act"/> with the salon's services, the tenant set before anything opens the database: for a
    /// walk that needs a setting or the salon's details in a known state.
    /// </summary>
    public async Task InTenantAsync(Guid tenantId, Func<IServiceProvider, Task> act)
    {
        ArgumentNullException.ThrowIfNull(act);
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        await act(scope.ServiceProvider);
    }

    /// <summary>
    /// Delivers the events waiting in the outbox, as the scheduled task would (jobs are off in the test host): the
    /// confirmation of a booking that was just made, for a walk that reads it from the recording sender. Batch after
    /// batch until none is due: earlier walks leave their events undelivered, oldest first, and one batch would stop
    /// short of the booking just made.
    /// </summary>
    public async Task DispatchEventsAsync()
    {
        for (var pass = 0; pass < 50; pass++)
        {
            using var scope = _factory.Services.CreateScope();
            if (await scope.ServiceProvider.GetRequiredService<Salon.Services.Events.IOutboxDispatcher>().DispatchPendingAsync() == 0)
            {
                return;
            }
        }
    }

    /// <summary>The name of the salon's first person who takes bookings, as a diary file from the old system would write it.</summary>
    public async Task<string> FirstStaffNameAsync(Guid tenantId)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        return await db.StaffMembers.AsNoTracking().Where(s => s.IsActive && s.IsBookable).OrderBy(s => s.SortOrder).Select(s => s.DisplayName).FirstAsync();
    }

    /// <summary>The salon's earliest active appointment that has not started yet (the demo seed books a few over the coming days).</summary>
    public async Task<(Guid Id, Instant Start, Guid StaffMemberId)> FirstUpcomingAppointmentAsync(Guid tenantId)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var now = SystemClock.Instance.GetCurrentInstant();
        var active = AppointmentStateMachine.Active.ToArray();
        var appointment = await db.Appointments.AsNoTracking()
            .Where(a => active.Contains(a.Status) && a.Start > now)
            .OrderBy(a => a.Start)
            .Select(a => new { a.Id, a.Start, a.StaffMemberId })
            .FirstOrDefaultAsync();
        appointment.ShouldNotBeNull("the demo seed left no upcoming appointment");
        return (appointment.Id, appointment.Start, appointment.StaffMemberId);
    }

    public async Task DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        if (_browserWithScrollbars is not null)
        {
            await _browserWithScrollbars.DisposeAsync();
        }

        _playwright?.Dispose();
        await _factory.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private sealed class HostFactory : WebApplicationFactory<Program>
    {
        private readonly Action<IWebHostBuilder> _configureHost;

        public HostFactory(Action<IWebHostBuilder> configureHost)
        {
            Environment.SetEnvironmentVariable(
                "ConnectionStrings__Default",
                Environment.GetEnvironmentVariable("ConnectionStrings__Test")
                ?? "Host=localhost;Port=5432;Database=salon_test;Username=postgres;Password=postgres");
            Environment.SetEnvironmentVariable("Database__MigrateOnStartup", "false");
            Environment.SetEnvironmentVariable("Jobs__Enabled", "false");
            // Slices behind a flag (CLAUDE.md Tier 1) are on in the E2E host.
            Environment.SetEnvironmentVariable("Features__ClientImport", "true");
            Environment.SetEnvironmentVariable("Features__SignUp", "true");
            Environment.SetEnvironmentVariable("Features__ClientPortal", "true");
            Environment.SetEnvironmentVariable("Features__SeveralServices", "true");
            _configureHost = configureHost;
        }

        // UseStaticWebAssets maps the build-time content roots (including the pre-compressed css/app.css.gz under obj/);
        // without it MapStaticAssets answers a gzip request with an empty body and the browser renders an unstyled page.
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing").UseStaticWebAssets();
            // The browser test reads the SMS code the way a client reads their phone (ADR 0014): from the recording sender.
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ISmsSender>();
                services.AddSingleton<RecordingSmsSender>();
                services.AddSingleton<ISmsSender>(sp => sp.GetRequiredService<RecordingSmsSender>());
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<RecordingEmailSender>();
                services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<RecordingEmailSender>());
            });

            // The older walks sign in with a texted code, so that sign-in stays open here; a salon has it closed (ADR 0140)
            // and EmailSignInAppFixture closes it again for the walk that signs in by the emailed link.
            builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:TextSignIn"] = "true" }));
            // The walks read codes from the pretend phone, so text codes stay on here; a salon has them off (ADR 0149) and
            // EmailCodesAppFixture switches them off again for the walk that reads the code from an email.
            builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Features:TextCodes"] = "true" }));

            // Last, so a fixture for one feature has the final word (ADR 0082: the Stripe flag and its pretend gateway).
            _configureHost(builder);
        }
    }
}