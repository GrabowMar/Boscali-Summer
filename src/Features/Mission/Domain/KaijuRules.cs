using System;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum KaijuMove : byte { None, Claw, Tail, Jaws, Lance, Barrage, Pounce, Roar, Burrow, Rise, Vent, Death }

internal enum KaijuStage : byte { Windup, Active, Recover }

internal enum KaijuZone : byte { Throat, ChimneyFore, ChimneyAft, RibsL, RibsR, ElbowL, ElbowR, KneeL, KneeR, TailRoot, Core }

internal enum KaijuBand : byte { Cold, Hot, Molten }

/// <summary>What the beast should do now. A player's keys and the AI fill the same order.</summary>
internal struct KaijuOrder
{
    public float Yaw, Throttle, AimX, AimY, AimZ;
    public bool Gallop, Hold;
    public KaijuMove Move;
}

internal struct KaijuSense
{
    public float Distance, Bearing;
    public bool Air;
    public int Missiles;
}

/// <summary>
/// The kaiju's furnace, attacks and broken zones: what it may start, how long each part lasts and how hard its crust is at each
/// heat; no game types.
/// </summary>
internal sealed class KaijuBeast
{
    public const int Zones = 11, ShellsPerChimney = 12, AirbasesToWin = 3;
    public const float RestHeat = 55f, HeatDrift = 1.5f, Quench = 12f, VentTo = 40f, ComboWindow = 1.2f, LanceTurn = 40f;

    internal readonly struct Spec
    {
        public readonly float Windup, Active, Recover, Heat, Cooldown, Reach;
        public readonly bool Rooted;

        public Spec(float windup, float active, float recover, float heat, float cooldown, float reach, bool rooted)
        {
            Windup = windup; Active = active; Recover = recover; Heat = heat; Cooldown = cooldown; Reach = reach; Rooted = rooted;
        }
    }

    private static readonly Spec[] Specs =
    {
        default,
        new Spec(0.7f, 0.35f, 0.65f, 0f, 0f, 78f, false),       // Claw
        new Spec(0.8f, 0.7f, 0.9f, 0f, 3f, 83f, true),          // Tail
        new Spec(0.6f, 0.3f, 0.8f, 0f, 2f, 60f, false),         // Jaws
        new Spec(1.3f, 7f, 1.2f, 9f, 4f, 5000f, false),         // Lance: heat per second
        new Spec(1f, 1.8f, 0.8f, 20f, 12f, 6000f, true),        // Barrage
        new Spec(0.9f, 3f, 1.2f, 12f, 5f, 360f, true),          // Pounce: Active is set at the leap
        new Spec(0.9f, 1.6f, 0.9f, 25f, 25f, 1200f, true),      // Roar
        new Spec(2.4f, 40f, 2f, 15f, 20f, 1040f, true),         // Burrow
        new Spec(0f, 5f, 0.5f, 0f, 0f, 0f, true),               // Rise
        new Spec(0f, 5f, 0.6f, 0f, 0f, 0f, true),               // Vent
        new Spec(0f, float.MaxValue, 0f, 0f, 0f, 0f, true),     // Death
    };

    private static readonly float[] Hits = { 5f, 4f, 4f, 4f, 4f, 4f, 4f, 4f, 4f, 3f, 16f };

    private readonly float[] ready = new float[Specs.Length];
    private float clock, lastClaw = -10f, activeFor;

    public float Heat { get; private set; } = RestHeat;
    public KaijuMove Move { get; private set; }
    public KaijuStage Stage { get; private set; }
    public float StageTime { get; private set; }
    /// <summary>Claw blows in a row: 0 right, 1 left, 2 both.</summary>
    public int Combo { get; private set; }
    public uint Broken { get; private set; }

    public static Spec Of(KaijuMove move) => Specs[(int)move];
    public static float HitsOf(KaijuZone zone) => Hits[(int)zone];
    public static KaijuBand BandOf(float heat) => heat < 30f ? KaijuBand.Cold : heat < 80f ? KaijuBand.Hot : KaijuBand.Molten;
    public static float Power(float heat) => BandOf(heat) == KaijuBand.Cold ? 0.8f : BandOf(heat) == KaijuBand.Hot ? 1f : 1.35f;
    public static float Pace(float heat) => BandOf(heat) == KaijuBand.Cold ? 0.85f : BandOf(heat) == KaijuBand.Hot ? 1f : 1.15f;
    /// <summary>How far the rib shutters stand open, 0 to 1. They move with the heat, a little ahead of the bands.</summary>
    public static float Ribs(float heat) => heat < 30f ? Clamp((heat - 20f) / 10f) * 0.55f : heat < 80f ? 0.55f : 0.55f + 0.45f * Clamp((heat - 80f) / 6f);

    public static bool Is(uint broken, KaijuZone zone) => (broken & (1u << (int)zone)) != 0;
    public bool Is(KaijuZone zone) => Is(Broken, zone);
    public void Break(KaijuZone zone) => Broken |= 1u << (int)zone;

    /// <summary>Share of a hit that gets through to a zone.</summary>
    public static float Taken(KaijuZone zone, float heat, uint broken)
    {
        KaijuBand band = BandOf(heat);
        if (zone != KaijuZone.Core) return band == KaijuBand.Cold ? 0.35f : band == KaijuBand.Hot ? 0.7f : 1f;
        if (band == KaijuBand.Molten) return 2f;
        // Shut ribs keep the core safe, until one side is shot away.
        return band == KaijuBand.Hot || Is(broken, KaijuZone.RibsL) || Is(broken, KaijuZone.RibsR) ? 1f : 0f;
    }

    public int BrokenCount => Count(Broken);
    public static int Count(uint broken)
    {
        int n = 0;
        for (int i = 0; i < Zones; i++) n += (int)(broken >> i) & 1;
        return n;
    }

    public int Legs
    {
        get
        {
            int n = 0;
            for (KaijuZone z = KaijuZone.ElbowL; z <= KaijuZone.KneeR; z++) if (Is(z)) n++;
            return n;
        }
    }
    public bool CanGallop => Legs == 0;
    public float TurnScale => Is(KaijuZone.TailRoot) ? 0.7f : 1f;
    public int Shells => ((Is(KaijuZone.ChimneyFore) ? 0 : 1) + (Is(KaijuZone.ChimneyAft) ? 0 : 1)) * ShellsPerChimney;
    public bool Under => Move == KaijuMove.Burrow && Stage == KaijuStage.Active;

    /// <summary>Seconds until the move is ready, or -1 when a broken zone has taken it away.</summary>
    public float Wait(KaijuMove move)
    {
        bool lost = move == KaijuMove.Tail && Is(KaijuZone.TailRoot) || move == KaijuMove.Lance && Is(KaijuZone.Throat) ||
            move == KaijuMove.Barrage && Shells == 0 || move == KaijuMove.Pounce && Legs >= 2;
        return lost ? -1f : Math.Max(0f, ready[(int)move] - clock);
    }

    public bool TryStart(KaijuMove move)
    {
        if (move == KaijuMove.None || move > KaijuMove.Burrow || Move != KaijuMove.None || Wait(move) != 0f) return false;
        if (move == KaijuMove.Claw) Combo = clock - lastClaw <= ComboWindow ? (Combo + 1) % 3 : 0;
        Enter(move);
        if (move != KaijuMove.Lance) Heat = Math.Min(100f, Heat + Of(move).Heat);
        return true;
    }

    /// <summary>Rise and Death come from outside; they cut off whatever runs.</summary>
    public void Force(KaijuMove move) => Enter(move);

    /// <summary>The leap has begun and will last this long.</summary>
    public void Fly(float seconds) => activeFor = seconds;

    /// <summary>Ends the active part now: the lance key let go, the digger called up.</summary>
    public void Cut()
    {
        if (Stage == KaijuStage.Active) Next();
    }

    public void Feed(float heat) => Heat = Math.Min(100f, Heat + heat);

    /// <returns>True when a new stage, or the end of the move, began in this step.</returns>
    public bool Tick(float dt, bool inWater, bool hold)
    {
        clock += dt;
        if (Move == KaijuMove.Death) { StageTime += dt; Heat = Math.Max(0f, Heat - 4f * dt); return false; }
        if (Move == KaijuMove.Vent)
        {
            if (Stage == KaijuStage.Active) Heat = Math.Max(VentTo, Heat - (100f - VentTo) / activeFor * dt);
        }
        else if (Move == KaijuMove.Lance && Stage == KaijuStage.Active) Heat = Math.Min(100f, Heat + Of(Move).Heat * dt);
        else if (Heat < 100f) Heat += Math.Max(-HeatDrift * dt, Math.Min(HeatDrift * dt, RestHeat - Heat));
        if (inWater && Move != KaijuMove.Vent) Heat = Math.Max(0f, Heat - Quench * dt);

        // It chokes on its own fire, but not in the air or under the ground.
        if (Heat >= 100f && Move != KaijuMove.Vent && Move != KaijuMove.Pounce && Move != KaijuMove.Burrow && Move != KaijuMove.Rise &&
            (Move == KaijuMove.None || Stage == KaijuStage.Recover || Move == KaijuMove.Lance))
        {
            if (Move != KaijuMove.None) Finish();
            Enter(KaijuMove.Vent);
            if (Shells == 0) activeFor *= 2f;
            return true;
        }
        if (Move == KaijuMove.None) return false;
        StageTime += dt;
        Spec s = Of(Move);
        float length = Stage == KaijuStage.Windup ? s.Windup : Stage == KaijuStage.Active ? activeFor : s.Recover;
        bool charged = Move == KaijuMove.Pounce && Stage == KaijuStage.Windup && hold;
        bool let = Move == KaijuMove.Lance && Stage == KaijuStage.Active && !hold && StageTime > 0.4f;
        if ((StageTime < length || charged) && !let) return false;
        Next();
        return true;
    }

    private void Enter(KaijuMove move)
    {
        Move = move;
        Stage = Of(move).Windup > 0f ? KaijuStage.Windup : KaijuStage.Active;
        StageTime = 0f;
        activeFor = Of(move).Active;
    }

    private void Next()
    {
        StageTime = 0f;
        if (Stage != KaijuStage.Recover) Stage++;
        else Finish();
    }

    private void Finish()
    {
        ready[(int)Move] = clock + Of(Move).Cooldown;
        if (Move == KaijuMove.Claw) lastClaw = clock;
        Move = KaijuMove.None;
        Stage = KaijuStage.Windup;
        StageTime = 0f;
    }

    private static float Clamp(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    /// <summary>The AI's next attack against what it looks at, or None to walk on.</summary>
    public KaijuMove Choose(KaijuSense s)
    {
        float off = Math.Abs(s.Bearing);
        if (Move != KaijuMove.None) return KaijuMove.None;
        if (s.Missiles >= 3 && Heat < 70f && Wait(KaijuMove.Roar) == 0f) return KaijuMove.Roar;
        if (s.Distance <= Of(KaijuMove.Tail).Reach && off > 110f && Wait(KaijuMove.Tail) == 0f) return KaijuMove.Tail;
        if (s.Distance <= Of(KaijuMove.Jaws).Reach && off < 30f && Heat < 45f && Wait(KaijuMove.Jaws) == 0f) return KaijuMove.Jaws;
        if (s.Distance <= Of(KaijuMove.Claw).Reach && off < 60f) return KaijuMove.Claw;
        if (!s.Air && s.Distance > 120f && s.Distance < Of(KaijuMove.Pounce).Reach && off < 25f && Heat < 80f && Wait(KaijuMove.Pounce) == 0f)
            return KaijuMove.Pounce;
        if (!s.Air && s.Distance > 600f && s.Distance < Of(KaijuMove.Burrow).Reach && off < 40f && Heat < 75f && Wait(KaijuMove.Burrow) == 0f)
            return KaijuMove.Burrow;
        if (s.Distance > 300f && s.Distance < Of(KaijuMove.Lance).Reach && off < 60f && Heat < 60f && Wait(KaijuMove.Lance) == 0f)
            return KaijuMove.Lance;
        if (s.Distance > 300f && s.Distance < Of(KaijuMove.Barrage).Reach && Heat < 75f && Wait(KaijuMove.Barrage) == 0f)
            return KaijuMove.Barrage;
        return KaijuMove.None;
    }
}
