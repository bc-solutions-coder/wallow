using Wallow.Inquiries.Application.Commands.AddInquiryComment;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Inquiries.Tests.Features.AddInquiryComment;

public sealed class AddInquiryCommentHandlerTests
{
    [Fact]
    public void UnresolvedTenantCannotRaiseAComment()
    {
        Action create = () => InquiryComment.Create(default, InquiryId.New(), "author", "A", "Comment", false, TimeProvider.System);
        create.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MapperKeepsTheTenantAuthorAndParent(bool isInternal)
    {
        Guid owner = Guid.NewGuid();
        Inquiry parent = InquiryTestDatabase.NewInquiry(owner.ToString());
        TenantId tenant = TenantId.New();
        InquiryComment reply = InquiryComment.Create(tenant, parent.Id, "author", "A", "Comment", isInternal, TimeProvider.System);
        InquiryCommentAddedEvent message = InquiryCommentAddedMapper.Map(reply, parent);
        message.TenantId.Should().Be(tenant.Value);
        message.InquiryId.Should().Be(parent.Id.Value);
        message.InquiryCommentId.Should().Be(reply.Id.Value);
        message.EventId.Should().Be(reply.DomainEvents.Single().EventId);
        message.AuthorName.Should().Be(reply.AuthorName);
        message.SubmitterUserId.Should().Be(owner);
        message.IsInternal.Should().Be(isInternal);
    }
}
