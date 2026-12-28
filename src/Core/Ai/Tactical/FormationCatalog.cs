using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Core.Ai.Tactical;

[Flags]
internal enum FormationModifiers : byte { None = 0, TurnCompress = 1, Crossover = 2, TerrainFlatten = 4 }

[Flags]
internal enum FormationUse : byte { None = 0, Jet = 1, Rotary = 2, Escort = 4 }

internal enum SpacingPreset : byte { Close, Standard, Open, Spread }

internal readonly struct SlotDef
{
    public readonly float Right, Aft, Up, RollFollow;

    public SlotDef(float right, float aft, float up, float rollFollow = -1f)
    {
        Right = right;
        Aft = aft;
        Up = up;
        RollFollow = rollFollow;
    }
}

internal sealed class FormationDefinition
{
    public string Id = "", Family = "", Name = "";
    public SlotDef[] Slots = Array.Empty<SlotDef>();
    public int[] Element = Array.Empty<int>();
    public FormationModifiers Modifiers;
    public FormationUse Use = FormationUse.Jet;
    public float SpacingMin = 40f, SpacingMax = 160f, SpacingDefault = 80f;

    public float ClampSpacing(float spacing) => Scalar.Clamp(spacing, SpacingMin, SpacingMax);
}

/// <summary>
/// The formation shape and spacing the wing has picked now, with next shape and next family, and a remembered choice each
/// for jets, helicopters and escort.
/// </summary>
internal sealed class FormationSelection
{
    private readonly List<FormationDefinition> all;
    private readonly FormationDefinition[] lastByUse = new FormationDefinition[3];

    public FormationDefinition Current { get; private set; }
    public SpacingPreset Spacing = SpacingPreset.Standard;
    public FormationUse Use { get; private set; } = FormationUse.Jet;

    public FormationSelection(List<FormationDefinition> catalog, string defaultId)
    {
        all = catalog;
        Current = FormationCatalog.Find(all, defaultId) ?? all[0];
    }

    public float SpacingMetres => Current.ClampSpacing(Metres(Spacing));

    public static float Metres(SpacingPreset p)
    {
        switch (p)
        {
            case SpacingPreset.Close: return FormationCatalog.Close;
            case SpacingPreset.Open: return FormationCatalog.Open;
            case SpacingPreset.Spread: return FormationCatalog.Spread;
            default: return FormationCatalog.Standard;
        }
    }

    public bool Select(string id)
    {
        FormationDefinition d = FormationCatalog.Find(all, id);
        if (d == null) return false;
        Current = d;
        return true;
    }

    public static string EscortDefaultId(bool anyRotary) => anyRotary ? "close-escort" : "high-cover";

    public void SetUse(FormationUse use, string defaultId)
    {
        if (use == Use) return;
        lastByUse[Slot(Use)] = Current;
        Use = use;
        FormationDefinition remembered = lastByUse[Slot(use)];
        if (remembered != null && Suits(remembered)) { Current = remembered; return; }
        if (Suits(Current)) return;
        FormationDefinition d = FormationCatalog.Find(all, defaultId);
        Current = d != null && Suits(d) ? d : all.Find(Suits) ?? Current;
    }

    private static int Slot(FormationUse use) => use == FormationUse.Rotary ? 1 : use == FormationUse.Escort ? 2 : 0;
    private bool Suits(FormationDefinition d) => (d.Use & Use) != 0;

    public FormationDefinition NextShape() => Step(sameFamily: true);
    public FormationDefinition NextFamily() => Step(sameFamily: false);

    public void Suitable(List<FormationDefinition> into)
    {
        into.Clear();
        foreach (FormationDefinition d in all)
            if (Suits(d)) into.Add(d);
    }

    public static void Families(List<FormationDefinition> shapes, List<string> into)
    {
        into.Clear();
        foreach (FormationDefinition d in shapes)
            if (!into.Contains(d.Family)) into.Add(d.Family);
    }

    private FormationDefinition Step(bool sameFamily)
    {
        int i = all.IndexOf(Current);
        for (int k = 1; k <= all.Count; k++)
        {
            FormationDefinition d = all[(i + k) % all.Count];
            if (Suits(d) && (d.Family == Current.Family) == sameFamily)
            {
                Current = d;
                break;
            }
        }
        return Current;
    }
}

/// <summary>
/// Reads formation shapes from JSON, rejects those whose aircraft would sit too close when banked or squeezed, lets user
/// shapes replace built-in ones, and holds the spacing presets.
/// </summary>
internal static class FormationCatalog
{
    public const float StackMetres = 10f;
    public const float CompressMin = 0.65f;
    public const float MinSeparation = 0.6f;
    public const int MaxSlots = 7;
    public const float Close = 40f, Standard = 80f, Open = 160f, Spread = 350f;

    private static readonly float[] CheckBanks = { 0f, 85f, -85f };
    private static readonly float[] CheckCompressions = { 1f, CompressMin };

    public static List<FormationDefinition> Parse(string json, List<string> errors)
    {
        var result = new List<FormationDefinition>();
        if (!JsonHelp.TryParseObject(json, out JObject top) || !TryArray(top, "formations", out JArray list))
        {
            errors.Add("formations: expected a JSON object with a \"formations\" list");
            return result;
        }
        for (int i = 0; i < list.Count; i++)
        {
            var entry = list[i] as JObject;
            string id = entry != null ? Str(entry, "id") ?? "?" : "?";
            string reason = "not an object";
            if (entry != null && TryRead(entry, out FormationDefinition d, out reason) && Validate(d, out reason))
                result.Add(d);
            else
                errors.Add($"formations[{i}] ({id}): {reason}");
        }
        return result;
    }

    public static bool Validate(FormationDefinition d, out string reason)
    {
        int n = d.Slots.Length;
        if (n < 1 || n > MaxSlots)
        {
            reason = $"needs 1 to {MaxSlots} slots, has {n}";
            return false;
        }
        if (!(d.SpacingMin > 0f && d.SpacingMin <= d.SpacingDefault && d.SpacingDefault <= d.SpacingMax))
        {
            reason = "spacing must satisfy 0 < min <= default <= max";
            return false;
        }
        for (int i = 0; i < n; i++)
        {
            SlotDef s = d.Slots[i];
            if (!Scalar.IsFinite(s.Right) || !Scalar.IsFinite(s.Aft) || !Scalar.IsFinite(s.Up) ||
                System.Math.Abs(s.Right) > 10f || System.Math.Abs(s.Aft) > 10f || System.Math.Abs(s.Up) > 20f || s.RollFollow > 1f)
            {
                reason = $"slot {i + 1} is out of range (|right|, |aft| <= 10, |up| <= 20, rollFollow <= 1)";
                return false;
            }
        }
        float spacing = d.SpacingMin, limit = MinSeparation * spacing - 1e-3f;
        var velocity = new Vec3(0f, 0f, 100f);
        foreach (float k in CheckCompressions)
            foreach (float bank in CheckBanks)
                for (int a = -1; a < n; a++)
                    for (int b = a + 1; b < n; b++)
                    {
                        float upA = a < 0 ? 0f : d.Slots[a].Up, upB = d.Slots[b].Up;
                        if (System.Math.Abs(upA - upB) >= 1f) continue;
                        Vec3 pa = a < 0 ? Vec3.Zero : Position(d.Slots[a], spacing, k, bank, velocity);
                        Vec3 pb = Position(d.Slots[b], spacing, k, bank, velocity);
                        if ((pa - pb).Length < limit)
                        {
                            reason = $"aircraft {a + 1} and {b + 1} closer than {MinSeparation} spacing " +
                                     $"(compression {k}, bank {bank})";
                            return false;
                        }
                    }
        reason = null;
        return true;
    }

    public static List<FormationDefinition> Merge(List<FormationDefinition> builtIns, List<FormationDefinition> user)
    {
        var result = new List<FormationDefinition>(builtIns);
        foreach (FormationDefinition u in user)
        {
            int i = result.FindIndex(d => string.Equals(d.Id, u.Id, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) result[i] = u;
            else result.Add(u);
        }
        return result;
    }

    public static FormationDefinition Find(List<FormationDefinition> all, string id) =>
        all.Find(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));

    private static Vec3 Position(SlotDef slot, float spacing, float compression, float bank, Vec3 velocity)
    {
        float right = slot.Right * spacing * compression;
        float w = TurnFrame.RollFollowWeight(TurnFrame.Reach(right, slot.Aft * spacing, slot.Up * StackMetres), slot.RollFollow);
        return TurnFrame.Offset(velocity, Vec3.Forward, bank, right, slot.Aft * spacing, slot.Up * StackMetres, w);
    }

    private static bool TryRead(JObject e, out FormationDefinition def, out string reason)
    {
        def = null;
        string id = Str(e, "id");
        if (string.IsNullOrWhiteSpace(id)) { reason = "missing id"; return false; }
        if (!TryArray(e, "slots", out JArray slots) || slots.Count == 0) { reason = "missing slots"; return false; }
        var d = new FormationDefinition
        {
            Id = id,
            Family = Str(e, "family") ?? "classic",
            Name = Str(e, "name") ?? id,
        };
        if (e.TryGetValue("spacing", StringComparison.OrdinalIgnoreCase, out JToken spacingToken) && spacingToken is JObject spacing &&
            !(Number(spacing, "min", 40f, out d.SpacingMin) && Number(spacing, "max", 160f, out d.SpacingMax) &&
              Number(spacing, "default", 80f, out d.SpacingDefault)))
        {
            reason = "spacing values must be numbers";
            return false;
        }
        d.Slots = new SlotDef[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            if (!(slots[i] is JObject s) ||
                !Number(s, "right", float.NaN, out float right) || !Number(s, "aft", float.NaN, out float aft) ||
                !Number(s, "up", 0f, out float up) || !Number(s, "rollFollow", -1f, out float roll) ||
                float.IsNaN(right) || float.IsNaN(aft))
            {
                reason = $"slot {i + 1} needs numeric right and aft";
                return false;
            }
            d.Slots[i] = new SlotDef(right, aft, up, roll);
        }
        if (TryArray(e, "modifiers", out JArray modifiers))
            foreach (JToken token in modifiers)
            {
                string m = token.Type == JTokenType.String ? token.Value<string>() : token.ToString();
                switch (m)
                {
                    case "turnCompress": d.Modifiers |= FormationModifiers.TurnCompress; break;
                    case "crossover": d.Modifiers |= FormationModifiers.Crossover; break;
                    case "terrainFlatten": d.Modifiers |= FormationModifiers.TerrainFlatten; break;
                    default: reason = $"unknown modifier {m}"; return false;
                }
            }
        if (!ReadElements(e, d, out reason)) return false;
        if (!ReadUse(e, d, out reason)) return false;
        def = d;
        return true;
    }

    private static bool ReadUse(JObject e, FormationDefinition d, out string reason)
    {
        reason = null;
        if (!TryArray(e, "for", out JArray uses))
        {
            d.Use = DefaultUse(d.Family);
            return true;
        }
        d.Use = FormationUse.None;
        foreach (JToken token in uses)
        {
            string u = token.Type == JTokenType.String ? token.Value<string>() : null;
            switch (u)
            {
                case "jet": d.Use |= FormationUse.Jet; break;
                case "rotary": d.Use |= FormationUse.Rotary; break;
                case "escort": d.Use |= FormationUse.Escort; break;
                default: reason = $"unknown \"for\" value {u} (jet, rotary, escort)"; return false;
            }
        }
        return true;
    }

    private static FormationUse DefaultUse(string family)
    {
        switch (family)
        {
            case "classic": return FormationUse.Jet | FormationUse.Rotary;
            case "rotary": return FormationUse.Rotary;
            case "escort": return FormationUse.Escort;
            default: return FormationUse.Jet;
        }
    }

    private static bool ReadElements(JObject e, FormationDefinition d, out string reason)
    {
        reason = null;
        int n = d.Slots.Length;
        d.Element = new int[n];
        if (!TryArray(e, "elements", out JArray elements))
        {
            for (int i = 0; i < n; i++) d.Element[i] = (i + 1) / 2;
            return true;
        }
        for (int i = 0; i < n; i++) d.Element[i] = -1;
        for (int k = 0; k < elements.Count; k++)
        {
            if (!(elements[k] is JArray members))
            {
                reason = "elements must be lists of aircraft numbers";
                return false;
            }
            foreach (JToken m in members)
            {
                int aircraft = m.Type == JTokenType.Integer ? m.Value<int>()
                    : m.Type == JTokenType.Float ? (int)m.Value<double>() : -1;
                if (aircraft == 0) continue;
                if (aircraft < 1 || aircraft > n || d.Element[aircraft - 1] >= 0)
                {
                    reason = $"element {k}: aircraft {m} is out of range or repeated";
                    return false;
                }
                d.Element[aircraft - 1] = k;
            }
        }
        for (int i = 0; i < n; i++)
            if (d.Element[i] < 0)
            {
                reason = $"aircraft {i + 1} is in no element";
                return false;
            }
        return true;
    }

    private static bool TryArray(JObject obj, string key, out JArray array)
    {
        array = obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out JToken token) ? token as JArray : null;
        return array != null;
    }

    private static string Str(JObject obj, string key) =>
        obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out JToken token) && token.Type != JTokenType.Null
            ? token.ToString()
            : null;

    private static bool Number(JObject obj, string key, float fallback, out float value)
    {
        value = fallback;
        if (!obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out JToken raw)) return true;
        if (raw.Type == JTokenType.Integer || raw.Type == JTokenType.Float)
        {
            value = raw.Value<float>();
            return true;
        }
        return false;
    }
}
