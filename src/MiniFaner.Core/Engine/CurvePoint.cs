using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniFaner.Core.Engine;

[JsonConverter(typeof(CurvePointConverter))]
public readonly struct CurvePoint
{
    public CurvePoint(int temperatureC, double dutyFraction)
    {
        TemperatureC = temperatureC;
        DutyFraction = dutyFraction;
    }

    public int TemperatureC { get; }

    public double DutyFraction { get; }
}

public sealed class CurvePointConverter : JsonConverter<CurvePoint>
{
    public override CurvePoint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("curve_point_array_expected");
        }

        reader.Read();
        int temperature = reader.GetInt32();
        reader.Read();
        double fraction = reader.GetDouble();
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray)
        {
            throw new JsonException("curve_point_two_values_expected");
        }

        return new CurvePoint(temperature, fraction);
    }

    public override void Write(Utf8JsonWriter writer, CurvePoint value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.TemperatureC);
        writer.WriteNumberValue(Math.Round(value.DutyFraction, 3));
        writer.WriteEndArray();
    }
}
