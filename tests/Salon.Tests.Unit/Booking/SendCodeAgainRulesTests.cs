using NodaTime;
using Salon.Core.Booking;

namespace Salon.Tests.Unit.Booking;

/// <summary>"Send again" (ADR 0166): one attempt, up to three codes, five wrong tries in all.</summary>
public class SendCodeAgainRulesTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 28, 10, 0);

    [Fact]
    public void An_earlier_code_works_until_its_own_ten_minutes_are_over()
    {
        var earlier = Resend(out var attempt, "222222", Now + Duration.FromMinutes(4));

        PhoneVerificationRules.Verify(Copy(attempt), "111111", Now + Duration.FromMinutes(9), [earlier]).ShouldBe(PhoneVerificationOutcome.Verified);
        PhoneVerificationRules.Verify(Copy(attempt), "111111", Now + Duration.FromMinutes(10), [earlier]).ShouldBe(PhoneVerificationOutcome.WrongCode);
        PhoneVerificationRules.Verify(Copy(attempt), "222222", Now + Duration.FromMinutes(13), [earlier]).ShouldBe(PhoneVerificationOutcome.Verified);
        PhoneVerificationRules.Verify(Copy(attempt), "222222", Now + Duration.FromMinutes(14), [earlier]).ShouldBe(PhoneVerificationOutcome.Expired);
    }

    [Fact]
    public void A_code_of_another_attempt_is_a_wrong_code()
    {
        var attempt = Attempt("111111");

        PhoneVerificationRules.Verify(attempt, "222222", Now, [Attempt("222222")]).ShouldBe(PhoneVerificationOutcome.WrongCode);

        attempt.Attempts.ShouldBe(1);
    }

    [Fact]
    public void Wrong_tries_are_counted_over_all_the_codes_and_a_dead_attempt_gets_no_more()
    {
        var attempt = Attempt("111111");
        var earlier = new List<PhoneVerification>();
        for (var i = 1; i <= PhoneVerificationRules.MaxAttempts; i++)
        {
            PhoneVerificationRules.CanSendAgain(attempt).ShouldBeTrue();
            PhoneVerificationRules.Verify(attempt, "000000", Now, earlier).ShouldBe(i < PhoneVerificationRules.MaxAttempts ? PhoneVerificationOutcome.WrongCode : PhoneVerificationOutcome.TooManyAttempts);
            if (i < 3)
            {
                earlier.Add(PhoneVerificationRules.ReplaceCode(attempt, "222222", Now));
            }
        }

        PhoneVerificationRules.CanSendAgain(attempt).ShouldBeFalse();
        PhoneVerificationRules.Verify(attempt, "111111", Now, earlier).ShouldBe(PhoneVerificationOutcome.TooManyAttempts);
    }

    [Fact]
    public void The_row_of_an_earlier_code_proves_nothing_by_itself_and_carries_no_name()
    {
        var earlier = Resend(out _, "222222", Now);

        PhoneVerificationRules.Verify(earlier, "111111", Now).ShouldBe(PhoneVerificationOutcome.TooManyAttempts);
        PhoneVerificationRules.CanSendAgain(earlier).ShouldBeFalse();
        (earlier.FirstName, earlier.LastName).ShouldBe((string.Empty, string.Empty));
        (earlier.CreatedAt, earlier.Email, earlier.Channel).ShouldBe((Now, "olivia@example.com", CodeChannel.Email), "it still counts towards the hour");
    }

    [Fact]
    public void The_next_code_waits_a_minute_and_a_proven_attempt_needs_none()
    {
        var attempt = Attempt("111111");

        PhoneVerificationRules.WaitToSendAgain(attempt, Now + Duration.FromSeconds(20)).ShouldBe(Duration.FromSeconds(40));
        PhoneVerificationRules.WaitToSendAgain(attempt, Now + Duration.FromMinutes(5)).ShouldBe(Duration.Zero);
        PhoneVerificationRules.CanSendAgain(attempt).ShouldBeTrue();
        PhoneVerificationRules.Verify(attempt, "111111", Now).ShouldBe(PhoneVerificationOutcome.Verified);
        PhoneVerificationRules.CanSendAgain(attempt).ShouldBeFalse();
    }

    private static PhoneVerification Resend(out PhoneVerification attempt, string code, Instant at)
    {
        attempt = Attempt("111111");
        return PhoneVerificationRules.ReplaceCode(attempt, code, at);
    }

    private static PhoneVerification Attempt(string code)
    {
        var salt = PhoneVerificationRules.GenerateSalt();
        return new PhoneVerification
        {
            PhoneE164 = string.Empty,
            Email = "olivia@example.com",
            Channel = CodeChannel.Email,
            CodeSalt = salt,
            CodeHash = PhoneVerificationRules.Hash(salt, code),
            FirstName = "Olivia",
            LastName = "Brown",
            CreatedAt = Now,
            ExpiresAt = Now + PhoneVerificationRules.Lifetime,
        };
    }

    private static PhoneVerification Copy(PhoneVerification row) => new()
    {
        PhoneE164 = row.PhoneE164,
        CodeSalt = row.CodeSalt,
        CodeHash = row.CodeHash,
        FirstName = row.FirstName,
        LastName = row.LastName,
        CreatedAt = row.CreatedAt,
        ExpiresAt = row.ExpiresAt,
    };
}