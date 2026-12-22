using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>An enemy aircraft the side knows of.</summary>
internal readonly struct AirContact
{
    public readonly float X, Z;
    public readonly bool Fighter;

    public AirContact(float x, float z, bool fighter)
    {
        X = x;
        Z = z;
        Fighter = fighter;
    }
}

/// <summary>An air defence site the side knows of: how far it reaches at a jet's height and at a helicopter's.</summary>
internal readonly struct AirDefenceSite
{
    public readonly float X, Z, HighM, LowM;

    public AirDefenceSite(float x, float z, float highM, float lowM)
    {
        X = x;
        Z = z;
        HighM = highM;
        LowM = lowM;
    }
}

/// <summary>What a side's air commander knows besides the war itself.</summary>
internal sealed class AirSituation
{
    public readonly List<AirContact> Contacts = new List<AirContact>();
    public readonly List<AirDefenceSite> Defences = new List<AirDefenceSite>();
    /// <summary>Where the side lately lost aircraft.</summary>
    public readonly List<(float X, float Z)> Losses = new List<(float X, float Z)>();
    /// <summary>The strength of the enemy ground forces known near a place; NaN where nobody has looked.</summary>
    public Func<float, float, float> EnemyPower;
    /// <summary>Whether a pair of aircraft that suits the mission stands ready; null when all of them do.</summary>
    public Func<WarAirPackageKind, bool> CanFly;
    public int ReadyFixed, ReadyRotary, Aircraft, MaxAircraft;

    public void Clear()
    {
        Contacts.Clear();
        Defences.Clear();
        Losses.Clear();
    }
}

/// <summary>
/// Picks a side's next sortie: whatever its army and its airspace need most just then. Fighters go up against a raid,
/// air defences are opened before strikers are sent past them, attacks and threatened towns come before quiet fronts,
/// and nobody is sent where others already are or where the last ones did not come back.
/// </summary>
internal static class AirCommander
{
    private const float RaidM = 15000f, LossM = 9000f, FighterM = 25000f, HeloTripM = 45000f;
    private const float WeakTown = 0.55f, StrongEnemy = 8f, SomeEnemy = 1f;
    private const float SameKind = 0.35f, SamePlace = 0.45f, Chance = 0.2f;

    private struct Place
    {
        public Zone Zone;
        public int FrontId, High, Low, Fighters;
        public float Weight, Enemy, Losses, Trip;
        public bool Own, Sead, Cap, Strikers;
    }

    [ThreadStatic] private static List<Place> placeScratch;

    /// <param name="seed">Counts the side's sorties: it only decides between choices that are about as good.</param>
    public static WarAutoSortiePlan Plan(WarModel model, byte side, WarAirDoctrineState doctrine, AirSituation s, int seed)
    {
        if (model == null || !model.HasGraph || side == 0) return default;
        int headroom = s.MaxAircraft - s.Aircraft;
        if (headroom < 2) return default;

        WarAirPriority priority = doctrine != null ? doctrine.Priority : WarAirPriority.Balanced;
        WarFormationSize usual = WarAirDoctrine.NormalizeSize(doctrine != null ? doctrine.FormationSize : WarFormationSize.Flight4);
        Zone raided = Raided(model, side, s, out int raid);
        List<Place> places = Places(model, side, s, raided);

        float best = 0f;
        Place at = default;
        WarAirPackageKind kind = default;
        for (WarAirPackageKind k = WarAirPackageKind.CapSweep; k <= WarAirPackageKind.HeloAirAssault; k++)
        {
            if (s.CanFly != null && !s.CanFly(k)) continue;
            foreach (Place p in places)
            {
                int ready = Math.Min(headroom, WarAirDoctrine.IsRotaryKind(k) ? s.ReadyRotary : s.ReadyFixed);
                if (ready < (k == WarAirPackageKind.EscortedStrike ? 4 : 2)) continue;
                float score = Need(k, p, p.Zone == raided ? raid : 0) * Wish(priority, k);
                if (score <= 0f) continue;
                score = score - Crowding(model, side, k, p.Zone.Id) + Chance * Toss(seed, k);
                if (score <= best) continue;
                best = score;
                kind = k;
                at = p;
            }
        }
        if (at.Zone == null) return default;

        // As many fighters as the raid has aircraft; two are enough against a single air defence site.
        WarFormationSize size = kind == WarAirPackageKind.CapSweep && at.Zone == raided && raid > (int)usual ? WarFormationSize.Package6
            : kind == WarAirPackageKind.Sead && at.High < 2 ? WarFormationSize.Pair2 : usual;
        size = WarAirDoctrine.ClampSizeToHeadroom(size, Math.Min(headroom, WarAirDoctrine.IsRotaryKind(kind) ? s.ReadyRotary : s.ReadyFixed));
        return new WarAutoSortiePlan(true, kind, size, at.FrontId, at.Zone.Id, at.Zone.X, at.Zone.Z);
    }

    private static float Need(WarAirPackageKind kind, in Place p, int raid)
    {
        if (kind == WarAirPackageKind.CapSweep)
            return raid > 0 ? 1.3f + 0.2f * Math.Min(raid, 5)
                : 0.5f + 0.12f * Math.Min(p.Fighters, 4) + (p.Strikers && !p.Cap ? 0.3f : 0f);
        if (p.Weight <= 0f) return 0f;   // only here because of the raid
        if (kind == WarAirPackageKind.Sead) return p.High > 0 ? p.Weight * (0.9f + 0.2f * Math.Min(p.High, 3)) : 0f;

        float caution = 1f / (1f + 0.3f * p.Losses);
        if (kind == WarAirPackageKind.HeloAirAssault)
            return p.Own || p.Zone.Strength > WeakTown || p.Low > 0 || p.Enemy > StrongEnemy / 2f ? 0f : 0.95f * p.Weight * p.Trip * caution;

        float work = p.Weight * (0.6f + 0.4f * Math.Clamp(p.Enemy / StrongEnemy, 0f, 1f)) * caution;
        switch (kind)
        {
            case WarAirPackageKind.CasStrike:
                return work * (p.High > 0 && !p.Sead ? 0.45f : 1f);
            case WarAirPackageKind.EscortedStrike:
                return work * (p.High > 0 && !p.Sead ? 0.45f : 1f) * (0.85f + 0.1f * Math.Min(p.Fighters, 4));
            default:
                return work * p.Trip * (p.Low > 0 ? 0.35f : 1f) * (p.Fighters > 0 && !p.Cap ? 0.7f : 1f) *
                    (kind == WarAirPackageKind.HeloGunshipEscort ? 0.85f : 1f);
        }
    }

    /// <summary>What the player or the general asked the air force to concentrate on.</summary>
    private static float Wish(WarAirPriority priority, WarAirPackageKind kind) => priority switch
    {
        WarAirPriority.AirSuperiority => kind == WarAirPackageKind.CapSweep ? 2f : 1f,
        WarAirPriority.CloseAirSupport => kind == WarAirPackageKind.CasStrike || kind == WarAirPackageKind.HeloAttack ||
            kind == WarAirPackageKind.HeloGunshipEscort ? 1.8f : 1f,
        WarAirPriority.Sead => kind == WarAirPackageKind.Sead ? 2.5f : kind == WarAirPackageKind.EscortedStrike ? 1.2f : 1f,
        WarAirPriority.AirAssault => kind == WarAirPackageKind.HeloAirAssault ? 2.5f : kind == WarAirPackageKind.HeloGunshipEscort ? 1.5f : 1f,
        _ => 1f,
    };

    private static float Crowding(WarModel model, byte side, WarAirPackageKind kind, int zoneId)
    {
        float crowd = 0f;
        for (int i = 0; i < model.AirPackages.Count; i++)
        {
            WarAirPackage p = model.AirPackages[i];
            if (p.Side != side || p.Phase == WarAirPhase.Rtb || p.Kind != kind) continue;
            crowd += p.TargetZoneId == zoneId ? SameKind + SamePlace : SameKind;
        }
        return crowd;
    }

    /// <summary>The own place with the most enemy aircraft that nobody is on yet; an airbase before anything else.</summary>
    public static Zone Raided(WarModel model, byte side, AirSituation s, out int size)
    {
        Zone worst = null;
        size = 0;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            int near = 0;
            foreach (AirContact c in s.Contacts)
                if (Near(c.X, c.Z, z, RaidM)) near++;
            for (int k = 0; k < model.AirPackages.Count; k++)
            {
                WarAirPackage up = model.AirPackages[k];
                if (up.Side == side && up.Kind == WarAirPackageKind.CapSweep && up.TargetZoneId == z.Id && up.Phase != WarAirPhase.Rtb) near -= up.AliveCount;
            }
            if (near <= 0 || near < size || near == size && (z.Kind != WarZoneKind.Airbase || worst.Kind == WarZoneKind.Airbase)) continue;
            worst = z;
            size = near;
        }
        return worst;
    }

    private static List<Place> Places(WarModel model, byte side, AirSituation s, Zone raided)
    {
        List<Place> places = placeScratch ??= new List<Place>();
        places.Clear();
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive off = model.Offensives[i];
            if (off.Side != side || off.Phase > WarOffensivePhase.Attack ||
                !model.TryGetZone(WarGeneralAi.GetCurrentTargetZoneId(model, off), out Zone goal) || goal.Owner == side) continue;
            Add(places, goal, off.FrontId, off.Phase == WarOffensivePhase.Attack ? 1.25f : 0.9f);
        }
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            bool falling = z.CandidateOwner != 0 && z.CandidateOwner != side && z.CaptureHoldSeconds > 0f;
            if (falling || Power(s, z) > SomeEnemy) Add(places, z, 0, falling ? 1.35f : 1.1f);
        }
        Front main = MainFront(model, side);
        Zone enemy = EnemyZone(model, side, main);
        if (enemy != null) Add(places, enemy, main != null ? main.Id : 0, 0.8f);
        if (raided != null) Add(places, raided, 0, 0f);

        for (int i = 0; i < places.Count; i++)
        {
            Place p = places[i];
            p.Own = p.Zone.Owner == side;
            p.Enemy = Power(s, p.Zone);
            foreach (AirDefenceSite d in s.Defences)
            {
                if (Near(d.X, d.Z, p.Zone, d.HighM)) p.High++;
                if (Near(d.X, d.Z, p.Zone, d.LowM)) p.Low++;
            }
            foreach (AirContact c in s.Contacts)
                if (c.Fighter && Near(c.X, c.Z, p.Zone, FighterM)) p.Fighters++;
            foreach ((float x, float z) in s.Losses)
                if (Near(x, z, p.Zone, LossM)) p.Losses++;
            for (int k = 0; k < model.AirPackages.Count; k++)
            {
                WarAirPackage up = model.AirPackages[k];
                if (up.Side != side || up.Phase == WarAirPhase.Rtb || up.TargetZoneId != p.Zone.Id) continue;
                if (up.Kind == WarAirPackageKind.Sead) p.Sead = true;
                else if (up.Kind == WarAirPackageKind.CapSweep) p.Cap = true;
                else p.Strikers = true;
            }
            p.Trip = Trip(model, side, p.Zone);
            places[i] = p;
        }
        return places;
    }

    private static void Add(List<Place> places, Zone zone, int frontId, float weight)
    {
        for (int i = 0; i < places.Count; i++)
        {
            if (places[i].Zone != zone) continue;
            Place p = places[i];
            p.Weight = Math.Max(p.Weight, weight);
            if (p.FrontId == 0) p.FrontId = frontId;
            places[i] = p;
            return;
        }
        places.Add(new Place { Zone = zone, FrontId = frontId, Weight = weight });
    }

    private static float Power(AirSituation s, Zone z)
    {
        float power = s.EnemyPower != null ? s.EnemyPower(z.X, z.Z) : 0f;
        return float.IsNaN(power) ? 0f : power;
    }

    /// <summary>How well helicopters can help there: they are slow, and a place far from every base is lost by the time they come.</summary>
    private static float Trip(WarModel model, byte side, Zone to)
    {
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner == side && z.Kind == WarZoneKind.Airbase) nearest = Math.Min(nearest, MathF.Sqrt((z.X - to.X) * (z.X - to.X) + (z.Z - to.Z) * (z.Z - to.Z)));
        }
        return Math.Clamp(1.2f - nearest / HeloTripM, 0.25f, 1f);
    }

    private static bool Near(float x, float z, Zone zone, float metres) =>
        (x - zone.X) * (x - zone.X) + (z - zone.Z) * (z - zone.Z) <= metres * metres;

    private static float Toss(int seed, WarAirPackageKind kind)
    {
        uint h = unchecked((uint)seed * 73856093u ^ ((uint)kind + 1u) * 19349663u);
        h ^= h >> 13;
        h = unchecked(h * 0x5bd1e995u);
        return ((h ^ (h >> 15)) & 1023u) / 1023f;
    }

    private static Front MainFront(WarModel model, byte side)
    {
        Front best = null;
        int bestScore = int.MinValue;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (f.Side != side || f.IsFallbackLine) continue;
            int score = 0;
            if (f.Directive.Priority == WarPriority.Main) score += 100;
            if (f.Posture == WarPosture.Breakthrough) score += 60;
            else if (f.Posture == WarPosture.Advance) score += 35;
            else if (f.Posture == WarPosture.Hold) score += 10;
            score += f.LinkIds.Length * 5;
            if (score > bestScore)
            {
                bestScore = score;
                best = f;
            }
        }
        return best;
    }

    private static Zone EnemyZone(WarModel model, byte side, Front preferredFront)
    {
        if (preferredFront != null)
        {
            if (preferredFront.Directive.ObjectiveId > 0 &&
                model.TryGetZone(preferredFront.Directive.ObjectiveId, out Zone objZone) &&
                objZone.Owner != side)
            {
                return objZone;
            }

            for (int i = 0; i < preferredFront.LinkIds.Length; i++)
            {
                if (!model.TryGetLink(preferredFront.LinkIds[i], out Link link)) continue;
                if (model.TryGetZone(link.ZoneA, out Zone za) && za.Owner != side) return za;
                if (model.TryGetZone(link.ZoneB, out Zone zb) && zb.Owner != side) return zb;
            }
        }

        Zone best = null;
        float bestStr = float.MaxValue;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner == side) continue;
            if (z.Strength < bestStr)
            {
                bestStr = z.Strength;
                best = z;
            }
        }
        return best;
    }
}
