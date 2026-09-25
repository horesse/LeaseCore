using System.Diagnostics;
using Hindsight;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Persistence;

/// <summary>Stamps Hindsight versions with the caller and trace id (CMN-3). Singleton: reads per-request state.</summary>
public sealed class HttpChangeContextProvider(IHttpContextAccessor httpContextAccessor) : IChangeContextProvider
{
    public const string SystemUser = "system";

    public ChangeContext GetChangeContext(DbContext context)
    {
        var user = httpContextAccessor.HttpContext?.User;

        return new ChangeContext
        {
            ChangedBy = user?.FindFirst("sub")?.Value ?? SystemUser,
            ChangedByName = user?.FindFirst("preferred_username")?.Value,
            CorrelationId = Activity.Current?.TraceId.ToString() ?? httpContextAccessor.HttpContext?.TraceIdentifier,
        };
    }
}
