using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Application;

public class EnrollmentOutcomeTests
{
    [Fact]
    public void EnrollmentOutcomes_MatchTheCasesHandledByAuthorization()
    {
        Type[] outcomes = typeof(EnrollmentOutcome).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(EnrollmentOutcome)))
            .ToArray();

        // Review both first-party and relying-party responses before adding another outcome.
        Type[] expected = [typeof(Enrolled), typeof(PendingApproval), typeof(Rejected)];
        outcomes.Should().BeEquivalentTo(expected);
    }
}
