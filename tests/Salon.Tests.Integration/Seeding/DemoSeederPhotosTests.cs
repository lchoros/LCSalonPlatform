using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Salon.Core.Pictures;
using Salon.Data;
using Salon.Services.Seeding;
using Salon.Tests.Integration.Infrastructure;

namespace Salon.Tests.Integration.Seeding;

/// <summary>
/// The demo pictures of ADR 0100: a person or a service of a fresh demo salon gets the picture whose file has its name
/// (<see cref="DemoPhotoNames"/>), options of one service the picture named after their title, through the same rules
/// as an upload; no file means no picture; and a demo salon that already exists is never given any, except the faces
/// of a team the seed adds to it. The pictures come from a source the test hands the seeder, with a JPEG made here.
/// </summary>
[Collection(SharedDatabase.Name)]
public class DemoSeederPhotosTests(SalonWebApplicationFactory factory) : IAsyncLifetime
{
    private static readonly byte[] Jpeg = TinyJpeg();

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_fresh_demo_salon_gets_the_pictures_whose_files_are_there_and_nobody_else_does()
    {
        var source = new FakePhotoSource(new Dictionary<string, byte[]>
        {
            ["staff-anna-kowalska.jpg"] = Jpeg,
            ["staff-grace-okafor.jpg"] = Jpeg,
            // Not a picture: the seed goes on without it, as an upload would be refused.
            ["staff-tom-reed.jpg"] = Encoding.UTF8.GetBytes("not a picture at all"),
            ["service-brows04-brows-lamination.jpg"] = Jpeg,
            // The title the six Keratin options share: one file serves them all.
            ["service-hair-women-14-keratin.jpg"] = Jpeg,
            ["service-a-service-the-demo-does-not-have.jpg"] = Jpeg,
        });

        (await SeedAsync(source)).ShouldBeTrue();

        var tenantId = await TenantIdAsync();
        var (faces, pictures) = await PhotosAsync(tenantId);
        faces.Keys.Order(StringComparer.Ordinal).ToList().ShouldBe(["Anna Kowalska", "Grace Okafor"], customMessage: "Tom's file was not a picture; the other three have none");
        faces.Values.ShouldAllBe(p => p.ContentType == PictureRules.Jpeg && p.Bytes.SequenceEqual(Jpeg));
        pictures.Keys.Count(name => name.StartsWith("HAIR WOMEN 14: Keratin", StringComparison.Ordinal)).ShouldBe(6);
        pictures.Keys.Where(name => !name.StartsWith("HAIR WOMEN 14: Keratin", StringComparison.Ordinal)).ShouldBe(["BROWS04: Brows Lamination"]);
        pictures.Values.ShouldAllBe(p => p.ContentType == PictureRules.Jpeg && p.Bytes.SequenceEqual(Jpeg));
        source.Asked.ShouldContain("staff-ella-morgan.jpg");
        source.Asked.ShouldContain("service-hair-men-17-haircut-scissors.jpg");
        source.Asked.ShouldContain("service-hair-women-14-keratin-amazon-grape-apple-botox-medium-hair.jpg", customMessage: "an option is looked for under its own name first");
    }

    [Fact]
    public async Task Without_any_file_nobody_gets_a_picture()
    {
        (await SeedAsync(new FakePhotoSource(new Dictionary<string, byte[]>()))).ShouldBeTrue();

        var (faces, pictures) = await PhotosAsync(await TenantIdAsync());
        faces.ShouldBeEmpty();
        pictures.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_existing_demo_salon_is_not_given_pictures_but_a_team_the_seed_adds_gets_its_faces()
    {
        (await SeedAsync(new FakePhotoSource(new Dictionary<string, byte[]>()))).ShouldBeTrue();
        var tenantId = await TenantIdAsync();
        var everything = new FakePhotoSource(new Dictionary<string, byte[]>
        {
            ["staff-anna-kowalska.jpg"] = Jpeg,
            ["service-brows04-brows-lamination.jpg"] = Jpeg,
        });

        (await SeedAsync(everything)).ShouldBeFalse("the tenant already existed");
        var (faces, pictures) = await PhotosAsync(tenantId);
        faces.ShouldBeEmpty("the salon's own people are its own");
        pictures.ShouldBeEmpty("the salon's own services are its own");

        // A salon with no staff at all gets the demo team, and the team comes with its faces.
        await using (var scope = factory.CreateTenantScope(tenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
            db.Appointments.RemoveRange(await db.Appointments.ToListAsync()); // appointments hold their staff member (Restrict)
            db.StaffMembers.RemoveRange(await db.StaffMembers.ToListAsync());
            await db.SaveChangesAsync();
        }

        (await SeedAsync(everything)).ShouldBeFalse();
        (faces, pictures) = await PhotosAsync(tenantId);
        faces.Keys.ShouldBe(["Anna Kowalska"]);
        pictures.ShouldBeEmpty();
    }

    /// <summary>
    /// The smallest baseline JPEG there is, written byte by byte: one 8 × 8 grey block (a single quantisation table of
    /// ones, one Huffman code each for "no change" and "end of block"). A real picture by its first bytes and as a whole.
    /// </summary>
    private static byte[] TinyJpeg()
    {
        byte[] quantisation = [0xFF, 0xDB, 0x00, 0x43, 0x00, .. Enumerable.Repeat((byte)1, 64)];
        byte[] frame = [0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x08, 0x00, 0x08, 0x01, 0x01, 0x11, 0x00];
        byte[] dcTable = [0xFF, 0xC4, 0x00, 0x14, 0x00, 0x01, .. new byte[15], 0x00];
        byte[] acTable = [0xFF, 0xC4, 0x00, 0x14, 0x10, 0x01, .. new byte[15], 0x00];
        byte[] scan = [0xFF, 0xDA, 0x00, 0x08, 0x01, 0x01, 0x00, 0x00, 0x3F, 0x00];
        // Two one-bit codes ("no change", "end of block") and the rest of the byte filled with ones.
        byte[] data = [0b0011_1111];
        return [0xFF, 0xD8, .. quantisation, .. frame, .. dcTable, .. acTable, .. scan, .. data, 0xFF, 0xD9];
    }

    private async Task<bool> SeedAsync(IDemoPhotoSource source)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await ActivatorUtilities.CreateInstance<DemoSeeder>(scope.ServiceProvider, source).SeedAsync();
    }

    private async Task<Guid> TenantIdAsync()
    {
        await using var scope = factory.CreateTenantScope(null);
        return (await scope.ServiceProvider.GetRequiredService<SalonDbContext>().Tenants.AsNoTracking().SingleAsync(t => t.Slug == DemoSeeder.Slug)).Id;
    }

    /// <summary>The faces by the person's name and the service pictures by the service's name.</summary>
    private async Task<(Dictionary<string, (string ContentType, byte[] Bytes)> Faces, Dictionary<string, (string ContentType, byte[] Bytes)> Pictures)> PhotosAsync(Guid tenantId)
    {
        await using var scope = factory.CreateTenantScope(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<SalonDbContext>();
        var people = await db.StaffMembers.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.DisplayName);
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name);
        var faces = await db.StaffPhotos.AsNoTracking().ToListAsync();
        var pictures = await db.ServicePhotos.AsNoTracking().ToListAsync();
        return (
            faces.ToDictionary(p => people[p.StaffMemberId], p => (p.ContentType, p.Bytes)),
            pictures.ToDictionary(p => services[p.ServiceId], p => (p.ContentType, p.Bytes)));
    }

    /// <summary>The pictures by file name, and every name the seed asked for.</summary>
    private sealed class FakePhotoSource(Dictionary<string, byte[]> files) : IDemoPhotoSource
    {
        public List<string> Asked { get; } = [];

        public byte[]? Find(string fileName)
        {
            Asked.Add(fileName);
            return files.GetValueOrDefault(fileName);
        }
    }
}