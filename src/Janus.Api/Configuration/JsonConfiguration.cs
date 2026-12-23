using System.Text.Json;
using System.Text.Json.Serialization;

namespace Janus.Api.Configuration;

/// <summary>Lecture des corps de requête.</summary>
public static class JsonConfiguration
{
    /// <summary>Refuse, pour toutes les routes, ce que la base ne sait pas garder : la requête est illisible (400), pas en panne (500).</summary>
    public static IServiceCollection AddJanusJson(this IServiceCollection services) =>
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new StorableTextConverter()));

    // PostgreSQL n'accepte pas le caractère nul dans un texte ; aucun champ n'en a besoin.
    private sealed class StorableTextConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.GetString();
            return text is not null && text.Contains('\0', StringComparison.Ordinal) ? throw new JsonException("A text cannot contain a null character.") : text;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }
}
