using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Tests.Infrastructure;

internal static class IdentityMailAssertions
{
    // Tie the business trigger to the actual operation ID and exact address snapshot.
    internal static T AssertPublished<T>(this IIdentityMailIssuer issuer, object publisher) where T : IntegrationEvent
    {
        T stored = issuer.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<T>().Single();
        T posted = publisher.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<T>().Single();
        stored.EventId.Should().NotBeEmpty();
        posted.EventId.Should().Be(stored.EventId);
        if (stored is InvitationCreatedEvent invitation)
        {
            invitation.Token.Should().NotBeNullOrEmpty();
            posted.Should().Be(invitation with { Token = "" });
        }
        else
        {
            posted.Should().Be(stored);
        }

        return stored;
    }
}
