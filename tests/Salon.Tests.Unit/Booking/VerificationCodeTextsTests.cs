using Microsoft.Extensions.Logging;
using Salon.Core.Booking;
using Salon.Core.Messaging;
using Salon.Services.Booking;
using Salon.Tests.Unit.Infrastructure;

namespace Salon.Tests.Unit.Booking;

/// <summary>
/// ADR 0120: a provider that fails while the client waits becomes <see cref="VerificationCodeNotSentException"/> after
/// one warning that names the salon and the flow and nothing personal; a request the client abandoned stays a
/// cancellation; a provider that times out on its own is a failure to send like any other.
/// </summary>
public class VerificationCodeTextsTests
{
    private static readonly Guid TenantId = Guid.Parse("0193b0c4-0000-7000-8000-000000000001");
    private static readonly SmsMessage Text = new("+447700900123", "Studio 20: your code is 123456");

    [Fact]
    public async Task A_provider_failure_is_logged_once_without_the_number_or_the_text_and_becomes_not_sent()
    {
        var logger = new ListLogger<VerificationCodeTextsTests>();
        var sms = new ThrowingSender(new InvalidOperationException("Mailbox for +447700900123 refused: Studio 20: your code is 123456"));

        var notSent = await Should.ThrowAsync<VerificationCodeNotSentException>(
            () => sms.SendCodeAsync(Text, TenantId, PhoneVerificationPurpose.ClientPortal, logger, CancellationToken.None));

        (notSent.Purpose, notSent.ErrorType).ShouldBe((PhoneVerificationPurpose.ClientPortal, nameof(InvalidOperationException)));
        notSent.InnerException.ShouldBeNull("the provider's message may name the number");
        notSent.Message.ShouldNotContain("7700900123");
        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Message.ShouldContain(TenantId.ToString());
        entry.Message.ShouldContain("ClientPortal");
        entry.Message.ShouldContain("Sms.Throwing");
        entry.Message.ShouldNotContain("7700900123");
        entry.Message.ShouldNotContain("123456");
    }

    [Fact]
    public async Task A_provider_that_times_out_on_its_own_is_a_failure_to_send()
    {
        var logger = new ListLogger<VerificationCodeTextsTests>();
        var sms = new ThrowingSender(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout"));

        var notSent = await Should.ThrowAsync<VerificationCodeNotSentException>(
            () => sms.SendCodeAsync(Text, TenantId, PhoneVerificationPurpose.Booking, logger, CancellationToken.None));

        notSent.ErrorType.ShouldBe(nameof(TaskCanceledException));
    }

    [Fact]
    public async Task A_request_the_client_abandoned_stays_cancelled_and_is_not_logged()
    {
        var logger = new ListLogger<VerificationCodeTextsTests>();
        using var abandoned = new CancellationTokenSource();
        await abandoned.CancelAsync();
        var sms = new ThrowingSender(new OperationCanceledException(abandoned.Token));

        await Should.ThrowAsync<OperationCanceledException>(
            () => sms.SendCodeAsync(Text, TenantId, PhoneVerificationPurpose.Booking, logger, abandoned.Token));

        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_text_that_goes_is_simply_sent()
    {
        var logger = new ListLogger<VerificationCodeTextsTests>();
        var sms = new ThrowingSender(null);

        await sms.SendCodeAsync(Text, TenantId, PhoneVerificationPurpose.Waitlist, logger, CancellationToken.None);

        sms.Sent.ShouldBe([Text]);
        logger.Entries.ShouldBeEmpty();
    }

    private sealed class ThrowingSender(Exception? failure) : ISmsSender
    {
        public List<SmsMessage> Sent { get; } = [];

        public string SystemName => "Sms.Throwing";

        public string DisplayNameKey => "Plugins.Sms.Throwing.DisplayName";

        public Task SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
        {
            if (failure is not null)
            {
                throw failure;
            }

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}