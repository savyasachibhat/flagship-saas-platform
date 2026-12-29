using System.ComponentModel.DataAnnotations;
using SupportHub.Api.Domain.ValueObjects;

namespace SupportHub.Api.Models.Dtos;

public record CreateTicketRequest(
    [Required] Guid CustomerId,
    [Required, MinLength(1)] string Subject,
    string Description,
    TicketPriority Priority
);

public record AddCommentRequest(
    [Required, MinLength(1)] string Author,
    [Required, MinLength(1)] string Body
);

public record TicketCommentResponse(string Author, string Body, DateTime CreatedAtUtc);

public record TicketAttachmentResponse(Guid Id, string FileName, string ContentType, long SizeInBytes, DateTime UploadedAtUtc);

public record TicketResponse(
    Guid Id,
    Guid CustomerId,
    string Subject,
    string Description,
    string Status,
    string Priority,
    DateTime CreatedAtUtc,
    DateTime LastActivityAtUtc,
    DateTime? ClosedAtUtc,
    IReadOnlyList<TicketCommentResponse> Comments,
    IReadOnlyList<TicketAttachmentResponse> Attachments
);
