using Salon.Core.Cqrs;
using Salon.Services.Settings;

namespace Salon.Web.Features.Settings.SalonLogo;

/// <summary>
/// Puts the salon's logo in place, replacing the one there was (ADR 0132). Only the bytes travel: the file's name and the
/// type the browser claimed are left at the door, and the service judges the content by its first bytes.
/// </summary>
/// <param name="Content">The file as uploaded; empty when none was chosen.</param>
public sealed record SetSalonLogoCommand(ReadOnlyMemory<byte> Content) : ICommand<SalonLogoOutcome>;

/// <summary>Deletes the salon's logo (ADR 0132). False when there was none.</summary>
public sealed record RemoveSalonLogoCommand : ICommand<bool>;

/// <summary>Runs inside the pipeline's transaction (ADR 0003), which is what makes two uploads queue up.</summary>
public sealed class SetSalonLogoHandler(ISalonLogoService logos) : IRequestHandler<SetSalonLogoCommand, SalonLogoOutcome>
{
    public Task<SalonLogoOutcome> HandleAsync(SetSalonLogoCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return logos.SetAsync(request.Content, cancellationToken);
    }
}

public sealed class RemoveSalonLogoHandler(ISalonLogoService logos) : IRequestHandler<RemoveSalonLogoCommand, bool>
{
    public Task<bool> HandleAsync(RemoveSalonLogoCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return logos.RemoveAsync(cancellationToken);
    }
}