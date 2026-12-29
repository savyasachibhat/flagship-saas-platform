using SupportHub.Api.Application.Abstractions;

namespace SupportHub.Api.Infrastructure.Tenancy;

public sealed class CurrentUserService : ICurrentUserService
{
    public string UserName { get; private set; } = "anonymous";

    public void Set(string userName) => UserName = userName;
}
