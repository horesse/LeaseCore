using System.Reflection;
using JasperFx;
using JasperFx.CodeGeneration;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Builder;
using Wolverine.Http;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// Puts the <see cref="RequiresFeatureAttribute"/> of an endpoint's method and of its class into the endpoint's
/// metadata, where <see cref="TenancySetup.UseTenantFeatures"/> reads it: a module marks a whole <c>*Endpoints</c>
/// class of a paid function once.
/// </summary>
public sealed class RequiredFeaturePolicy : IHttpPolicy
{
    public void Apply(IReadOnlyList<HttpChain> chains, GenerationRules rules, IServiceContainer container)
    {
        ArgumentNullException.ThrowIfNull(chains);
        foreach (var chain in chains)
        {
            var required = (chain.Method.HandlerType.GetCustomAttributes<RequiresFeatureAttribute>())
                .Concat(chain.Method.Method.GetCustomAttributes<RequiresFeatureAttribute>());
            foreach (var feature in required)
            {
                chain.Metadata.WithMetadata(feature);
            }
        }
    }
}
