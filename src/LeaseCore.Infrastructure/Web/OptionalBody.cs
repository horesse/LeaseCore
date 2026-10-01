using Microsoft.AspNetCore.Http;

namespace LeaseCore.Infrastructure.Web;

/// <summary>
/// A JSON body the caller may leave out (a status action without a comment). Wolverine binds a body parameter only
/// as a required one, so such an endpoint takes the <see cref="HttpRequest"/> and reads the body here: an empty one is
/// <c>null</c>, as it was for a nullable body parameter in Minimal API.
/// </summary>
public static class OptionalBody
{
    public static async Task<T?> ReadAsync<T>(HttpRequest request, CancellationToken ct) where T : class
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ContentLength == 0 || (request.ContentLength is null && !request.HasJsonContentType()))
        {
            return null;
        }

        return await request.ReadFromJsonAsync<T>(ct);
    }
}
