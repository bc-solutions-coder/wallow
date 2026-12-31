using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using NetArchTest.Rules;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Architecture.Tests.Modules;

public sealed class InquiryBoundaryTests
{
    [Theory]
    [InlineData(typeof(Inquiry))]
    [InlineData(typeof(InquiryComment))]
    public void BothAggregatesKeepTenantFiltersAndTheOriginalSchema(Type aggregate)
    {
        DbContextOptions<InquiriesDbContext> options = new DbContextOptionsBuilder<InquiriesDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        using InquiriesDbContext context = new(options);

        aggregate.Should().BeAssignableTo<ITenantScoped>();
        aggregate.Namespace.Should().Be("Wallow.Inquiries.Domain.Entities");
        IEntityType entity = context.Model.FindEntityType(aggregate)!;
        entity.GetDeclaredQueryFilters().Should().NotBeEmpty();
        entity.GetSchema().Should().Be("inquiries");
        context.ChangeTracker.QueryTrackingBehavior.Should().Be(QueryTrackingBehavior.NoTracking);
    }

    [Fact]
    public void ThePublicProjectExportsOnlyV1EventsAndTheirReadOnlyNotificationEvidence()
    {
        Assembly contracts = typeof(InquirySubmittedEvent).Assembly;
        Type[] messages = [typeof(InquirySubmittedEvent), typeof(InquiryStatusChangedEvent), typeof(InquiryCommentAddedEvent)];
        Type[] evidence = [typeof(IInquiryStatusReader), typeof(InquiryStatusReceipt), typeof(InquiryCommentReceipt)];
        contracts.GetExportedTypes().Should().BeEquivalentTo(messages.Concat(evidence));
        foreach (Type message in messages)
        {
            message.IsSealed.Should().BeTrue();
            message.BaseType.Should().Be<IntegrationEvent>();
            typeof(IntegrationEvent).Assembly.GetType(message.FullName!).Should().BeNull();
        }

        contracts.GetReferencedAssemblies().Select(reference => reference.Name)
            .Where(name => name!.StartsWith("Wallow.", StringComparison.Ordinal))
            .Should().Equal("Wallow.Shared.Contracts");
    }

    [Fact]
    public void DomainAndHttpAreIndependentOfEntityFramework()
    {
        Assembly runtime = typeof(Inquiry).Assembly;
        TestResult result = Types.InAssembly(runtime).That()
            .ResideInNamespaceStartingWith("Wallow.Inquiries.Domain")
            .Or().ResideInNamespaceStartingWith("Wallow.Inquiries.Api")
            .ShouldNot().HaveDependencyOn("Microsoft.EntityFrameworkCore").GetResult();
        result.IsSuccessful.Should().BeTrue();
    }

    [Fact]
    public void TheDependencyRuleDetectsAnEntityFrameworkParameter()
    {
        TestResult result = Types.InAssembly(typeof(InvalidDomainRule).Assembly).That()
            .HaveName(nameof(InvalidDomainRule))
            .ShouldNot().HaveDependencyOn("Microsoft.EntityFrameworkCore").GetResult();
        result.IsSuccessful.Should().BeFalse();
    }

    private sealed record InvalidDomainRule(DbContext Context);
}
