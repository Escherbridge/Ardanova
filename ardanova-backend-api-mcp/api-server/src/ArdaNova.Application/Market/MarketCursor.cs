namespace ArdaNova.Application.Market;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Keyset position of a market page: the sort it was issued for, that sort's key and the config id tie-break.
/// Opaque and unsigned on purpose: it only narrows an already visibility-filtered query.
/// </summary>
public sealed record MarketCursor(string Sort, string Key, string Id)
{
    private const int MaxLength = 512;

    public string Encode()
        => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new Wire { S = Sort, K = Key, I = Id }))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool TryDecode(string? text, out MarketCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength)
            return false;

        try
        {
            var padded = text.Replace('-', '+').Replace('_', '/');
            padded += (padded.Length % 4) switch { 2 => "==", 3 => "=", 0 => "", _ => throw new FormatException() };
            var wire = JsonSerializer.Deserialize<Wire>(Convert.FromBase64String(padded));
            if (wire is null || string.IsNullOrEmpty(wire.S) || string.IsNullOrEmpty(wire.K) || string.IsNullOrEmpty(wire.I))
                return false;
            if (!MarketSorts.All.Contains(wire.S))
                return false;

            cursor = new MarketCursor(wire.S, wire.K, wire.I);
            return true;
        }
        catch (Exception malformed) when (malformed is FormatException or JsonException or ArgumentException)
        {
            return false;
        }
    }

    public static string KeyOf(DateTime when) => when.Ticks.ToString(CultureInfo.InvariantCulture);

    public static string KeyOf(double number) => number.ToString("R", CultureInfo.InvariantCulture);

    public static string KeyOf(int number) => number.ToString(CultureInfo.InvariantCulture);

    public bool TryTime(out DateTime when)
    {
        when = default;
        if (!long.TryParse(Key, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
            return false;
        when = new DateTime(ticks, DateTimeKind.Utc);
        return true;
    }

    public bool TryNumber(out double number)
        => double.TryParse(Key, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    public bool TryCount(out int count)
        => int.TryParse(Key, NumberStyles.None, CultureInfo.InvariantCulture, out count);

    private sealed class Wire
    {
        [JsonPropertyName("s")] public string? S { get; set; }
        [JsonPropertyName("k")] public string? K { get; set; }
        [JsonPropertyName("i")] public string? I { get; set; }
    }
}
