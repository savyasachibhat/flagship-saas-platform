using Microsoft.EntityFrameworkCore;
using SupportHub.Api.Domain.Entities.Billing;
using SupportHub.Api.Infrastructure.Persistence;

namespace SupportHub.Api.Infrastructure.Payments;

/// <summary>Seeds the shared, platform-wide plan catalog - same reasoning as IdentitySeeder's Role/Permission catalog.</summary>
public static class BillingSeeder
{
    public static async Task SeedAsync(SupportHubDbContext db)
    {
        if (await db.SubscriptionPlans.AnyAsync())
        {
            return;
        }

        db.SubscriptionPlans.AddRange(
            new SubscriptionPlan { Name = "Pro", Description = "Priority support, search, and reporting for a growing team.", PriceInPaise = 199_900, Currency = "inr" },
            new SubscriptionPlan { Name = "Enterprise", Description = "SSO, audit logs, and unlimited agents for larger organizations.", PriceInPaise = 999_900, Currency = "inr" });

        await db.SaveChangesAsync();
    }
}
