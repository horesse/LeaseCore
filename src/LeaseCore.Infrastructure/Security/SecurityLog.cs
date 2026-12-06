using LeaseCore.Infrastructure.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace LeaseCore.Infrastructure.Security;

/// <summary>
/// Security events in one log category, <see cref="Category"/>: a rejected token, a request without one, a denied
/// access. Framework authentication logs are filtered out (appsettings), so these lines are the whole story: who, what,
/// from where and why. Never the token itself.
/// </summary>
public static partial class SecurityLog
{
    public const string Category = "LeaseCore.Security";

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Anonymous request rejected: {Method} {Path} from {RemoteIp}")]
    public static partial void Anonymous(ILogger logger, string method, string path, string? remoteIp);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information, Message = "Expired access token rejected: {Method} {Path} from {RemoteIp}")]
    public static partial void TokenExpired(ILogger logger, string method, string path, string? remoteIp);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Warning, Message = "Invalid access token rejected: {Method} {Path} from {RemoteIp}: {Reason}")]
    public static partial void TokenInvalid(ILogger logger, string method, string path, string? remoteIp, string reason);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Warning, Message = "Access denied to {User} ({Subject}): {Method} {Path} from {RemoteIp}: {Reason}")]
    public static partial void Denied(ILogger logger, string? user, string? subject, string method, string path, string? remoteIp, string reason);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Information, Message = "Account {Account} administered by {Subject}: {Action}")]
    public static partial void AccountAdministered(ILogger logger, string? subject, string account, string action);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Information,
        Message = "Data access granted to {Subject}: {Operation} {Resource} record={RecordId} object={ObjectId} trace={TraceId}")]
    public static partial void DataAccess(ILogger logger, string? subject, string operation, string resource, long? recordId, long? objectId, string traceId);

    /// <summary>Marks an authorized export or file response while keeping user-supplied names and values out of the log.</summary>
    public static void ProtectedResponse(HttpContext http, string operation, string resource, long? recordId = null, long? objectId = null)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Category);
        DataAccess(logger, http.User.FindFirst("sub")?.Value, operation, resource, recordId, objectId, Correlation.Current(http)!);
    }

    /// <summary>A 403 the application decided itself (<c>ForbiddenException</c>): a record outside the caller's scope, a foreign draft.</summary>
    public static void Denied(ILogger logger, HttpContext http, string reason)
    {
        ArgumentNullException.ThrowIfNull(http);
        Denied(logger, http.User.Identity?.Name, http.User.FindFirst("sub")?.Value, http.Request.Method, http.Request.Path, RemoteIp(http), reason);
    }

    internal static string? RemoteIp(HttpContext http) => http.Connection.RemoteIpAddress?.ToString();
}

/// <summary>Writes <see cref="SecurityLog"/> for every 401 and 403 the authorization middleware returns, then answers as usual.</summary>
internal sealed class SecurityLoggingResultHandler(ILoggerFactory loggers) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _inner = new();
    private readonly ILogger _logger = loggers.CreateLogger(SecurityLog.Category);

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);
        var method = context.Request.Method;
        var path = context.Request.Path.ToString();
        var ip = SecurityLog.RemoteIp(context);

        if (authorizeResult.Challenged)
        {
            // The handler caches its result for the request, so this does not validate the token again.
            var failure = (await context.AuthenticateAsync()).Failure;
            switch (failure)
            {
                case null:
                    SecurityLog.Anonymous(_logger, method, path, ip);
                    break;
                case SecurityTokenExpiredException:
                    SecurityLog.TokenExpired(_logger, method, path, ip);
                    break;
                default:
                    SecurityLog.TokenInvalid(_logger, method, path, ip, failure.Message);
                    break;
            }
        }
        else if (authorizeResult.Forbidden)
        {
            SecurityLog.Denied(_logger, context, Reason(context, authorizeResult.AuthorizationFailure));
        }

        await _inner.HandleAsync(next, context, policy, authorizeResult);
    }

    /// <summary>The endpoint's named policies (<c>Policies</c>) say more than the requirement types behind them.</summary>
    private static string Reason(HttpContext context, AuthorizationFailure? failure)
    {
        var policies = context.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).OfType<string>().ToList() ?? [];
        if (policies.Count > 0)
        {
            return $"policy {string.Join(", ", policies)}";
        }

        var requirements = failure?.FailedRequirements.Select(r => r.ToString()).OfType<string>().ToList() ?? [];
        return requirements.Count > 0 ? string.Join("; ", requirements) : "not authorized";
    }
}
