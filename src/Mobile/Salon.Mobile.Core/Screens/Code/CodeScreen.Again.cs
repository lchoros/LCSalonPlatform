using System.Windows.Input;
using Salon.Api.Contracts.Booking;
using Salon.Mobile.Core.Api;
using Salon.Mobile.Core.Localization;

namespace Salon.Mobile.Core.Screens.Code;

/// <summary>
/// "Didn't get it? Send again" (ADR 0172). The server says how long the button rests and whether there is one at all; the
/// view calls <see cref="Tick"/> once a second for the countdown. What was typed is never touched.
/// </summary>
public sealed partial class CodeScreen
{
    private readonly TimeProvider _clock;

    /// <summary>When the button is ready; null where no more codes can be asked for.</summary>
    private DateTimeOffset? _againAt;
    private int _againWait;
    private int _againLeft;
    private bool _isSendingAgain;
    private string? _againMessage;

    /// <summary>The row is shown: the server can send another code, and this hour's are not used up.</summary>
    public bool OffersAgain => _againAt is not null;

    /// <summary>The button is ready: the wait is over and nothing is on its way.</summary>
    public bool CanSendAgain => OffersAgain && _againLeft == 0 && !_isSendingAgain && !IsBusy;

    /// <summary>Under "Didn't get it?": the countdown, or that a code is on its way; null when the button is ready.</summary>
    public string? AgainNote
    {
        get
        {
            if (_isSendingAgain)
            {
                return Text[TextKeys.CodeAgainSending];
            }

            return OffersAgain && _againLeft > 0 ? Text.Format(TextKeys.CodeAgainWait, _againLeft) : null;
        }
    }

    /// <summary>What came of the last press: sent, too soon, or no more codes for now.</summary>
    public string? AgainMessage
    {
        get => _againMessage;
        private set => SetProperty(ref _againMessage, value);
    }

    public ICommand SendAgainCommand { get; }

    /// <summary>Counts the wait down by the clock, so an app that slept is right again at the first tick.</summary>
    public void Tick()
    {
        var left = 0;
        if (_againAt is { } at)
        {
            var now = _clock.GetUtcNow();
            if (at - now > TimeSpan.FromSeconds(_againWait))
            {
                // The phone's clock was set back: never longer than the server asked for.
                at = now.AddSeconds(_againWait);
                _againAt = at;
            }

            left = Math.Max(0, (int)Math.Ceiling((at - now).TotalSeconds));
        }

        if (left != _againLeft)
        {
            _againLeft = left;
            AgainChanged();
        }
    }

    public async Task SendAgainAsync()
    {
        if (!CanSendAgain || _session.VerificationId is not { } verificationId)
        {
            return;
        }

        Message = null;
        AgainMessage = null;
        SetSendingAgain(true);
        var result = await _api.SendAgainAsync(verificationId).ConfigureAwait(true);
        SetSendingAgain(false);

        if (_session.VerificationId != verificationId)
        {
            // Booked, or started again, while the answer was on its way.
            return;
        }

        if (result.IsOffline)
        {
            Message = Text[TextKeys.Offline];
        }
        else if (result.IsOk)
        {
            await OnAgainAnswerAsync(result.Value).ConfigureAwait(true);
        }
        else if (result.StatusCode == 404)
        {
            await LeaveAsync(() => BackToTimeAsync(TextKeys.CodeNotFound, timeGone: false)).ConfigureAwait(true);
        }
        else
        {
            // Not sent just now (503), or too many tries from this connection (429): the server's sentence, and the button
            // stays ready.
            Message = string.IsNullOrWhiteSpace(result.Problem?.Message) ? Text[TextKeys.Unexpected] : result.Problem.Message;
        }
    }

    private async Task OnAgainAnswerAsync(SendAgainResponse response)
    {
        switch (response.Outcome)
        {
            case SendAgainOutcomes.Sent:
                CodeError = null;
                AgainMessage = Text[response.WaitSeconds is null ? TextKeys.CodeAgainSentLast : TextKeys.CodeAgainSent];
                StartWait(response.WaitSeconds);
                break;
            case SendAgainOutcomes.TooSoon:
                AgainMessage = Text[TextKeys.CodeAgainTooSoon];
                StartWait(response.WaitSeconds ?? 0);
                break;
            case SendAgainOutcomes.LimitReached:
                AgainMessage = Text[TextKeys.CodeAgainLimit];
                StartWait(null);
                break;
            case SendAgainOutcomes.Booked when response.AppointmentId is { } appointmentId:
                await LeaveAsync(() => ToDoneAsync(appointmentId)).ConfigureAwait(true);
                break;
            case SendAgainOutcomes.Ended:
                await LeaveAsync(() => BackToTimeAsync(TextKeys.CodeAgainEnded, timeGone: false)).ConfigureAwait(true);
                break;
            default:
                Message = Text[TextKeys.Unexpected];
                break;
        }
    }

    /// <summary>Leaves the screen, unless a typed code is being checked: its own answer says where to go.</summary>
    private Task LeaveAsync(Func<Task> leave)
    {
        return IsBusy ? Task.CompletedTask : leave();
    }

    /// <param name="seconds">The server's wait; null when no more codes can be asked for.</param>
    private void StartWait(int? seconds)
    {
        _againWait = Math.Max(0, seconds ?? 0);
        _againAt = seconds is null ? null : _clock.GetUtcNow().AddSeconds(_againWait);
        _againLeft = _againWait;
        OnPropertyChanged(nameof(OffersAgain));
        AgainChanged();
    }

    private void SetSendingAgain(bool value)
    {
        _isSendingAgain = value;
        AgainChanged();
    }

    private void AgainChanged()
    {
        OnPropertyChanged(nameof(AgainNote));
        OnPropertyChanged(nameof(CanSendAgain));
    }
}