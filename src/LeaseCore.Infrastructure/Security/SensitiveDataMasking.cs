using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.SharedKernel.Masking;
using Microsoft.AspNetCore.Http;

namespace LeaseCore.Infrastructure.Security;

/// <summary>
/// ORG-9: masks <see cref="SensitiveAttribute"/> fields in API answers for a caller OpenFGA does not give
/// <c>pii_reader</c> (the <c>pii.read</c> role of an employee, docs/authorization.md). A
/// System.Text.Json contract modifier on the HTTP serializer options: a string (or JSON) field is replaced by its
/// mask, any other type (a date, a status) is written as «***». Only answers are masked; requests read as usual, and
/// what modules store or send each other is serialized with options of their own.
/// </summary>
public sealed class SensitiveDataMasking(IHttpContextAccessor accessor)
{
    /// <summary>Whether the current caller reads sensitive data unmasked. Outside a request nothing is shown.</summary>
    public bool CanRead => CallerAccess.Of(accessor.HttpContext).Has(AccessModel.CompanyRelations.PiiReader);

    public static bool CanReadSensitive(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return CallerAccess.Of(http).Has(AccessModel.CompanyRelations.PiiReader);
    }

    public void Modify(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (var property in typeInfo.Properties)
        {
            if (property.AttributeProvider?.GetCustomAttributes(typeof(SensitiveAttribute), inherit: true) is not [SensitiveAttribute attribute, ..])
            {
                continue;
            }

            var applies = Condition(typeInfo.Type, attribute.When);
            if (property.PropertyType == typeof(string) && property.Get is { } getString)
            {
                property.Get = owner => getString(owner) is string value && !CanRead && applies(owner) ? Mask.Apply(value, attribute.Mode) : getString(owner);
            }
            else if (typeof(JsonNode).IsAssignableFrom(property.PropertyType) && property.Get is { } getNode)
            {
                property.Get = owner => getNode(owner) is JsonNode && !CanRead && applies(owner) ? JsonValue.Create(Mask.Hidden) : getNode(owner);
            }
            else
            {
                if (attribute.When is not null)
                {
                    throw new InvalidOperationException(
                        $"{typeInfo.Type.Name}.{property.Name}: a conditional [Sensitive] is supported on string and JSON fields only.");
                }

                var converterType = typeof(MaskedConverter<>).MakeGenericType(property.PropertyType);
                property.CustomConverter = (JsonConverter)Activator.CreateInstance(converterType, this)!;
            }
        }
    }

    private static Func<object, bool> Condition(Type type, string? when)
    {
        if (when is null)
        {
            return _ => true;
        }

        var flag = type.GetProperty(when, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{type.Name}.{when} is not a property.");
        return owner => flag.GetValue(owner) is true;
    }

    /// <summary>Writes «***» instead of a value the caller may not read; reads as the type's own converter does.</summary>
    private sealed class MaskedConverter<T>(SensitiveDataMasking masking) : JsonConverter<T>
    {
        private JsonConverter<T>? _inner;

        public override bool HandleNull => true;

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<T>(ref reader, options);

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
            }
            else if (!masking.CanRead)
            {
                writer.WriteStringValue(Mask.Hidden);
            }
            else
            {
                _inner ??= (JsonConverter<T>)options.GetConverter(typeof(T));
                _inner.Write(writer, value, options);
            }
        }
    }
}
