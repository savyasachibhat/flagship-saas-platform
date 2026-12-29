using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Application.Abstractions;
using SupportHub.Api.Authorization;
using SupportHub.Api.Domain.Entities;
using SupportHub.Api.Infrastructure.Persistence;
using SupportHub.Api.Models.Dtos;

namespace SupportHub.Api.Controllers;

[ApiController]
[Route("api/customers")]
[Authorize]
public class CustomersController(SupportHubDbContext db, ICurrentTenantService currentTenant) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CustomerResponse>>> GetAll(CancellationToken cancellationToken)
    {
        var customers = await db.Customers
            .OrderBy(c => c.Name)
            .Select(c => new CustomerResponse(c.Id.Value, c.Name, c.Email.Value, c.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(customers);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CustomerResponse>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == new Domain.ValueObjects.CustomerId(id), cancellationToken);
        return customer is null
            ? NotFound()
            : Ok(new CustomerResponse(customer.Id.Value, customer.Name, customer.Email.Value, customer.CreatedAtUtc));
    }

    [HttpPost]
    public async Task<ActionResult<CustomerResponse>> Create([FromBody] CreateCustomerRequest request, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        Domain.ValueObjects.EmailAddress email;
        try
        {
            email = new Domain.ValueObjects.EmailAddress(request.Email);
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid email", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }

        var customer = Customer.Create(tenantId, request.Name, email);
        db.Customers.Add(customer);
        await db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = customer.Id.Value },
            new CustomerResponse(customer.Id.Value, customer.Name, customer.Email.Value, customer.CreatedAtUtc));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.CanDeleteCustomers)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == new Domain.ValueObjects.CustomerId(id), cancellationToken);
        if (customer is null)
        {
            return NotFound();
        }

        // Removed here, but SoftDeleteSaveChangesInterceptor converts this into an UPDATE
        // (IsDeleted/DeletedAtUtc) before it reaches the database - this controller doesn't
        // know or need to know that happens.
        db.Customers.Remove(customer);
        await db.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    [HttpPost("import")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<CustomerImportSummaryResponse>> Import(IFormFile file, CancellationToken cancellationToken)
    {
        if (currentTenant.TenantId is not { } tenantId)
        {
            return Problem(title: "No tenant resolved", statusCode: StatusCodes.Status400BadRequest);
        }

        Infrastructure.ImportExport.CustomerImportResult result;
        await using (var stream = file.OpenReadStream())
        {
            result = Infrastructure.ImportExport.CustomerExcelImporter.Import(stream, tenantId);
        }

        db.Customers.AddRange(result.Imported);
        await db.SaveChangesAsync(cancellationToken);

        return Ok(new CustomerImportSummaryResponse(
            result.Imported.Count,
            result.RowResults.Count(r => !r.Succeeded),
            result.RowResults.Where(r => !r.Succeeded).Select(r => new CustomerImportRowErrorResponse(r.RowNumber, r.Error!)).ToList()));
    }
}
