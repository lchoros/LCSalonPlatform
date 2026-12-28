using System.Net.Mail;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using Salon.Core.Cqrs;
using Salon.Core.Identity;
using Salon.Services.Identity;
using Salon.Services.Localization;
using Salon.Services.Staff;
using Salon.Web.Framework.Controllers;
using Salon.Web.Framework.Mvc;

namespace Salon.Web.Features.Identity.CreateLogin;

/// <summary>
/// Adds one login to the current salon (ADR 0076). The owner types a starting password and hands it over in person,
/// or leaves it empty and the person is emailed a link to choose their own (ADR 0148). The same email as a turned-off login
/// is refused here — that login is turned back on instead, from its own page. The login may belong to one of the
/// salon's people from the start (ADR 0125); the result is null when the salon has no such person, and then nothing is created.
/// </summary>
/// <param name="Password">The starting password, or empty to invite the person by email.</param>
/// <param name="StaffMemberId">The person this login belongs to, or null for nobody.</param>
public sealed record CreateLoginCommand(string DisplayName, string Email, Role Role, string? Password, Guid? StaffMemberId = null) : ICommand<Guid?>
{
    public static CreateLoginCommand Empty { get; } = new(string.Empty, string.Empty, Role.Receptionist, string.Empty);

    /// <summary>No starting password: the person chooses their own through an emailed link.</summary>
    public bool ByInvitation => string.IsNullOrEmpty(Password);
}

/// <summary>Input rules for <see cref="CreateLoginCommand"/>. Messages come from resource keys, resolved in the request culture.</summary>
public sealed class CreateLoginValidator : AbstractValidator<CreateLoginCommand>
{
    public const int MaxPasswordLength = 128;

    public CreateLoginValidator(ILocalizationService localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(c => c.DisplayName)
            .Must(name => !string.IsNullOrWhiteSpace(name))
            .WithMessage(_ => localizer["Identity.Team.Validation.NameRequired"])
            .Must(name => name is null || name.Trim().Length <= User.DisplayNameMaxLength)
            .WithMessage(_ => localizer.Format("Identity.Team.Validation.NameTooLong", User.DisplayNameMaxLength));

        RuleFor(c => c.Email)
            .Must(email => !string.IsNullOrWhiteSpace(email))
            .WithMessage(_ => localizer["Identity.Team.Validation.EmailRequired"])
            .Must(email => string.IsNullOrWhiteSpace(email) || (email.Trim().Length <= User.EmailMaxLength && IsEmail(email.Trim())))
            .WithMessage(_ => localizer["Identity.Team.Validation.EmailInvalid"]);

        RuleFor(c => c.Role)
            .Must(Enum.IsDefined)
            .WithMessage(_ => localizer["Identity.Team.Validation.RoleRequired"]);

        RuleFor(c => c.Password)
            .Must(password => string.IsNullOrEmpty(password) || password.Length >= IUserService.MinPasswordLength)
            .WithMessage(_ => localizer.Format("Identity.Team.Validation.PasswordTooShort", IUserService.MinPasswordLength))
            .Must(password => password is null || password.Length <= MaxPasswordLength)
            .WithMessage(_ => localizer.Format("Identity.Team.Validation.PasswordTooLong", MaxPasswordLength));
    }

    /// <summary>A plain address only: "Anna &lt;anna@example.com&gt;" parses but is not what the field asks for.</summary>
    private static bool IsEmail(string candidate)
        => MailAddress.TryCreate(candidate, out var address) && string.Equals(address.Address, candidate, StringComparison.Ordinal);
}

public sealed class CreateLoginHandler(IUserService users, IStaffLoginService people, ILocalizationService localizer) : IRequestHandler<CreateLoginCommand, Guid?>
{
    public async Task<Guid?> HandleAsync(CreateLoginCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The person first, so a refused link creates nothing. Another salon's person reads as a missing one.
        var check = await people.CheckAsync(null, request.StaffMemberId, cancellationToken);
        if (check.Outcome == StaffLinkOutcome.PersonNotFound)
        {
            return null;
        }

        if (check.Outcome == StaffLinkOutcome.PersonTaken)
        {
            throw new ValidationException([new ValidationFailure(nameof(CreateLoginCommand.StaffMemberId), localizer.Format("Identity.Team.Validation.PersonTaken", check.PersonName!, check.TakenBy!))]);
        }

        // Without a starting password the login gets a random one that nobody is told, so nobody can sign in with it.
        var password = request.ByInvitation ? StaffLoginLinkRules.GenerateToken() : request.Password!;
        Guid userId;
        try
        {
            userId = (await users.CreateAsync(request.Email, request.DisplayName.Trim(), password, request.Role, cancellationToken)).Id;
        }
        catch (InvalidOperationException)
        {
            // The email is this salon's already, on or off; the service's message is for logs, this one for the form.
            throw new ValidationException([new ValidationFailure(nameof(CreateLoginCommand.Email), localizer["Identity.Team.Validation.EmailTaken"])]);
        }

        if (request.StaffMemberId is not null && !(await people.LinkAsync(userId, request.StaffMemberId, cancellationToken)).IsAllowed)
        {
            // Somebody linked the person between the check and now: the transaction takes the new login back.
            throw new InvalidOperationException($"Staff member {request.StaffMemberId} could not be linked to the new login.");
        }

        return userId;
    }
}

/// <summary>
/// <c>/admin/settings/team/new</c>, owner only (ADR 0076): name, email, role, a starting password or an
/// emailed invitation (ADR 0148) and, if the owner likes, the person the login belongs to (ADR 0125). Plain
/// post-redirect-get back to the team list.
/// </summary>
[RequireTenant]
[RequirePermission(Permissions.SettingsManage)]
[Route("admin/settings/team")]
public sealed class CreateLoginController(IDispatcher dispatcher, IStaffInvitationService invitations, ILocalizationService localizer) : SalonControllerBase
{
    private const string ListPath = "/admin/settings/team";

    [HttpGet("new")]
    public IActionResult New() => View(CreateLoginCommand.Empty);

    [HttpPost("new")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> New(CreateLoginCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!ModelState.IsValid)
        {
            return View(command);
        }

        Guid userId;
        try
        {
            if (await dispatcher.SendAsync(command, cancellationToken) is not { } created)
            {
                return NotFound();
            }

            userId = created;
        }
        catch (ValidationException ex)
        {
            ModelState.AddValidationFailures(ex.Errors);
            return View(command);
        }

        var name = command.DisplayName.Trim();
        if (!command.ByInvitation)
        {
            SetFlash(localizer.Format("Identity.Team.Created", name));
            return Redirect(ListPath);
        }

        // After the command, so after its transaction: a mail server that is down leaves the login there to invite again.
        var outcome = await invitations.SendAsync(userId, cancellationToken);
        if (outcome == StaffInvitationOutcome.Sent)
        {
            SetFlash(outcome.Message(localizer, name));
        }
        else
        {
            SetProblem(outcome.Message(localizer, name));
        }

        return Redirect(ListPath);
    }
}