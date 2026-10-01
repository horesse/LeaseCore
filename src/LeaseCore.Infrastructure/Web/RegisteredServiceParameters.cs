using System.Reflection;
using JasperFx;
using JasperFx.CodeGeneration.Model;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Http;
using Wolverine.Http.CodeGen;

namespace LeaseCore.Infrastructure.Web;

/// <summary>
/// Wolverine reads the first concrete class among an endpoint's parameters as the JSON body, even when the container
/// has it as a service: a POST without a body that takes <c>ApplicationReview</c> would try to deserialize the review
/// from the request. As in Minimal API, a parameter whose class is registered in the container is a service. The
/// registrations are read from the service collection itself: Wolverine's container also answers for any class it
/// could build, request records included.
/// </summary>
public sealed class RegisteredServiceParameters(IServiceCollection services) : IParameterStrategy
{
    private readonly HashSet<Type> _registered = services.Where(d => !d.IsKeyedService).Select(d => d.ServiceType).ToHashSet();

    public bool TryMatch(HttpChain chain, IServiceContainer container, ParameterInfo parameter, out Variable? variable)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        variable = null;

        // Resolved later in the code generation, as for [FromServices].
        return parameter.ParameterType is { IsClass: true, IsAbstract: false } type && _registered.Contains(type);
    }
}
