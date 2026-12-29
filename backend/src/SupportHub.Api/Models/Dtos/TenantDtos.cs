using System.ComponentModel.DataAnnotations;

namespace SupportHub.Api.Models.Dtos;

public record CreateTenantRequest(
    [Required, MinLength(1)] string Name,
    [Required, RegularExpression("^[a-z0-9-]+$", ErrorMessage = "Slug must be lowercase letters, digits, and hyphens only.")] string Slug
);

public record TenantResponse(Guid Id, string Name, string Slug);
