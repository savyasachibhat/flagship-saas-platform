namespace SupportHub.Api.Authorization;

public static class Permissions
{
    public const string TicketsRead = "tickets.read";
    public const string TicketsWrite = "tickets.write";
    public const string TicketsDelete = "tickets.delete";
    public const string CustomersRead = "customers.read";
    public const string CustomersWrite = "customers.write";
    public const string CustomersDelete = "customers.delete";
    public const string TenantManage = "tenant.manage";

    public static readonly string[] All =
    [
        TicketsRead, TicketsWrite, TicketsDelete,
        CustomersRead, CustomersWrite, CustomersDelete,
        TenantManage,
    ];
}
