using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace KaraokePro.Server.Api;

/// <summary>
/// Um campo obrigatório que falta, ou vem nulo, é erro de quem pediu: a leitura do corpo já recusa, em vez de
/// o nulo seguir adiante. Obrigatório é o texto, lista ou objeto declarado sem <c>?</c>, e cada item de uma lista.
/// </summary>
internal static class RequestBodies
{
    public static void Require(JsonSerializerOptions json)
    {
        json.RespectNullableAnnotations = true;
        json.TypeInfoResolver = (json.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(RequireWhatCannotBeNull);
    }

    private static void RequireWhatCannotBeNull(JsonTypeInfo type)
    {
        var nullability = new NullabilityInfoContext();
        var lists = new List<Func<object, object?>>();
        foreach (var property in type.Properties.Where(p => !p.PropertyType.IsValueType))
        {
            // A regra é para o que chega; uma resposta não deixa de sair por causa dela.
            property.IsGetNullable = true;
            if (property.AttributeProvider is PropertyInfo member && nullability.Create(member) is var declared)
            {
                property.IsRequired |= declared.WriteState == NullabilityState.NotNull;
                if (property.Get is { } read && declared.GenericTypeArguments is [{ WriteState: NullabilityState.NotNull, Type.IsValueType: false }])
                {
                    lists.Add(read);
                }
            }
        }

        if (lists.Count > 0)
        {
            type.OnDeserialized += body =>
            {
                if (lists.Any(read => read(body) is IEnumerable items && items.Cast<object?>().Contains(null)))
                {
                    throw new JsonException("Uma das listas tem um item nulo.");
                }
            };
        }
    }
}
