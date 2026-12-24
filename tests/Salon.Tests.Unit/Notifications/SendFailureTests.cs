using System.Net;
using System.Net.Sockets;
using Salon.Services.Notifications;

namespace Salon.Tests.Unit.Notifications;

/// <summary>Which failures leave no doubt that a message did not go (ADR 0152); only those are tried again.</summary>
public class SendFailureTests
{
    [Fact]
    public void Not_reached_or_refused_means_it_did_not_go()
    {
        SendFailure.WasRefused(new SocketException((int)SocketError.ConnectionRefused)).ShouldBeTrue();
        SendFailure.WasRefused(new HttpRequestException(HttpRequestError.ConnectionError)).ShouldBeTrue();
        SendFailure.WasRefused(new HttpRequestException(HttpRequestError.NameResolutionError)).ShouldBeTrue();
        SendFailure.WasRefused(new InvalidOperationException("the provider's own refusal")).ShouldBeTrue();
    }

    [Fact]
    public void Silence_or_a_broken_line_means_it_may_have_gone()
    {
        SendFailure.WasRefused(new TaskCanceledException()).ShouldBeFalse();
        SendFailure.WasRefused(new TimeoutException()).ShouldBeFalse();
        SendFailure.WasRefused(new IOException()).ShouldBeFalse();
        SendFailure.WasRefused(new HttpRequestException(HttpRequestError.ResponseEnded)).ShouldBeFalse();
        SendFailure.WasRefused(new HttpRequestException("unknown", null, (HttpStatusCode?)null)).ShouldBeFalse();
    }
}