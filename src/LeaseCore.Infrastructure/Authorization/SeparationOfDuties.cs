using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// ORG-21, separation of duties: the person who prepared a decision does not take it. The author of an application
/// does not approve it, the one who registered a payment does not reverse it. On by default; off by
/// <c>Authorization:SeparationOfDuties:Enabled = false</c> for a company of one manager.
/// </summary>
public sealed class SeparationOfDuties(bool enabled)
{
    public bool Enabled => enabled;

    public static SeparationOfDuties From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new SeparationOfDuties(configuration.GetValue("Authorization:SeparationOfDuties:Enabled", true));
    }

    /// <summary>The rule of the request; on when nothing is registered.</summary>
    public static SeparationOfDuties Of(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.RequestServices.GetService<SeparationOfDuties>() ?? new SeparationOfDuties(true);
    }

    /// <summary><paramref name="subject"/> took no part in what <paramref name="authors"/> did.</summary>
    public bool Allows(string? subject, IEnumerable<string?> authors) =>
        !enabled || subject is null || !authors.Any(a => a == subject);

    /// <summary>Refuses with 403 and <paramref name="message"/> when <paramref name="subject"/> is one of <paramref name="authors"/>.</summary>
    public void Ensure(string? subject, IEnumerable<string?> authors, string message)
    {
        if (!Allows(subject, authors))
        {
            throw new ForbiddenException(message);
        }
    }
}
