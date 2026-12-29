using System.ComponentModel.DataAnnotations;

namespace SupportHub.Api.Models.Dtos;

public record CreateCustomerRequest(
    [Required, MinLength(1)] string Name,
    [Required, EmailAddress] string Email
);

public record CustomerResponse(Guid Id, string Name, string Email, DateTime CreatedAtUtc);

public record CustomerImportRowErrorResponse(int RowNumber, string Error);

public record CustomerImportSummaryResponse(int ImportedCount, int FailedCount, IReadOnlyList<CustomerImportRowErrorResponse> Errors);
