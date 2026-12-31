using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Events;
using Wallow.Inquiries.Domain.Exceptions;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Inquiries.Domain.Entities;

public sealed class Inquiry : AggregateRoot<InquiryId>, ITenantScoped
{
    public TenantId TenantId { get; init; }
    public string Name { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string Phone { get; private set; } = string.Empty;
    public string? Company { get; private set; }
    public string? SubmitterId { get; private set; }
    public string ProjectType { get; private set; } = string.Empty;
    public string BudgetRange { get; private set; } = string.Empty;
    public string Timeline { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public InquiryStatus Status { get; private set; }
    public string SubmitterIpAddress { get; private set; } = string.Empty;

    private Inquiry() { } // EF Core

    public static Inquiry Create(
        string name,
        string email,
        string phone,
        string? company,
        string? submitterId,
        string projectType,
        string budgetRange,
        string timeline,
        string message,
        string submitterIpAddress,
        TimeProvider timeProvider)
    {
        Inquiry inquiry = new()
        {
            Id = InquiryId.New(),
            Name = name,
            Email = email,
            Phone = phone,
            Company = company,
            SubmitterId = submitterId,
            ProjectType = projectType,
            BudgetRange = budgetRange,
            Timeline = timeline,
            Message = message,
            SubmitterIpAddress = submitterIpAddress,
            Status = InquiryStatus.New
        };

        DateTimeOffset createdAt = timeProvider.GetUtcNow();
        inquiry.SetCreated(createdAt.AddTicks(-(createdAt.Ticks % TimeSpan.TicksPerMicrosecond)));

        inquiry.RaiseDomainEvent(new InquirySubmittedDomainEvent(
            inquiry.Id.Value,
            name,
            email,
            phone,
            company,
            submitterId,
            projectType,
            budgetRange,
            timeline,
            message));

        return inquiry;
    }

    public InquiryStatusChangedDomainEvent TransitionTo(InquiryStatus newStatus, TimeProvider timeProvider)
    {
        if (!IsValidTransition(Status, newStatus))
        {
            throw new InvalidInquiryStatusTransitionException(
                Status.ToString(),
                newStatus.ToString());
        }

        InquiryStatus oldStatus = Status;
        Status = newStatus;
        // PostgreSQL timestamps have microsecond precision. Publish exactly what we persist.
        DateTimeOffset now = timeProvider.GetUtcNow();
        SetUpdated(now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond)));

        InquiryStatusChangedDomainEvent change = new(Id.Value, oldStatus.ToString(), newStatus.ToString());
        RaiseDomainEvent(change);
        return change;
    }

    public void LinkToSubmitter(string submitterId, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(submitterId);

        if (SubmitterId is not null)
        {
            return;
        }

        SubmitterId = submitterId;
        SetUpdated(timeProvider.GetUtcNow());
    }

    private static bool IsValidTransition(InquiryStatus current, InquiryStatus target) =>
        (current, target) switch
        {
            (InquiryStatus.New, InquiryStatus.Reviewed) => true,
            (InquiryStatus.Reviewed, InquiryStatus.Contacted) => true,
            (InquiryStatus.Contacted, InquiryStatus.Closed) => true,
            _ => false
        };
}
