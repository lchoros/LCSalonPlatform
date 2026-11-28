using Salon.Core.Cqrs;
using Salon.Services.Catalog;

namespace Salon.Web.Features.Catalog.SetServicePhoto;

/// <summary>
/// Puts a picture in place of whatever the service had (ADR 0100). Only the bytes travel: the file's name and the type
/// the browser claimed are left at the door, and the service judges the content by its first bytes.
/// </summary>
/// <param name="ServiceId">Whose picture it is; a service of another salon is not found.</param>
/// <param name="Content">The file as uploaded; empty when none was chosen.</param>
public sealed record SetServicePhotoCommand(Guid ServiceId, ReadOnlyMemory<byte> Content) : ICommand<ServicePhotoOutcome>;

/// <summary>Deletes the service's picture (ADR 0100). False when the salon has no such service.</summary>
public sealed record RemoveServicePhotoCommand(Guid ServiceId) : ICommand<bool>;

/// <summary>Runs inside the pipeline's transaction (ADR 0003), which is what makes two uploads for one service queue up.</summary>
public sealed class SetServicePhotoHandler(IServicePhotoService photos) : IRequestHandler<SetServicePhotoCommand, ServicePhotoOutcome>
{
    public Task<ServicePhotoOutcome> HandleAsync(SetServicePhotoCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return photos.SetAsync(request.ServiceId, request.Content, cancellationToken);
    }
}

public sealed class RemoveServicePhotoHandler(IServicePhotoService photos) : IRequestHandler<RemoveServicePhotoCommand, bool>
{
    public Task<bool> HandleAsync(RemoveServicePhotoCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return photos.RemoveAsync(request.ServiceId, cancellationToken);
    }
}