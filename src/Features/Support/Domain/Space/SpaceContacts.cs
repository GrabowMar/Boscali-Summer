using System.Collections.Generic;
using System;
using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Domain.Space;

internal enum ContactClass : byte { EnemyGround, Neutral, Friendly, Decoy, PlayerAircraft }

internal enum MarkVerdict : byte { NoContact, Confirmed, Neutral, Friendly, Decoy, RateLimited, Capacity }

internal readonly struct SpaceMark
{
    public readonly int Id;
    public readonly float X, Z, ExpiresAt;
    public readonly bool Moving;
    public readonly BirdKind Source;

    public SpaceMark(int id, float x, float z, bool moving, float expiresAt, BirdKind source)
    {
        Id = id; X = x; Z = z; Moving = moving; ExpiresAt = expiresAt; Source = source;
    }
}

internal readonly struct SpaceContact
{
    public readonly int Id, TypeId, ObservationGeneration;
    public readonly ContactClass Classification;
    public readonly float X, Z, ObservedAt, ExpiresAt, BookedUntil;
    public readonly bool Moving;
    public readonly BirdKind Source;

    internal SpaceContact(int id, ContactClass classification, int typeId, float x, float z,
        bool moving, float observedAt, BirdKind source, int generation, float bookedUntil = 0f)
    {
        Id = id; Classification = classification; TypeId = typeId; X = x; Z = z;
        Moving = moving; ObservedAt = observedAt; BookedUntil = bookedUntil;
        ExpiresAt = Math.Max(observedAt + SpaceContacts.RevealSeconds, bookedUntil);
        Source = source; ObservationGeneration = generation;
    }

    public bool IsBooked(float now) => now < BookedUntil;
}

internal readonly struct SpaceMarkProvenance
{
    public readonly int ObservationGeneration, TypeId, EarnedEffort;
    public readonly ulong Player;

    internal SpaceMarkProvenance(int generation, int typeId, ulong player, int earnedEffort)
    {
        ObservationGeneration = generation; TypeId = typeId; Player = player; EarnedEffort = earnedEffort;
    }
}

internal sealed class SpaceContacts
{
    public const int MaxReveals = 48, MaxMarks = 12, MaxPlayers = 128, AttemptsPerMinute = 6;

    public const ulong WatchOfficerId = ulong.MaxValue;
    public const float RevealSeconds = 20f, BookedRevealSeconds = 45f, MovingMarkSeconds = 180f, StaticMarkSeconds = 480f, AttemptWindowSeconds = 60f;

    private readonly struct MarkRecord
    {
        public readonly SpaceMark Mark;
        public readonly SpaceMarkProvenance Provenance;
        public readonly float ConfirmedAt;
        public MarkRecord(in SpaceMark mark, in SpaceMarkProvenance provenance, float confirmedAt)
        {
            Mark = mark; Provenance = provenance; ConfirmedAt = confirmedAt;
        }
    }

    private sealed class PlayerRecord
    {
        public int Effort;
        private readonly float[] attempts = new float[AttemptsPerMinute];
        private int head, count;
        private float lastAttempt = float.NegativeInfinity;

        public bool Attempt(float now)
        {
            if (now < lastAttempt) return false;
            int recent = 0;
            for (int i = 0; i < count; i++)
                if (now - attempts[i] < AttemptWindowSeconds) recent++;
            attempts[head] = now;
            head = (head + 1) % attempts.Length;
            if (count < attempts.Length) count++;
            lastAttempt = now;
            return recent < AttemptsPerMinute;
        }

        public void AddEffort(int amount)
        {
            long next = (long)Effort + amount;
            Effort = (int)Math.Clamp(next, int.MinValue, int.MaxValue);
        }
    }

    private readonly Dictionary<int, SpaceContact> reveals = new Dictionary<int, SpaceContact>();
    private readonly Dictionary<int, int> confirmed = new Dictionary<int, int>();
    private readonly Dictionary<int, MarkRecord> marks = new Dictionary<int, MarkRecord>();
    private readonly Dictionary<ulong, PlayerRecord> players = new Dictionary<ulong, PlayerRecord>();
    private readonly List<int> expired = new List<int>(MaxReveals);
    private int nextGeneration;
    private int stateGeneration = 1;
    private bool retired;

    public int Count => reveals.Count;
    public int Generation => retired ? 0 : stateGeneration;
    public int MarkCount => marks.Count;

    public bool Reveal(int id, ContactClass classification, int typeId, float x, float z, bool moving,
        float now, BirdKind source = BirdKind.Optical, bool booked = false)
    {
        float lifetime = booked && !moving ? BookedRevealSeconds : RevealSeconds;
        if (retired || id <= 0 || typeId < 0 || (byte)classification >= (byte)ContactClass.PlayerAircraft ||
            !SpaceRules.Coordinate(x) || !SpaceRules.Coordinate(z) || !SpaceRules.MissionTime(now) ||
            !Deadline(now, lifetime, out float expiresAt) || (source != BirdKind.Optical && source != BirdKind.Radar)) return false;
        Prune(now);
        int generation;
        float bookedUntil = booked ? expiresAt : 0f;
        if (reveals.TryGetValue(id, out SpaceContact existing))
        {
            if (now < existing.ObservedAt) return false;
            generation = existing.ObservationGeneration;
            if (moving == existing.Moving && existing.IsBooked(now)) bookedUntil = Math.Max(bookedUntil, existing.BookedUntil);
        }
        else
        {
            if (reveals.Count >= MaxReveals || nextGeneration == int.MaxValue) return false;
            generation = ++nextGeneration;
            confirmed.Remove(id);
        }
        reveals[id] = new SpaceContact(id, classification, typeId, x, z, moving, now, source, generation, bookedUntil);
        if (classification != ContactClass.EnemyGround) marks.Remove(id);
        return true;
    }

    public bool Forget(int id) => RemoveReveal(id);

    public bool TryReveal(int id, float now, out SpaceContact contact)
    {
        contact = default;
        if (!SpaceRules.MissionTime(now) || !reveals.TryGetValue(id, out SpaceContact found)) return false;
        if (now < found.ObservedAt) return false;
        if (now >= found.ExpiresAt) { RemoveReveal(id); return false; }
        contact = found;
        return true;
    }

    public MarkVerdict Mark(ulong player, int id, float now, bool recentInput)
    {
        if (retired || player == 0 || !SpaceRules.MissionTime(now)) return MarkVerdict.NoContact;
        Prune(now);
        bool admitted = reveals.TryGetValue(id, out SpaceContact contact) && now >= contact.ObservedAt;

        if (!players.TryGetValue(player, out PlayerRecord record))
        {
            if (players.Count >= MaxPlayers) return MarkVerdict.NoContact;
            players[player] = record = new PlayerRecord();
        }
        if (!record.Attempt(now)) return MarkVerdict.RateLimited;
        if (!admitted) return MarkVerdict.NoContact;
        if (contact.Classification != ContactClass.EnemyGround)
        {
            record.AddEffort(-2);
            return contact.Classification switch
            {
                ContactClass.Neutral => MarkVerdict.Neutral,
                ContactClass.Friendly => MarkVerdict.Friendly,
                ContactClass.Decoy => MarkVerdict.Decoy,
                _ => MarkVerdict.NoContact
            };
        }
        if (confirmed.TryGetValue(id, out int generation) && generation == contact.ObservationGeneration)
            return marks.ContainsKey(id) ? MarkVerdict.Confirmed : MarkVerdict.NoContact;

        if (marks.Count >= MaxMarks && !marks.ContainsKey(id)) return MarkVerdict.NoContact;
        float lifetime = contact.Moving ? MovingMarkSeconds : StaticMarkSeconds;
        if (!Deadline(now, lifetime, out float expiresAt)) return MarkVerdict.NoContact;
        var mark = new SpaceMark(id, contact.X, contact.Z, contact.Moving, expiresAt, contact.Source);
        int effort = recentInput ? 1 : 0;
        var provenance = new SpaceMarkProvenance(contact.ObservationGeneration, contact.TypeId, player, effort);
        marks[id] = new MarkRecord(mark, provenance, now);
        confirmed[id] = contact.ObservationGeneration;
        record.AddEffort(effort);
        return MarkVerdict.Confirmed;
    }

    public bool TryMark(int id, float now, out SpaceMark mark)
    {
        mark = default;
        if (!TryRecord(id, now, out MarkRecord record)) return false;
        mark = record.Mark;
        return true;
    }

    public bool TryProvenance(int id, float now, out SpaceMarkProvenance provenance)
    {
        provenance = default;
        if (!TryRecord(id, now, out MarkRecord record)) return false;
        provenance = record.Provenance;
        return true;
    }

    public int CopyReveals(float now, List<SpaceContact> into)
    {
        into.Clear();
        if (!SpaceRules.MissionTime(now)) return 0;
        foreach (var pair in reveals)
            if (now >= pair.Value.ObservedAt && now < pair.Value.ExpiresAt) into.Add(pair.Value);
        return into.Count;
    }

    public int CopyMarks(float now, List<SpaceMark> into)
    {
        into.Clear();
        if (!SpaceRules.MissionTime(now)) return 0;
        foreach (var pair in marks)
            if (now >= pair.Value.ConfirmedAt && now < pair.Value.Mark.ExpiresAt) into.Add(pair.Value.Mark);
        return into.Count;
    }

    public void Prune(float now)
    {
        if (!SpaceRules.MissionTime(now)) return;
        expired.Clear();
        foreach (var pair in reveals) if (now >= pair.Value.ExpiresAt) expired.Add(pair.Key);
        for (int i = 0; i < expired.Count; i++) RemoveReveal(expired[i]);
        expired.Clear();
        foreach (var pair in marks) if (now >= pair.Value.Mark.ExpiresAt) expired.Add(pair.Key);
        for (int i = 0; i < expired.Count; i++) marks.Remove(expired[i]);
        expired.Clear();
    }

    public void Clear()
    {
        reveals.Clear(); confirmed.Clear(); marks.Clear(); players.Clear(); expired.Clear();
        if (stateGeneration == int.MaxValue) retired = true;
        else stateGeneration++;
    }

    private bool TryRecord(int id, float now, out MarkRecord record)
    {
        record = default;
        if (!SpaceRules.MissionTime(now) || !marks.TryGetValue(id, out MarkRecord found)) return false;
        if (now < found.ConfirmedAt) return false;
        if (now >= found.Mark.ExpiresAt) { marks.Remove(id); return false; }
        record = found;
        return true;
    }

    private bool RemoveReveal(int id)
    {
        confirmed.Remove(id);
        return reveals.Remove(id);
    }
    private static bool Deadline(float now, float lifetime, out float deadline)
    {
        deadline = now + lifetime;
        return float.IsFinite(deadline) && deadline > now;
    }
}

// A pad's capacity pip: filled = in orbit, half = launching (queued row or countdown/ascent), hollow = free, grey = dark.
internal enum PadPip : byte { Free, Launching, Orbit, Dark }

// A satellite's link line to its home pad: solid linked, dashed in the grace, dotted in handover, none once dark.
internal enum LinkStyle : byte { None, Solid, Dashed, Dotted }

// Map overlay geometry: theatre uv -> world X/Z (the inverse of GeoSpace.U/V, unclamped), sub-satellite
// points, ground tracks, footprint rings and the small pure rules the SPACE map overlay draws from.
internal static class SpaceMarks
{
    public const int TrackSamples = 80;
    public const float TrackLead = 0.19f;           // the track starts this share of a period in the past
    private const float WrapJump = 0.3f;            // a uv jump this long between samples is the projection wrapping

    public const float PadRingMetres = FrontRules.PadPickMetres, KeepOutMetres = SpaceProgression.PadSpacingMetres;
    public const float EnemyFuzzMetres = 2000f;      // enemy pads ride a 2 km grid cell unless exact
    public const int PerPad = SpaceProgression.MaxSatsPerPad;

    public static float X(float u, float width) => (u - 0.5f) * width;
    public static float Z(float v, float height) => (0.5f - v) * height;

    public static bool Over(float u, float v) => u >= 0f && u <= 1f && v >= 0f && v <= 1f;

    /// <summary>World sub-satellite point; true when it is over the theatre.</summary>
    public static bool SubPoint(in GeoBird bird, float now, float width, float height, out float x, out float z)
    {
        bird.Project(now, out float u, out float v);
        x = X(u, width); z = Z(v, height);
        return Over(u, v);
    }

    /// <summary>
    /// Samples TrackSamples + 1 world points over one period from TrackLead periods ago. link[i] is true when the
    /// segment (i-1, i) should be drawn: both ends over the theatre, no wrap and no relocation burn between them.
    /// Samples at index &lt;= PastSamples lie in the past.
    /// </summary>
    public static int Track(in GeoBird bird, float now, float width, float height, float[] xs, float[] zs, bool[] link)
    {
        float period = Math.Max(1f, bird.PeriodSeconds), step = period / TrackSamples, start = now - period * TrackLead;
        float pu = 0f, pv = 0f;
        bool prevOver = false;
        for (int i = 0; i <= TrackSamples; i++)
        {
            float t = start + i * step;
            bird.Project(t, out float u, out float v);
            bool over = Over(u, v);
            xs[i] = X(u, width); zs[i] = Z(v, height);
            bool sameLeg = bird.Duration <= 0f || t < bird.ArrivalAt || t - step >= bird.ArrivalAt;
            link[i] = i > 0 && over && prevOver && sameLeg && Math.Abs(u - pu) < WrapJump && Math.Abs(v - pv) < WrapJump;
            pu = u; pv = v; prevOver = over;
        }
        return TrackSamples + 1;
    }

    public static int PastSamples => (int)(TrackSamples * TrackLead);

    /// <summary>Footprint ring: xs.Length world points at Footprint * width around (x, z).</summary>
    public static float Ring(float x, float z, BirdKind kind, SatelliteBus bus, float width, float[] xs, float[] zs)
    {
        float r = GeoSpace.Footprint(kind, bus) * width;
        Circle(x, z, r, xs, zs);
        return r;
    }

    /// <summary>xs.Length world points on a circle of <paramref name="r"/> metres round (x, z).</summary>
    public static void Circle(float x, float z, float r, float[] xs, float[] zs)
    {
        for (int i = 0; i < xs.Length; i++)
        {
            float a = i * (MathF.PI * 2f / xs.Length);
            xs[i] = x + MathF.Cos(a) * r; zs[i] = z + MathF.Sin(a) * r;
        }
    }

    // ---- pads --------------------------------------------------------------------------------------------------

    /// <summary>The pip of <paramref name="slot"/> from the wire masks (dark is a subset of alive).</summary>
    public static PadPip Pip(int slot, int alive, int dark, int launching)
    {
        int bit = 1 << slot;
        return (dark & bit) != 0 ? PadPip.Dark : (alive & bit) != 0 ? PadPip.Orbit : (launching & bit) != 0 ? PadPip.Launching : PadPip.Free;
    }

    /// <summary>Places taken on <paramref name="pad"/> (in orbit, dark or launching).</summary>
    public static int Load(int pad, int occupied)
    {
        int n = 0;
        for (int i = 0; i < PerPad; i++) if ((occupied & (1 << (pad * PerPad + i))) != 0) n++;
        return n;
    }

    /// <summary>
    /// The pad ring shows while a PAD pick is armed, in S1 (no live pad, none building) and in PADS FULL (every live pad
    /// full, none building, a pad slot still unused). Masks are per pad 0..2; <paramref name="occupied"/> is per satellite slot.
    /// </summary>
    public static bool ShowPadRing(bool pickPad, int padsPresent, int padsLive, int padsBuilding, int occupied,
        int padCap = SpaceProgression.MaxPads, int satsPerPad = PerPad)
    {
        if (pickPad) return true;
        if (padsBuilding != 0) return false;
        if (padsLive == 0) return true;
        int capPads = SpaceProgression.HostPadCap(padCap);
        int capSats = SpaceProgression.HostSatsPerPad(satsPerPad);
        int allPadsMask = (1 << capPads) - 1;
        if ((padsPresent & allPadsMask) == allPadsMask) return false;
        for (int p = 0; p < capPads; p++)
            if ((padsLive & (1 << p)) != 0 && Load(p, occupied) < capSats) return false;
        return true;
    }

    /// <summary>PAD [AUTO] as SpaceFleet.AutoPad: the live pad with most room, undamaged (<paramref name="padsUp"/>) first,
    /// lowest slot on ties; -1 when none has room.</summary>
    public static int AutoPad(int padsLive, int padsUp, int occupied,
        int padCap = SpaceProgression.MaxPads, int satsPerPad = PerPad)
    {
        int capPads = SpaceProgression.HostPadCap(padCap);
        int capSats = SpaceProgression.HostSatsPerPad(satsPerPad);
        int best = -1, bestScore = 0;
        for (int p = 0; p < capPads; p++)
        {
            if ((padsLive & (1 << p)) == 0) continue;
            int free = capSats - Load(p, occupied), score = free + ((padsUp & (1 << p)) != 0 ? 10 : 0);
            if (free > 0 && score > bestScore) { bestScore = score; best = p; }
        }
        return best;
    }

    /// <summary>Build pie share 0..1: funding percent until the row builds, then the elapsed build share.</summary>
    public static float BuildShare(bool building, int percent, float buildLeft, float buildTotal) =>
        building ? Math.Clamp(1f - buildLeft / Math.Max(1f, buildTotal), 0f, 1f) : Math.Clamp(percent / 100f, 0f, 1f);

    // ---- satellites --------------------------------------------------------------------------------------------

    public static LinkStyle Link(bool dark, float darkAt, float handoverUntil, float now) =>
        dark || darkAt <= now ? LinkStyle.None : handoverUntil > now ? LinkStyle.Dotted : float.IsFinite(darkAt) ? LinkStyle.Dashed : LinkStyle.Solid;

    /// <summary>The would-be orbit of a launch draft inserted over (u, v): what the host builds on arrival.</summary>
    public static GeoBird DraftOrbit(BirdKind kind, SatelliteBus bus, float u, float v, float now) =>
        GeoOrbit.Launch(kind, bus, GeoBird.ClampStation(u), GeoBird.ClampStation(v), now);

    /// <summary>MOVE plan for the ghost: the after-orbit, its fuel share in % and seconds to arrival.</summary>
    public static GeoSpace.Refusal MovePlan(in GeoBird bird, float now, float u, float v, out GeoBird after, out float percent, out float seconds)
    {
        GeoSpace.Refusal why = GeoSpace.PlanBurn(bird, now, u, v, out after);
        percent = why == GeoSpace.Refusal.None ? GeoSpace.BurnFuelCost(bird, u, v) : 0f;
        seconds = why == GeoSpace.Refusal.None ? Math.Max(0f, after.ArrivalAt - now) : 0f;
        return why;
    }

    /// <summary>"12 % · 0:34".</summary>
    public static string MoveLabel(float percent, float seconds) =>
        Math.Max(1, (int)Math.Ceiling(percent)) + " % · " + FrontRules.Clock(seconds);

    public static string MoveRefusal(GeoSpace.Refusal why) => why switch
    {
        GeoSpace.Refusal.Moving => "MOVING",
        GeoSpace.Refusal.NoFuel => "SHORT",
        GeoSpace.Refusal.NoMove => "ON TRACK",
        GeoSpace.Refusal.Dark => "DARK",
        GeoSpace.Refusal.Handover => "HANDOVER",
        _ => "NO MOVE"
    };

    /// <summary>"NEXT PASS 0:48", "IN PASS" while the footprint already covers the aim, "NO PASS" when it never will.</summary>
    public static string PassLabel(bool has, in OrbitPass pass, float now) =>
        !has ? "NO PASS" : pass.StartAt <= now ? "IN PASS" : "NEXT PASS " + FrontRules.Clock(pass.StartAt - now);

    /// <summary>Distance from (px, py) to the segment a-b.</summary>
    public static float SegmentDistance(float px, float py, float ax, float ay, float bx, float by)
    {
        float dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
        float t = len > 1e-9f ? Math.Clamp(((px - ax) * dx + (py - ay) * dy) / len, 0f, 1f) : 0f;
        float x = ax + dx * t - px, y = ay + dy * t - py;
        return MathF.Sqrt(x * x + y * y);
    }
}
