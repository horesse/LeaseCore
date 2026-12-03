using System.Text.Json.Nodes;
using LeaseCore.SharedKernel.Masking;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Wolverine.Http;

namespace LeaseCore.Infrastructure.Web;

/// <summary>
/// Makes the OpenAPI document describe what the API really sends, so the SPA's generated client (orval, see
/// docs/web-api-client.md) gets exact types and readable names.
/// </summary>
public static class OpenApiContract
{
    public static OpenApiOptions UseLeaseCoreContract(this OpenApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.AddOperationTransformer(new Operations());
        options.AddSchemaTransformer(new NumbersAreNumbers());
        options.AddSchemaTransformer(new EnumsAndMasks());
        options.AddSchemaTransformer(new EveryPropertyIsWritten());
        options.AddDocumentTransformer(new LenientRequests());

        // The server address is the host this API happens to listen on (a random port in the tests); the SPA and Scalar
        // call their own origin, and the committed document must not change from run to run.
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Servers = null;
            return Task.CompletedTask;
        });
        return options;
    }

    /// <summary>
    /// The operation is named after its endpoint method, <c>DealEndpoints.Board</c> → <c>dealBoard</c>, which the
    /// client turns into <c>dealBoard()</c> and <c>useDealBoard()</c>. Wolverine's default <c>GET_api_deals</c> is
    /// also its summary and description, which say nothing; they are dropped. A body the endpoint reads itself
    /// (<see cref="OptionalBodyAttribute{T}"/>) is described as an optional JSON body.
    /// </summary>
    private sealed class Operations : IOpenApiOperationTransformer
    {
        public async Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
        {
            var metadata = context.Description.ActionDescriptor.EndpointMetadata;
            if (metadata.OfType<HttpChain>().FirstOrDefault() is not { } chain)
            {
                return;
            }

            if (operation.Summary?.Contains("_api_", StringComparison.Ordinal) == true)
            {
                operation.Summary = null;
            }

            if (operation.Description?.Contains("_api_", StringComparison.Ordinal) == true)
            {
                operation.Description = null;
            }

            var type = chain.Method.HandlerType.Name;
            var prefix = type.EndsWith("Endpoints", StringComparison.Ordinal) ? type[..^"Endpoints".Length] : type;
            operation.OperationId = char.ToLowerInvariant(prefix[0]) + prefix[1..] + chain.Method.Method.Name;

            // [AsParameters] filters keep the C# name (?Search=); query binding ignores case, the client should not.
            foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
            {
                if (parameter.In == ParameterLocation.Query && parameter.Name is [var first, ..] name && char.IsUpper(first))
                {
                    parameter.Name = char.ToLowerInvariant(first) + name[1..];
                }
            }

            await DescribeAnswerAsync(operation, context, chain, cancellationToken);

            if (operation.RequestBody is null && metadata.OfType<IAcceptsMetadata>().FirstOrDefault(m => m.RequestType is not null) is { } accepts)
            {
                var schema = await context.GetOrCreateSchemaAsync(accepts.RequestType!, null, cancellationToken);
                operation.RequestBody = new OpenApiRequestBody
                {
                    Required = !accepts.IsOptional,
                    Content = accepts.ContentTypes.ToDictionary<string, string, IOpenApiMediaType>(t => t, _ => new OpenApiMediaType { Schema = schema }),
                };
            }
        }
    }

    /// <summary>
    /// An endpoint that returns a bare <see cref="IResult"/> (a file, an empty answer) is described as the empty object
    /// <c>IResult</c>, which is not what it sends: the answer has no JSON schema. <c>JsonHttpResult&lt;T&gt;</c> is
    /// not described at all: it is JSON of <c>T</c>.
    /// </summary>
    private static async Task DescribeAnswerAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, HttpChain chain, CancellationToken cancellationToken)
    {
        foreach (var response in operation.Responses?.Values.OfType<OpenApiResponse>() ?? [])
        {
            if (response.Content?.Values.Any(m => m.Schema is OpenApiSchemaReference { Reference.Id: "IResult" }) == true)
            {
                response.Content = null;
            }
        }

        var returned = chain.Method.ReturnType is { IsGenericType: true } task && task.GetGenericTypeDefinition() == typeof(Task<>)
            ? task.GetGenericArguments()[0]
            : chain.Method.ReturnType;
        if (returned is { IsGenericType: true } && returned.GetGenericTypeDefinition() == typeof(JsonHttpResult<>)
            && operation.Responses?.TryGetValue("200", out var ok) == true && ok is OpenApiResponse answer && answer.Content is null or { Count: 0 })
        {
            var schema = await context.GetOrCreateSchemaAsync(returned.GetGenericArguments()[0], null, cancellationToken);
            answer.Content = new Dictionary<string, IOpenApiMediaType> { ["application/json"] = new OpenApiMediaType { Schema = schema } };
        }
    }

    /// <summary>
    /// The web serializer reads numbers from strings too (<c>JsonSerializerDefaults.Web</c>), so the generator writes
    /// <c>["integer", "string"]</c> with a pattern. The API always writes numbers, and the client sends them.
    /// </summary>
    private sealed class NumbersAreNumbers : IOpenApiSchemaTransformer
    {
        public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
        {
            if (schema.Type is { } type
                && (type & (JsonSchemaType.Integer | JsonSchemaType.Number)) != 0
                && (type & JsonSchemaType.String) != 0)
            {
                schema.Type = type & ~JsonSchemaType.String;
                schema.Pattern = null;
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// ORG-9 masks a sensitive field that is not a string with a converter of its own (<c>SensitiveDataMasking</c>), and
    /// the generator describes an enum behind a custom converter as anything (<c>{}</c>), which also leaks into the
    /// enum's shared schema, as does <c>null</c> when the first use of the enum is nullable. The enum gets its names back; the sensitive field becomes a schema of its own that also
    /// admits the mask «***» a caller without <c>pii.read</c> receives.
    /// </summary>
    private sealed class EnumsAndMasks : IOpenApiSchemaTransformer
    {
        public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
        {
            var typeInfo = context.JsonTypeInfo;
            // The shared enum schema lists the names only: a nullable use adds null where it refers to it.
            if (context.JsonPropertyInfo is null && (Nullable.GetUnderlyingType(typeInfo.Type) ?? typeInfo.Type) is { IsEnum: true } enumType)
            {
                schema.Type = JsonSchemaType.String;
                schema.Enum = [.. Enum.GetNames(enumType).Select(name => (JsonNode)name)];
            }

            if (typeInfo.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object || schema.Properties is null)
            {
                return Task.CompletedTask;
            }

            foreach (var property in typeInfo.Properties)
            {
                var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                if (property.AttributeProvider?.IsDefined(typeof(SensitiveAttribute), inherit: true) != true
                    || type == typeof(string)
                    || typeof(JsonNode).IsAssignableFrom(type)
                    || !schema.Properties.ContainsKey(property.Name))
                {
                    continue;
                }

                var nullable = type != property.PropertyType || !property.PropertyType.IsValueType;
                var masked = new OpenApiSchema { Type = JsonSchemaType.String | (nullable ? JsonSchemaType.Null : 0) };
                if (type.IsEnum)
                {
                    masked.Enum = [.. Enum.GetNames(type).Select(name => (JsonNode)name), Mask.Hidden];
                    if (nullable)
                    {
                        masked.Enum.Add(null!);
                    }
                }

                schema.Properties[property.Name] = masked;
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// The API writes every property of an answer (no ignore conditions), but the generator lists as required only
    /// constructor parameters and <c>required</c> members: an <c>init</c> property with a default came out optional.
    /// Every property is required here; the ones the generator left optional are remembered for
    /// <see cref="LenientRequests"/>, which makes them optional again in a schema requests use too.
    /// </summary>
    private sealed class EveryPropertyIsWritten : IOpenApiSchemaTransformer
    {
        public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
        {
            if (context.JsonTypeInfo.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object || schema.Properties is not { Count: > 0 })
            {
                return Task.CompletedTask;
            }

            schema.Required ??= new HashSet<string>();
            var optional = schema.Properties.Keys.Where(name => !schema.Required.Contains(name)).ToHashSet();
            if (optional.Count > 0)
            {
                schema.Required.UnionWith(optional);
                schema.Metadata ??= new Dictionary<string, object>();
                schema.Metadata[OptionalInRequests] = optional;
            }

            return Task.CompletedTask;
        }
    }

    private const string OptionalInRequests = "leasecore-optional-in-requests";

    /// <summary>
    /// Every property is required, which is true of an answer but not of a request: a property the caller leaves out is
    /// read as <c>null</c> or its default. In the schemas only requests use, a nullable property, one with a default and
    /// one the generator left optional are optional, so the client may send <c>{ comment }</c> alone. In the schemas
    /// answers use, a default is dropped: the property is always there, and a default would make it optional in the
    /// client's type.
    /// </summary>
    private sealed class LenientRequests : IOpenApiDocumentTransformer
    {
        public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
        {
            var operations = document.Paths.Values.SelectMany(p => p.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>()).ToList();
            var requests = new HashSet<string>();
            var answers = new HashSet<string>();
            var inline = new List<OpenApiSchema>();
            foreach (var operation in operations)
            {
                foreach (var media in operation.RequestBody?.Content?.Values ?? Enumerable.Empty<IOpenApiMediaType>())
                {
                    Collect(document, media.Schema, requests, inline);
                }

                foreach (var media in (operation.Responses?.Values ?? Enumerable.Empty<IOpenApiResponse>()).SelectMany(r => r.Content?.Values ?? Enumerable.Empty<IOpenApiMediaType>()))
                {
                    Collect(document, media.Schema, answers, null);
                }
            }

            var schemas = document.Components?.Schemas;
            foreach (var id in requests.Except(answers))
            {
                if (schemas?.TryGetValue(id, out var schema) == true && schema is OpenApiSchema own)
                {
                    Relax(own);
                }
            }

            inline.ForEach(Relax);

            // A schema both sides use keeps the generator's optional properties: a request may leave them out, and
            // a computed property (ApplicationDocument.TotalCost) is written but never read.
            foreach (var id in requests.Intersect(answers))
            {
                if (schemas?.TryGetValue(id, out var schema) == true && schema is OpenApiSchema own
                    && own.Metadata?.TryGetValue(OptionalInRequests, out var value) == true && value is HashSet<string> optional)
                {
                    own.Required?.ExceptWith(optional);
                }
            }

            foreach (var id in answers)
            {
                if (schemas?.TryGetValue(id, out var schema) == true && schema is OpenApiSchema own)
                {
                    foreach (var property in own.Properties?.Values.OfType<OpenApiSchema>() ?? [])
                    {
                        property.Default = null;
                    }
                }
            }

            foreach (var schema in (schemas?.Values.OfType<OpenApiSchema>() ?? []).Concat(inline))
            {
                schema.Metadata?.Remove(OptionalInRequests);

                // An enum first met as nullable gets null among its values; every nullable use already adds null itself.
                if (schema.Enum is { Count: > 0 } values && values.Any(v => v is null))
                {
                    schema.Enum = [.. values.Where(v => v is not null)];
                    schema.Type = JsonSchemaType.String;
                }
            }

            return Task.CompletedTask;
        }

        private static void Relax(OpenApiSchema schema)
        {
            if (schema.Required is null || schema.Properties is null)
            {
                return;
            }

            var optional = schema.Metadata is { } meta && meta.TryGetValue(OptionalInRequests, out var value) ? value as HashSet<string> : null;
            foreach (var (name, property) in schema.Properties)
            {
                if (property is OpenApiSchemaReference)
                {
                    if (optional?.Contains(name) == true)
                    {
                        schema.Required.Remove(name);
                    }

                    continue;
                }

                if (optional?.Contains(name) == true
                    || property.Default is not null
                    || property.Type?.HasFlag(JsonSchemaType.Null) == true
                    || property.OneOf?.Any(o => o.Type == JsonSchemaType.Null) == true
                    || property.AnyOf?.Any(o => o.Type == JsonSchemaType.Null) == true)
                {
                    schema.Required.Remove(name);
                }
            }
        }

        /// <summary>The component schemas <paramref name="schema"/> refers to, and its inline object schemas.</summary>
        private static void Collect(OpenApiDocument document, IOpenApiSchema? schema, HashSet<string> ids, List<OpenApiSchema>? inline)
        {
            switch (schema)
            {
                case null:
                    return;
                case OpenApiSchemaReference reference:
                    if (reference.Reference.Id is { } id && ids.Add(id) && document.Components?.Schemas?.TryGetValue(id, out var target) == true)
                    {
                        Collect(document, target, ids, null);
                    }

                    return;
                case OpenApiSchema own:
                    inline?.Add(own);
                    break;
            }

            var children = (schema.Properties?.Values ?? Enumerable.Empty<IOpenApiSchema>())
                .Concat(schema.AllOf ?? []).Concat(schema.OneOf ?? []).Concat(schema.AnyOf ?? [])
                .Append(schema.Items).Append(schema.AdditionalProperties);
            foreach (var child in children)
            {
                Collect(document, child, ids, inline);
            }
        }
    }
}
