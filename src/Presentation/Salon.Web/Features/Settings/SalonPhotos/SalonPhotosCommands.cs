using Salon.Core.Cqrs;
using Salon.Core.Settings;
using Salon.Services.Settings;

namespace Salon.Web.Features.Settings.SalonPhotos;

/// <summary>
/// Adds a photo at the end of the salon's gallery (ADR 0117). Only the bytes and the description travel: the file's name
/// and the type the browser claimed are left at the door, and the service judges the content by its first bytes.
/// </summary>
/// <param name="Content">The file as uploaded; empty when none was chosen.</param>
/// <param name="Description">What the photo shows; its alt text on the page.</param>
public sealed record AddSalonPhotoCommand(ReadOnlyMemory<byte> Content, string? Description) : ICommand<SalonPhotoOutcome>;

/// <summary>
/// Changes a photo's description, its alt text (ADR 0117, follow-up 2026-12-09). The bytes, the place and the version
/// stay. <see cref="SalonPhotoOutcome.NoSuchPhoto"/> when the salon has no such photo.
/// </summary>
public sealed record DescribeSalonPhotoCommand(Guid PhotoId, string? Description) : ICommand<SalonPhotoOutcome>;

/// <summary>Moves a photo one place up or down (ADR 0117). False when the salon has no such photo.</summary>
public sealed record MoveSalonPhotoCommand(Guid PhotoId, SalonPhotoMove Move) : ICommand<bool>;

/// <summary>Deletes a photo of the salon (ADR 0117). False when the salon has no such photo.</summary>
public sealed record RemoveSalonPhotoCommand(Guid PhotoId) : ICommand<bool>;

/// <summary>Runs inside the pipeline's transaction (ADR 0003), which is what makes two uploads queue up behind the limit.</summary>
public sealed class AddSalonPhotoHandler(ISalonPhotoService photos) : IRequestHandler<AddSalonPhotoCommand, SalonPhotoOutcome>
{
    public Task<SalonPhotoOutcome> HandleAsync(AddSalonPhotoCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return photos.AddAsync(request.Content, request.Description, cancellationToken);
    }
}

public sealed class DescribeSalonPhotoHandler(ISalonPhotoService photos) : IRequestHandler<DescribeSalonPhotoCommand, SalonPhotoOutcome>
{
    public Task<SalonPhotoOutcome> HandleAsync(DescribeSalonPhotoCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return photos.DescribeAsync(request.PhotoId, request.Description, cancellationToken);
    }
}

public sealed class MoveSalonPhotoHandler(ISalonPhotoService photos) : IRequestHandler<MoveSalonPhotoCommand, bool>
{
    public Task<bool> HandleAsync(MoveSalonPhotoCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return photos.MoveAsync(request.PhotoId, request.Move, cancellationToken);
    }
}

public sealed class RemoveSalonPhotoHandler(ISalonPhotoService photos) : IRequestHandler<RemoveSalonPhotoCommand, bool>
{
    public Task<bool> HandleAsync(RemoveSalonPhotoCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return photos.RemoveAsync(request.PhotoId, cancellationToken);
    }
}