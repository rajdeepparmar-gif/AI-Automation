using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyCompany.Api.Contracts;

[JsonConverter(typeof(LoginRequestJsonConverter))]
public sealed class LoginRequest
{
    public string? Identifier { get; init; }
    public string? Password { get; init; }
    public bool RememberMe { get; init; }

    [JsonIgnore]
    public bool RememberMeInvalid { get; init; }
}

/// <summary>
/// Strictly parses LoginRequest JSON fields so wrong types on identifier/password trigger 400 InvalidRequestData
/// while invalid rememberMe values map to the dedicated field validation error.
/// </summary>
public sealed class LoginRequestJsonConverter : JsonConverter<LoginRequest>
{
    public override LoginRequest? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("Expected JSON object.");
        }

        string? identifier = null;
        string? password = null;
        bool rememberMe = false;
        bool rememberMeInvalid = false;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return new LoginRequest
                {
                    Identifier = identifier,
                    Password = password,
                    RememberMe = rememberMe,
                    RememberMeInvalid = rememberMeInvalid
                };
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name.");
            }

            string? propertyName = reader.GetString();
            if (!reader.Read())
            {
                throw new JsonException("Unexpected end of JSON.");
            }

            if (string.Equals(propertyName, "identifier", StringComparison.OrdinalIgnoreCase))
            {
                identifier = reader.TokenType switch
                {
                    JsonTokenType.String => reader.GetString(),
                    JsonTokenType.Null => null,
                    _ => throw new JsonException("Invalid identifier field type.")
                };
            }
            else if (string.Equals(propertyName, "password", StringComparison.OrdinalIgnoreCase))
            {
                password = reader.TokenType switch
                {
                    JsonTokenType.String => reader.GetString(),
                    JsonTokenType.Null => null,
                    _ => throw new JsonException("Invalid password field type.")
                };
            }
            else if (string.Equals(propertyName, "rememberMe", StringComparison.OrdinalIgnoreCase))
            {
                if (reader.TokenType == JsonTokenType.True)
                {
                    rememberMe = true;
                    rememberMeInvalid = false;
                }
                else if (reader.TokenType == JsonTokenType.False)
                {
                    rememberMe = false;
                    rememberMeInvalid = false;
                }
                else
                {
                    // Consume any composite JSON value (object/array) cleanly and mark field invalid
                    if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    {
                        reader.Skip();
                    }
                    rememberMe = false;
                    rememberMeInvalid = true;
                }
            }
            else
            {
                reader.Skip();
            }
        }

        throw new JsonException("Unexpected end of JSON object.");
    }

    public override void Write(Utf8JsonWriter writer, LoginRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("identifier", value.Identifier);
        writer.WriteString("password", value.Password);
        writer.WriteBoolean("rememberMe", value.RememberMe);
        writer.WriteEndObject();
    }
}

public sealed record ApiMessageResponse(string Message);

public sealed record ApiDataResponse<T>(string Message, T Data);

public sealed record ApiValidationErrorResponse(
    string Message,
    IReadOnlyDictionary<string, string[]> Errors);
