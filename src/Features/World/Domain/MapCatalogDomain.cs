using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using Newtonsoft.Json;

namespace BoscaliSummer.Features.World.Domain;
#pragma warning disable 0649
[Serializable]
internal sealed class KitManifest
{
    public int version;
    public Kind[] kinds = Array.Empty<Kind>();

    [Serializable]
    internal sealed class Kind
    {
        public string name = "";
        public int variants, triangles;
        public bool solid;
        public string draw = "";
        public float radius;
    }

    public static KitManifest Parse(string json) =>
        JsonConvert.DeserializeObject<KitManifest>((json ?? "").TrimStart('\uFEFF'), new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

    public Kind Find(string name)
    {
        foreach (Kind kind in kinds ?? Array.Empty<Kind>())
            if (kind != null && string.Equals(kind.name, name, StringComparison.Ordinal)) return kind;
        return null;
    }
}

[Serializable]
internal sealed class MapManifest
{
    public const float SmallSize = 40960f, SupportedSize = 81920f, WideSize = 102400f, LargeSize = 163840f;
    public const int MaxWaterBlocks = 254, MaxTreesPer82Km = 500000, MaxNativeTrees = 720000;
    private static readonly string[] Biomes = { "tropical", "desert", "alpine", "arctic" };

    public string id, displayName, prefabName, workshopTag, hash, generator, biome, description;
    public bool wip;                                      // released unfinished
    public string space;                                  // above Savra's air: "vela" on the moon, "crown" beside the elevator's cable (SpaceSky)
    public string bundleHash = "";
    public long bundleBytes, seed;
    public float sizeX, sizeY, latitude, cell, heightFloor, heightSpan, detailScale = 1f;
    public int gridX, gridY, offsetX, offsetY, res, tile;
    public Pose camera = new Pose();
    public float[] tagColor;
    public ClimateProfile climate;
    public MissionWeather mission;
    public Dictionary<string, string> skins = new Dictionary<string, string>();
    public Grass grass = new Grass();
    public Forest[] forests = Array.Empty<Forest>();
    public string[] kinds = Array.Empty<string>();
    public string[] townKit = Array.Empty<string>();      // the game's town buildings scenery kind "townkit" names, by its variant byte
    public string[] townDonors = Array.Empty<string>();   // the game's map scenes holding them (Terrain1, Terrain_naval, Terrain_inland)
    public Strip[] strips = Array.Empty<Strip>();         // after Parse, the bases stand behind them
    public Strip[] bases = Array.Empty<Strip>();          // airbases that are not on open ground: on a float, in a hall, up a tower
    public Structure[] structures = Array.Empty<Structure>();
    public ModularBase[] modularBases = Array.Empty<ModularBase>();
    public Zone[] detail = Array.Empty<Zone>();
    public Lake[] lakes = Array.Empty<Lake>();
    public Water[] water = Array.Empty<Water>();
    public Lane[] lanes = Array.Empty<Lane>();
    public Way[] roads = Array.Empty<Way>();
    public CaveInfo caves;
    public View[] views = Array.Empty<View>();
    public Stats stats = new Stats();

    /// <summary>Null on a mesh bundle: the bake's GPU terrain (R8.1.9), whose height and nodes the runtime draws and collides with.</summary>
    public TerrainInfo terrain;

    /// <summary>map.json <c>terrain</c>: the base field (res x res R16 at <c>cell</c> m over floor .. floor + span), the quadtree
    /// depth and node count, the collider's hole boxes (5 floats each) and the fallback chunks' stride.</summary>
    [Serializable]
    internal sealed class TerrainInfo
    {
        public int res, depth, nodes, fallbackStride;
        public float cell, floor, span, residualH;
        public float[] holes = new float[0];
        public bool detail;
        public string[] layers = new string[0];
    }

    [Serializable] internal sealed class Pose { public float x, y, z, pitch, yaw, roll; }
    /// <summary>The weather of the map's own mission. windSpeed (m/s) and windHeading (degrees the wind blows towards) replace the
    /// base mission's wind; without a speed it keeps its own, times windScale. haze, air: MapAir.</summary>
    [Serializable] internal sealed class MissionWeather { public float conditions, cloudBaseM = 1800f, windScale = 1f, windSpeed, windHeading, haze = 1f; public float[] air; }
    [Serializable] internal sealed class Grass { public float density = 1f, bushes = 1f; public float[][] tints; }   // bushes: the share that stands in the grass

    [Serializable]
    internal sealed class Forest
    {
        public string name = "", mesh = "", texture = "";
        public float[] tint, lushColor, altitudeColor;
        public float scaleMin = 1f, scaleMax = 1f, altitudeMin, altitudeMax = 1000f;
        public int count;
    }

    [Serializable]
    internal sealed class Strip
    {
        public string name = "", role = "", surface = "", side = "", donor = "";
        public float x, y, z, length, width = 40f, padLength, padWidth;
        public int heading, oneWay;
        public float[] taxi = Array.Empty<float>();
        public float[] exits = Array.Empty<float>();
        public float[] service = Array.Empty<float>();
        public float[] pad = Array.Empty<float>();
        public float[] pave = Array.Empty<float>();
        public float[] pads = Array.Empty<float>();       // a base's landing pads: x, y, z, bearing of the open side, radius, how far either side of it one may approach

        public const int PadSize = 6;
        [JsonIgnore] public bool Based;                   // one of `bases`: no ground was made for it and the bundle knows nothing of it
        public bool HasAirfieldPlan => Based || length > 0f && width > 0f && taxi != null && taxi.Length >= 6 && taxi.Length % 6 == 0;

        /// <summary>The way from the middle of the nearest taxi lane to this place, and how long it is (endless without lanes).</summary>
        public (float dx, float dz, float metres) OffLane(float px, float pz)
        {
            (float dx, float dz, float metres) nearest = (0f, 0f, float.PositiveInfinity);
            for (int i = 0; taxi != null && i + 5 < taxi.Length; i += 6)
            {
                float ax = taxi[i], az = taxi[i + 2], dx = taxi[i + 3] - ax, dz = taxi[i + 5] - az, span = dx * dx + dz * dz;
                float t = span > 0f ? Math.Max(0f, Math.Min(1f, ((px - ax) * dx + (pz - az) * dz) / span)) : 0f;
                float ox = px - ax - dx * t, oz = pz - az - dz * t;
                float metres = (float)Math.Sqrt(ox * ox + oz * oz);
                if (metres < nearest.metres) nearest = (ox, oz, metres);
            }
            return nearest;
        }
    }

    [Serializable] internal sealed class Structure { public string type = "", side = ""; public float x, y, z, yaw; public int airbase = -1; public bool scenery; }
    [Serializable]
    internal sealed class ModularBase
    {
        public string id = "", name = "", archetype = "", side = "";
        public int tier = 1, seed;
        public float x, y, z, heading, slopeDeg, waterDepth, footprintRadius;
        public string[] modules = Array.Empty<string>();
    }
    [Serializable] internal sealed class Zone { public float x, z, radius; }
    [Serializable] internal sealed class Lake { public float x, z, level, area; public float[] color; }
    /// <summary>A swimmable water box for the game's WaterBlock: <c>y</c> is the surface, <c>sy</c> the depth below it, yaw clockwise from north.</summary>
    [Serializable]
    internal sealed class Water
    {
        public string kind = "";
        public float x, y, z, sx, sy, sz, yaw;

        public bool Valid => AllFinite(x, y, z, sx, sy, sz, yaw) && sx > 0f && sy > 0f && sz > 0f;

        private static bool AllFinite(params float[] values)
        {
            foreach (float v in values) if (float.IsNaN(v) || float.IsInfinity(v)) return false;
            return true;
        }
    }

    [Serializable] internal sealed class Lane { public float[] points = Array.Empty<float>(); }
    [Serializable] internal sealed class Way { public string kind = ""; public float[] points = Array.Empty<float>(); }
    [Serializable] internal sealed class View { public string name = ""; public float x, y, z, heading, pitch; }

    [Serializable]
    internal sealed class Stats
    {
        public long worldgenSeed;
        public float landPercent, shallowPercent, fastIcePercent, peak, gulfKm;
        public int islands, islets, forestTrees, streetTrees, scenery, sceneryTriangles, solid, lakes;
    }

    public static MapManifest Parse(string json)
    {
        var settings = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore, DateParseHandling = DateParseHandling.None };
        settings.Converters.Add(new WholeNumbers());
        MapManifest map = JsonConvert.DeserializeObject<MapManifest>((json ?? "").TrimStart('\uFEFF'), settings);
        map?.ClearHelipads();
        if (map?.bases == null || map.bases.Length == 0) return map;
        var all = new List<Strip>(map.strips ?? Array.Empty<Strip>());
        foreach (Strip b in map.bases)
        {
            if (b != null) { b.Based = true; b.surface = "deck"; }
            all.Add(b);
        }
        map.strips = all.ToArray();
        return map;
    }

    // Two baked fields have a helipad so close to a taxi lane that its rim, 2 m high, stands in the lane. mapgen/airport.py (CLEAR) keeps them apart by now.
    private void ClearHelipads()
    {
        foreach (Structure pad in structures ?? Array.Empty<Structure>())
        {
            if (pad == null || pad.type != "Helipad" || strips == null || pad.airbase < 0 || pad.airbase >= strips.Length) continue;
            Strip strip = strips[pad.airbase];
            (float dx, float dz, float metres) = strip.OffLane(pad.x, pad.z);
            if (metres is < 1f or > 32f) continue;
            dx *= 33f / metres - 1f;
            dz *= 33f / metres - 1f;
            pad.x += dx;
            pad.z += dz;
            // The spot where helicopters land is its middle.
            if (strip.pad is not { Length: >= 3 }) continue;
            strip.pad[0] += dx;
            strip.pad[2] += dz;
        }
    }

    private sealed class WholeNumbers : JsonConverter
    {
        public override bool CanWrite => false;
        public override bool CanConvert(Type type) => type == typeof(int) || type == typeof(long) || type == typeof(byte);

        public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return existing;
            if (reader.TokenType != JsonToken.Integer && reader.TokenType != JsonToken.Float)
                throw new JsonSerializationException("a number was expected at " + reader.Path + ", not " + reader.TokenType);
            try
            {
                object value = reader.TokenType == JsonToken.Integer ? reader.Value
                    : Math.Round(Convert.ToDouble(reader.Value, System.Globalization.CultureInfo.InvariantCulture));
                return Convert.ChangeType(value, type, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (Exception error) when (error is OverflowException || error is InvalidCastException || error is FormatException)
            {
                throw new JsonSerializationException("the number at " + reader.Path + " does not fit: " + error.Message);
            }
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) => throw new NotSupportedException();
    }

    /// <summary>A map of water, at most with an island for the view (under 1 % land, no terrain of the game's): no airfields either.</summary>
    [JsonIgnore] public bool OpenSea => strips != null && strips.Length == 0 && stats != null && stats.landPercent < 1f && terrain == null;

    /// <summary>What a menu shows. Missions, airfields and server lists go by displayName, so they keep working when the tag goes.</summary>
    [JsonIgnore] public string MenuName => wip ? displayName + " [WIP]" : displayName;

    public string Problem()
    {
        if (string.IsNullOrEmpty(id)) return "id is missing";
        if (string.IsNullOrEmpty(prefabName)) return "prefabName is missing";
        if (string.IsNullOrEmpty(displayName)) return "displayName is missing";
        if (!SizeSupported(sizeX, sizeY))
            return "size is " + sizeX + " x " + sizeY + "; only squares of " + SmallSize + ", " + SupportedSize + ", " + WideSize + " or " + LargeSize + ", or " + LargeSize + " x " + SupportedSize + ", are supported";
        if (gridX <= 0 || gridY <= 0 || !GridFits(offsetX, sizeX, gridX) || !GridFits(offsetY, sizeY, gridY))
            return "the grid (" + gridX + " x " + gridY + ", offset " + offsetX + ", " + offsetY + ") does not cover the map";
        if (Array.IndexOf(Biomes, biome) < 0) return "biome '" + biome + "' is not tropical, desert, alpine or arctic";
        if (!string.IsNullOrEmpty(space) && space != SkySystem.OnVela && space != SkySystem.AtCrown) return "space '" + space + "' is not vela or crown";
        foreach (string kind in kinds ?? Array.Empty<string>())
            if (string.IsNullOrEmpty(kind)) return "kinds has an empty entry";
        if (!OpenSea && (strips == null || strips.Length < 1)) return "it has land but no strip";
        for (int n = 0; n < strips.Length; n++)
            if (strips[n] == null || string.IsNullOrEmpty(strips[n].surface)) return "strip " + n + " has no surface";
            else if (strips[n].Based && (strips[n].pads == null || strips[n].pads.Length == 0 || strips[n].pads.Length % Strip.PadSize != 0))
                return "base " + strips[n].name + " needs pads of " + Strip.PadSize + " numbers each";
        foreach (Lane lane in lanes ?? Array.Empty<Lane>())
            if (lane == null || lane.points == null || lane.points.Length < 4 || lane.points.Length % 2 != 0)
                return "a sea lane has fewer than two points";
        if (water != null && water.Length > MaxWaterBlocks) return "it has " + water.Length + " water blocks; the game takes " + MaxWaterBlocks;
        for (int n = 0; water != null && n < water.Length; n++)
            if (water[n] == null || !water[n].Valid) return "water block " + n + " has a non-finite number or a size that is not above zero";
        long trees = 0;
        bool native = forests != null && forests.Length > 0;
        foreach (Forest forest in forests ?? Array.Empty<Forest>())
        {
            trees += forest != null ? forest.count : 0;
            native &= forest?.mesh != null && forest.mesh.StartsWith("native:", StringComparison.Ordinal);
        }
        // The game's own clump costs what it costs on the game's maps: as many as its fullest map, whatever the size.
        double most = MaxTreesPer82Km * (double)sizeX * sizeY / ((double)SupportedSize * SupportedSize);
        if (native && most < MaxNativeTrees) most = MaxNativeTrees;
        if (trees > most) return "the forests hold " + trees + " trees; the limit is " + (long)most;
        return null;
    }

    /// <summary>A square of 40960, 81920, 102400 or 163840 m, or the base game's Ignus shape, 163840 x 81920.</summary>
    public static bool SizeSupported(float x, float y) =>
        Near(x, y) ? Near(x, SmallSize) || Near(x, SupportedSize) || Near(x, WideSize) || Near(x, LargeSize) : Near(x, LargeSize) && Near(y, SupportedSize);

    private static bool Near(float a, float b) => Math.Abs(a - b) <= 1f;

    public static string HashOf(byte[] bytes)
    {
        using (SHA256 sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes ?? Array.Empty<byte>()), 0, 4).Replace("-", "").ToLowerInvariant();
    }

    public string BundleProblem(byte[] bytes)
    {
        if (string.IsNullOrEmpty(bundleHash)) return "the sidecar has no bundleHash (it was not written by the bake)";
        if (bytes == null || bytes.Length == 0) return "the bundle is missing or empty";
        if (bundleBytes > 0 && bytes.Length != bundleBytes) return "the bundle is " + bytes.Length + " bytes, the sidecar says " + bundleBytes;
        string actual = HashOf(bytes);
        return string.Equals(actual, bundleHash, StringComparison.Ordinal) ? null : "the bundle is build " + actual + ", the sidecar says " + bundleHash;
    }

    public string BundleProblem(System.IO.Stream stream)
    {
        if (string.IsNullOrEmpty(bundleHash)) return "the sidecar has no bundleHash (it was not written by the bake)";
        if (stream == null || !stream.CanSeek || stream.Length == 0) return "the bundle is missing or empty";
        if (bundleBytes > 0 && stream.Length != bundleBytes) return "the bundle is " + stream.Length + " bytes, the sidecar says " + bundleBytes;
        // Only a loose file can be stale; the resource inside the running DLL is the sidecar's own bake, so skip its hash.
        if (!(stream is System.IO.FileStream)) return null;
        string actual;
        using (SHA256 sha = SHA256.Create())
            actual = BitConverter.ToString(sha.ComputeHash(stream), 0, 4).Replace("-", "").ToLowerInvariant();
        stream.Position = 0;
        return string.Equals(actual, bundleHash, StringComparison.Ordinal) ? null : "the bundle is build " + actual + ", the sidecar says " + bundleHash;
    }

    private static bool GridFits(int offset, float size, int cells) => offset >= size / 2f && offset + size / 2f <= cells * 10000f;
}

internal struct SceneryRecord
{
    public const int Size = 20;

    public float x, y, z, scale;
    public byte kind, variant;
    public ushort yaw;

    public float YawDegrees => yaw * (360f / 65536f);

    public static int Count(byte[] bytes) => MapSceneryCodec.Count(bytes);

    public static SceneryRecord Read(byte[] bytes, int index)
    {
        int at = index * Size;
        return new SceneryRecord
        {
            x = BitConverter.ToSingle(bytes, at),
            y = BitConverter.ToSingle(bytes, at + 4),
            z = BitConverter.ToSingle(bytes, at + 8),
            scale = BitConverter.ToSingle(bytes, at + 12),
            kind = bytes[at + 16],
            variant = bytes[at + 17],
            yaw = BitConverter.ToUInt16(bytes, at + 18),
        };
    }

    public static SceneryRecord[] DecodeAll(byte[] bytes, TerrainField field, out int seated)
    {
        seated = 0;
        int count = Count(bytes);
        if (count == 0) return Array.Empty<SceneryRecord>();
        var result = new SceneryRecord[count];
        if (MapSceneryCodec.IsCompressed(bytes))
        {
            MapSceneryCodec.DecodeToArrays(bytes, field, out float[] xs, out float[] ys, out float[] zs,
                out float[] scales, out byte[] kinds, out byte[] variants, out ushort[] yaws, out seated);
            for (int i = 0; i < count; i++)
            {
                result[i] = new SceneryRecord
                {
                    x = xs[i],
                    y = ys[i],
                    z = zs[i],
                    scale = scales[i],
                    kind = kinds[i],
                    variant = variants[i],
                    yaw = yaws[i],
                };
            }
            return result;
        }
        for (int i = 0; i < count; i++)
        {
            SceneryRecord rec = Read(bytes, i);
            if (field != null)
            {
                float was = rec.y;
                rec.y = field.Seat(rec.x, rec.y, rec.z);
                if (rec.y != was) seated++;
            }
            result[i] = rec;
        }
        return result;
    }
}

/// <summary>The height over the ground a helicopter must hold to pass over a pad that stands high above that ground.</summary>
public static class HighPad
{
    public const float High = 100f;

    public static float Hold(float hold, float pad, float ground) => pad - ground > High ? pad - ground + hold : hold;

    /// <summary>Too low to slide in over the edge of such a pad: 30 m clear from far away, less the nearer it is, so that a dip on the way in does not send it back.</summary>
    public static bool Under(float height, float pad, float away) => away > 45f && height < pad + Math.Min(5f + Math.Max(away - 90f, 0f) * .4f, 29f);
}
