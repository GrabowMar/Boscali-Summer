using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BoscaliSummer.Features.Airframes.Domain;

internal sealed class HangarPreset
{
    public string Name = "";
    public string[] Stations = Array.Empty<string>();
    public float Fuel;
    public string Livery = "";
    public string Variant = "";
    public string[] Parts = Array.Empty<string>();

    // Station order is significant. The same tuning parts can be fitted in any order.
    public bool Matches(HangarPreset other, bool includeTuning = true)
    {
        if (other == null || Livery != other.Livery || Variant != other.Variant || !(Math.Abs(Fuel - other.Fuel) <= 0.0001f)
            || Stations.Length != other.Stations.Length) return false;
        for (int i = 0; i < Stations.Length; i++)
            if (Stations[i] != other.Stations[i]) return false;
        if (!includeTuning) return true;
        if (Parts.Length != other.Parts.Length) return false;
        for (int i = 0; i < Parts.Length; i++)
        {
            // Imported setups can contain repeated ids. Match each occurrence only once.
            int balance = 0;
            for (int j = 0; j < Parts.Length; j++)
            {
                if (Parts[j] == Parts[i]) balance++;
                if (other.Parts[j] == Parts[i]) balance--;
            }
            if (balance != 0) return false;
        }
        return true;
    }
}

/// <summary>
/// The player's saved hangar setups, numbered slots per aircraft (weapons, fuel, livery, variant, tuning parts), and how
/// they are written to and read from one config line.
/// </summary>
internal sealed class HangarPresets
{
    public const int Slots = 10;
    public const int NameLimit = 20;
    private const int MaxAircraft = 256;
    private const int MaxKeys = 128;
    private const int MaxKeyChars = 16000;
    // At most four Base64 characters per UTF-16 code unit, plus separators, name and numeric fields.
    private const int MaxRecordLength = 4 * (MaxKeyChars + NameLimit) + 2 * MaxKeys + 64;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private readonly SortedDictionary<string, HangarPreset[]> entries = new(StringComparer.Ordinal);

    public HangarPreset Get(string aircraftKey, int slot) =>
        (uint)slot < Slots && aircraftKey != null && entries.TryGetValue(aircraftKey, out HangarPreset[] row)
            ? row[slot] : null;

    public void Set(string aircraftKey, int slot, HangarPreset preset)
    {
        if (string.IsNullOrWhiteSpace(aircraftKey) || (uint)slot >= Slots) return;
        if (preset == null)
        {
            if (entries.TryGetValue(aircraftKey, out HangarPreset[] existing))
            {
                existing[slot] = null;
                if (Array.TrueForAll(existing, p => p == null)) entries.Remove(aircraftKey);
            }
            return;
        }

        if (!(preset.Fuel >= 0f && preset.Fuel <= 1f) || preset.Stations == null || preset.Parts == null ||
            preset.Stations.Length > MaxKeys || preset.Parts.Length > MaxKeys) return;
        long chars = (long)aircraftKey.Length + (preset.Livery?.Length ?? 0) + (preset.Variant?.Length ?? 0);
        foreach (string key in preset.Stations) chars += key?.Length ?? 0;
        foreach (string key in preset.Parts) chars += key?.Length ?? 0;
        if (chars > MaxKeyChars) return;

        string name = (preset.Name ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
        int length = Math.Min(name.Length, NameLimit);
        if (length > 0 && char.IsHighSurrogate(name[length - 1])) length--;

        if (!entries.TryGetValue(aircraftKey, out HangarPreset[] row))
        {
            if (entries.Count >= MaxAircraft) return;
            entries.Add(aircraftKey, row = new HangarPreset[Slots]);
        }
        row[slot] = new HangarPreset
        {
            Name = name.Substring(0, length), Fuel = preset.Fuel, Livery = preset.Livery ?? "", Variant = preset.Variant ?? "",
            Parts = Array.ConvertAll(preset.Parts, key => key ?? ""),
            Stations = Array.ConvertAll(preset.Stations, key => key ?? ""),
        };
    }

    // One config line. Version each slot independently so a damaged entry cannot discard its neighbours.
    // Encode every opaque key separately. "-" denotes zero stations, "" denotes one empty station.
    private static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));
    private static string Decode(string value) => Utf8.GetString(Convert.FromBase64String(value));
    private static string Pack(string[] keys) => keys.Length == 0 ? "-" : string.Join(",", Array.ConvertAll(keys, Encode));

    private static string[] Unpack(string raw)
    {
        if (raw == "-") return Array.Empty<string>();
        string[] fields = raw.Split(',', MaxKeys + 1);
        if (fields.Length > MaxKeys) throw new FormatException("Too many preset keys.");
        return Array.ConvertAll(fields, Decode);
    }

    public string Format()
    {
        var text = new StringBuilder();
        foreach (var entry in entries)
        {
            for (int i = 0; i < Slots; i++)
            {
                HangarPreset p = entry.Value[i];
                if (p == null) continue;
                if (text.Length != 0) text.Append(';');
                text.Append("1|").Append(Encode(entry.Key)).Append('|').Append(i.ToString(Invariant))
                    .Append('|').Append(Encode(p.Name)).Append('|').Append(p.Fuel.ToString("R", Invariant))
                    .Append('|').Append(Encode(p.Livery)).Append('|').Append(Encode(p.Variant))
                    .Append('|').Append(Pack(p.Parts)).Append('|').Append(Pack(p.Stations));
            }
        }
        return text.ToString();
    }

    public static HangarPresets Parse(string raw)
    {
        var result = new HangarPresets();
        if (string.IsNullOrEmpty(raw)) return result;
        foreach (string record in raw.Split(';', MaxAircraft * Slots + 1))
        {
            if (record.Length > MaxRecordLength) continue;
            string[] fields = record.Split('|', 10);
            if (fields.Length != 9 || fields[0] != "1" ||
                !int.TryParse(fields[2], NumberStyles.None, Invariant, out int slot) || (uint)slot >= Slots ||
                !float.TryParse(fields[4], NumberStyles.Float, Invariant, out float fuel)) continue;
            try
            {
                result.Set(Decode(fields[1]), slot, new HangarPreset
                {
                    Name = Decode(fields[3]), Fuel = fuel, Livery = Decode(fields[5]),
                    Variant = Decode(fields[6]), Parts = TuningRules.TrimToBudget(Unpack(fields[7])), Stations = Unpack(fields[8]),
                });
            }
            catch (FormatException) { continue; }
            catch (DecoderFallbackException) { continue; }
        }
        return result;
    }
}
