using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Security;

/// <summary>
/// ORG-9: masks <see cref="SensitiveAttribute"/> fields in API answers for a caller who does not hold <c>party.pii</c>
/// where the record is (docs/authorization.md). An object of a unit (<see cref="IUnitOwned"/>) is unmasked when the
/// caller holds the permission in its unit; anything else only when they hold it wherever they see parties. A
/// System.Text.Json contract modifier on the HTTP serializer options: a string (or JSON) field is replaced by its
/// mask, any other type (a date, a status) is written as «***». Only answers are masked; requests read as usual, and
/// what modules store or send each other is serialized with options of their own.
/// </summary>
public sealed class SensitiveDataMasking(IHttpContextAccessor accessor)
{
    private const string OwnersKey = "masking:owners";

    /// <summary>
    /// Whether the current caller reads sensitive data unmasked: of the unit object being written, if any, otherwise
    /// wherever they see parties. Outside a request nothing is shown.
    /// </summary>
    public bool CanRead => accessor.HttpContext is { } http
        && (http.Items[OwnersKey] is Stack<string> { Count: > 0 } owners ? CanReadSensitive(http, owners.Peek()) : CanReadSensitive(http));

    /// <summary>The current caller reads sensitive data of a record of <paramref name="ownerUnitPath"/> (or of no unit) unmasked.</summary>
    public bool CanReadAt(string? ownerUnitPath) =>
        accessor.HttpContext is { } http && (ownerUnitPath is null ? CanReadSensitive(http) : CanReadSensitive(http, ownerUnitPath));

    /// <summary>The caller reads sensitive data of a record of <paramref name="ownerUnitPath"/> unmasked.</summary>
    public static bool CanReadSensitive(HttpContext http, string ownerUnitPath)
    {
        ArgumentNullException.ThrowIfNull(http);
        return CallerAccess.Of(http).HoldsEverywhere(Permissions.PartyPii)
            || (http.RequestServices.GetService<UnitScope>() is { } scope && scope.Holds(Permissions.PartyPii, ownerUnitPath));
    }

    /// <summary>
    /// The caller reads sensitive data unmasked wherever they see parties: they hold <c>party.pii</c> in every unit where
    /// they hold <c>party.read</c>. For answers about no single unit.
    /// </summary>
    public static bool CanReadSensitive(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var access = CallerAccess.Of(http);
        if (access.HoldsEverywhere(Permissions.PartyPii))
        {
            return true;
        }

        if (!access.Holds(Permissions.PartyPii) || http.RequestServices.GetService<UnitScope>() is not { } scope)
        {
            return false;
        }

        var pii = scope.UnitsOf(Permissions.PartyPii);
        var read = scope.UnitsOf(Permissions.PartyRead);
        return read.Roots.All(r => pii.Roots.Any(p => UnitSet.IsWithin(r, p))) && read.Exact.All(e => pii.Contains(e.Path));
    }

    public void Modify(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        // An object of a unit decides for the sensitive fields within it, nested ones included.
        if (typeof(IUnitOwned).IsAssignableFrom(typeInfo.Type))
        {
            typeInfo.OnSerializing = owner => Owners()?.Push(((IUnitOwned)owner).OwnerUnitPath);
            typeInfo.OnSerialized = _ => Owners()?.TryPop(out string? _);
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

    private Stack<string>? Owners()
    {
        if (accessor.HttpContext is not { } http)
        {
            return null;
        }

        if (http.Items[OwnersKey] is not Stack<string> owners)
        {
            owners = new Stack<string>();
            http.Items[OwnersKey] = owners;
        }

        return owners;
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
