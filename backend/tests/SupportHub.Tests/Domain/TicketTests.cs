using FluentAssertions;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Domain.Events;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Tests.Domain;

public class TicketTests
{
    private static (TenantId tenant, CustomerId customer) Ids() => (TenantId.New(), CustomerId.New());

    [Fact]
    public void Open_CreatesAnOpenTicket_AndRaisesTicketCreatedDomainEvent()
    {
        var (tenant, customer) = Ids();

        var ticket = Ticket.Open(tenant, customer, "Printer won't turn on", "Pressed the button, nothing happens.", TicketPriority.Medium);

        ticket.Status.Should().Be(TicketStatus.Open);
        ticket.TenantId.Should().Be(tenant);
        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketCreatedDomainEvent>();
    }

    [Fact]
    public void Open_WithBlankSubject_Throws()
    {
        var (tenant, customer) = Ids();

        var act = () => Ticket.Open(tenant, customer, "   ", "desc", TicketPriority.Low);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AddComment_OnAnOpenTicket_AddsTheCommentAndRaisesTheEvent()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.ClearDomainEvents();

        ticket.AddComment("Priya Sharma", "Have you tried a different outlet?");

        ticket.Comments.Should().ContainSingle(c => c.Author == "Priya Sharma" && c.Body.Contains("outlet"));
        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketCommentAddedDomainEvent>();
    }

    [Fact]
    public void AddComment_OnAClosedTicket_Throws()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.Close();

        var act = () => ticket.AddComment("Rohan Verma", "Still broken");

        act.Should().Throw<InvalidOperationException>().WithMessage("*closed*");
    }

    [Fact]
    public void AddComment_OnAResolvedTicket_FlipsItBackToInProgress()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.Resolve();

        ticket.AddComment("Ananya Iyer", "This came back again");

        ticket.Status.Should().Be(TicketStatus.InProgress);
    }

    [Fact]
    public void Resolve_OnAnOpenTicket_MarksItResolvedAndRaisesTheEvent()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.ClearDomainEvents();

        ticket.Resolve();

        ticket.Status.Should().Be(TicketStatus.Resolved);
        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketResolvedDomainEvent>();
    }

    [Fact]
    public void Resolve_OnAnAlreadyResolvedOrClosedTicket_Throws()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.Resolve();

        var act = () => ticket.Resolve();

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Close_OnAnOpenTicket_ClosesItAndRaisesTheEvent()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.ClearDomainEvents();

        ticket.Close();

        ticket.Status.Should().Be(TicketStatus.Closed);
        ticket.ClosedAtUtc.Should().NotBeNull();
        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketClosedDomainEvent>();
    }

    [Fact]
    public void Close_OnAnAlreadyClosedTicket_Throws()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.Close();

        var act = () => ticket.Close();

        act.Should().Throw<InvalidOperationException>().WithMessage("*already closed*");
    }

    [Fact]
    public void Reopen_OnAClosedTicket_ReopensItAndRaisesTheEvent()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.Close();
        ticket.ClearDomainEvents();

        ticket.Reopen();

        ticket.Status.Should().Be(TicketStatus.Open);
        ticket.ClosedAtUtc.Should().BeNull();
        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketReopenedDomainEvent>();
    }

    [Fact]
    public void Reopen_OnATicketThatIsNotClosed_Throws()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);

        var act = () => ticket.Reopen();

        act.Should().Throw<InvalidOperationException>().WithMessage("*not closed*");
    }

    [Theory]
    [InlineData(TicketPriority.Low, TicketPriority.Medium)]
    [InlineData(TicketPriority.Medium, TicketPriority.High)]
    [InlineData(TicketPriority.High, TicketPriority.Urgent)]
    public void EscalateIfOverdue_WhenPastTheResponseBudget_BumpsPriorityAndRaisesTheEvent(TicketPriority starting, TicketPriority expected)
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", starting);
        ticket.ClearDomainEvents();

        // Every budget (Urgent's 2h through Low's 48h) is well under 100 hours - this is
        // deliberately far past any of them rather than tuned to one specific priority's budget,
        // so the same test data works across every [InlineData] case above.
        ticket.EscalateIfOverdue(DateTime.UtcNow.AddHours(100));

        ticket.Priority.Should().Be(expected);
        ticket.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<TicketEscalatedDomainEvent>();
    }

    [Fact]
    public void EscalateIfOverdue_WhenNotYetPastTheResponseBudget_DoesNothing()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.ClearDomainEvents();

        ticket.EscalateIfOverdue(DateTime.UtcNow.AddHours(1));

        ticket.Priority.Should().Be(TicketPriority.Low);
        ticket.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void EscalateIfOverdue_WhenAlreadyUrgent_DoesNothing()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Urgent);
        ticket.ClearDomainEvents();

        ticket.EscalateIfOverdue(DateTime.UtcNow.AddHours(100));

        ticket.Priority.Should().Be(TicketPriority.Urgent);
        ticket.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void EscalateIfOverdue_WhenNotOpen_DoesNothingEvenIfOverdue()
    {
        var (tenant, customer) = Ids();
        var ticket = Ticket.Open(tenant, customer, "Subject", "Desc", TicketPriority.Low);
        ticket.Close();
        ticket.ClearDomainEvents();

        ticket.EscalateIfOverdue(DateTime.UtcNow.AddHours(100));

        ticket.Priority.Should().Be(TicketPriority.Low);
        ticket.DomainEvents.Should().BeEmpty();
    }
}
