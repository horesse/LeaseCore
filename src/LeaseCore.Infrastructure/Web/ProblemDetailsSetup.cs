using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using FluentValidation;
using LeaseCore.Infrastructure.Security;
using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace LeaseCore.Infrastructure.Web;

/// <summary>Maps domain errors to RFC 7807 responses with a readable message, never a bare 500.</summary>
public sealed class DomainExceptionHandler(IProblemDetailsService problemDetails, ILoggerFactory loggers) : IExceptionHandler
{
    private readonly ILogger _security = loggers.CreateLogger(SecurityLog.Category);

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            NotFoundException => (StatusCodes.Status404NotFound, "Не найдено"),
            ConflictException => (StatusCodes.Status409Conflict, "Конфликт"),
            ForbiddenException => (StatusCodes.Status403Forbidden, "Недостаточно прав"),
            DomainException => (StatusCodes.Status422UnprocessableEntity, "Нарушено бизнес-правило"),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Данные изменены другим пользователем"),

            // Someone appended to the stream between the read and the save (docs/marten.md): the same answer as EF's.
            JasperFx.ConcurrencyException or Marten.Exceptions.StreamLockedException
                => (StatusCodes.Status409Conflict, "Данные изменены другим пользователем"),
            JasperFx.Events.ExistingStreamIdCollisionException or Marten.Exceptions.ExistingStreamIdCollisionException or JasperFx.DocumentAlreadyExistsException
                => (StatusCodes.Status409Conflict, "Запись уже существует"),
            Marten.Exceptions.MartenCommandException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
                => (StatusCodes.Status409Conflict, "Запись уже существует"),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
                => (StatusCodes.Status409Conflict, "Запись уже существует"),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation } }
                => (StatusCodes.Status409Conflict, "Период пересекается с существующим"),

            // A deferred constraint fails on commit, outside SaveChanges, so the error is not wrapped.
            PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation } => (StatusCodes.Status409Conflict, "Период пересекается с существующим"),
            _ => (0, null),
        };

        if (status == 0)
        {
            return false;
        }

        // A handled domain error is an answer, not a failure: only a refused access is worth a line (security).
        if (exception is ForbiddenException)
        {
            SecurityLog.Denied(_security, httpContext, exception.Message);
        }

        httpContext.Response.StatusCode = status;
        var context = new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = { Status = status, Title = title, Detail = exception is DomainException ? exception.Message : null },
        };
        if (exception is DomainValidationException { Errors: var errors })
        {
            context.ProblemDetails.Extensions["errors"] = errors;
        }

        // The web app tells a limit of the plan from another rule: it offers the administrator the plan's page.
        if (exception is Tenancy.QuotaExceededException quota)
        {
            context.ProblemDetails.Extensions["code"] = Tenancy.QuotaExceededException.Code;
            context.ProblemDetails.Extensions["resource"] = quota.Resource;
        }

        return await problemDetails.TryWriteAsync(context);
    }
}

/// <summary>Runs the FluentValidation validator for <typeparamref name="T"/> before the handler (400 with field errors).</summary>
public sealed class ValidationFilter<T> : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var validator = context.HttpContext.RequestServices.GetService<IValidator<T>>();
        if (validator is not null && context.Arguments.OfType<T>().FirstOrDefault() is { } argument)
        {
            var result = await validator.ValidateAsync(argument, context.HttpContext.RequestAborted);
            if (!result.IsValid)
            {
                return TypedResults.ValidationProblem(result.ToDictionary());
            }
        }

        return await next(context);
    }
}

public static class WebSetup
{
    public static IServiceCollection AddLeaseCoreWeb(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddHttpContextAccessor();
        services.AddSingleton<SensitiveDataMasking>();
        services.AddOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>().Configure<SensitiveDataMasking>((o, masking) =>
        {
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());

            // ORG-9: sensitive fields leave the API masked for a caller without pii.read.
            o.SerializerOptions.TypeInfoResolver = (o.SerializerOptions.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver())
                .WithAddedModifier(masking.Modify);
        });
        services.AddExceptionHandler<DomainExceptionHandler>();
        return services;
    }

    public static RouteHandlerBuilder Validate<T>(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<ValidationFilter<T>>();
}
