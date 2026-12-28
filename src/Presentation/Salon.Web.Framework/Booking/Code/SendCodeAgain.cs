using Microsoft.AspNetCore.Mvc;
using Salon.Core.Booking;
using Salon.Core.Cqrs;
using Salon.Services.Booking;
using Salon.Web.Framework.ClientPortal;
using Salon.Web.Framework.Controllers;

namespace Salon.Web.Framework.Booking.Code;

/// <summary>What a code page may offer under its form (ADR 0166); null when the attempt cannot have another code. A query.</summary>
public sealed record CodeAgainQuery(Guid Id) : IQuery<CodeAgain?>;

public sealed class CodeAgainHandler(ICodeAttempts attempts) : IRequestHandler<CodeAgainQuery, CodeAgain?>
{
    public Task<CodeAgain?> HandleAsync(CodeAgainQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return attempts.FindAsync(request.Id, cancellationToken);
    }
}

/// <summary>"Send again" (ADR 0166) on a code page of <paramref name="Purpose"/>.</summary>
public sealed record SendCodeAgainCommand(Guid Id, PhoneVerificationPurpose Purpose) : ICommand<CodeAgainOutcome>;

/// <summary>Runs inside the pipeline's transaction: the attempt stays locked until the code is sent and stored.</summary>
public sealed class SendCodeAgainHandler(ICodeAttempts attempts) : IRequestHandler<SendCodeAgainCommand, CodeAgainOutcome>
{
    public Task<CodeAgainOutcome> HandleAsync(SendCodeAgainCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return attempts.SendAgainAsync(request.Id, request.Purpose, cancellationToken: cancellationToken);
    }
}

/// <summary>How every code page answers "Send again": the same page once more, with what came of it told under the form.</summary>
public static class CodeAgainReply
{
    /// <summary>TempData key of what came of the press: a <see cref="CodeAgainOutcome"/>, or <see cref="NotSent"/>.</summary>
    public const string TempDataKey = "CodeAgain";

    /// <summary>The provider failed for a moment (ADR 0120).</summary>
    public const string NotSent = "NotSent";

    /// <summary>The last part of the address a code page's "Send again" posts to.</summary>
    public const string PathSuffix = "/again";

    /// <param name="staySignedIn">The page's tick as the client left it; true where there is none.</param>
    public static async Task<IActionResult> SendAgainAsync(this SalonControllerBase controller, string? returnPath, bool staySignedIn, Func<Task<CodeAgainOutcome>> send)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(send);
        try
        {
            controller.TempData[TempDataKey] = (await send().ConfigureAwait(false)).ToString();
        }
        catch (VerificationCodeNotSentException notSent)
        {
            await CodeNotSentReply.MarkAsync(controller.HttpContext, notSent).ConfigureAwait(false);
            controller.TempData[TempDataKey] = NotSent;
        }

        var address = ClientPortalDefaults.WithReturn(controller.Request.Path.Value!.TrimEnd('/')[..^PathSuffix.Length], returnPath);
        return controller.LocalRedirect(staySignedIn ? address : $"{address}{(address.Contains('?', StringComparison.Ordinal) ? '&' : '?')}stay=false");
    }
}