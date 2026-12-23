using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// Runtime ground-vehicle templates (nomodkit mods/boscalisummer/vehicles/DESIGN.md). Speeds in km/h like the game's
// GroundVehicle fields, masses in kg, lengths in metres. A size, armour, speed or acceleration of 0 keeps the donor's.
// Acceleration is GroundVehicleJob's drive multiplier (up to 5 m/s² per unit, mass-independent; 1.0 on every stock
// vehicle): it is also all the climbing force, and in the sandbox 0.6 and 0.15 stalled on a 16° slope that 0.8 climbed.
internal sealed class GroundSpec
{
    public string Id;            // vehicles/<Id> folder
    public string JsonKey;       // encyclopedia key and prefab name; never rename once shipped
    public string DonorKey;      // stock VehicleDefinition whose prefab and definition are cloned
    public string UnitName;
    public string Code;
    public string Description;
    public float LengthM, WidthM, HeightM;
    public float MassKg;
    public float Value;
    public float ArmorTier;
    public float RoadKph, OffroadKph;
    public float Acceleration;
    public float RideHeightM;    // physics root above the ground at rest = definition.spawnOffset.y
    public string ArtPrefix;     // textures are ArtPrefix + ".<material>_b|_n|_m"
    public string Model;         // BSMP logical name; missing => the template keeps the donor's visuals
    public int PrefabHash;

    // Bounding radius (metres) for Unit.maxRadius when the vehicle replaces the donor's dimensions.
    // Uses horizontal half-diagonal floored by height * 0.65 so tall walkers (TW-7) and huge cruisers (Kolos)
    // get accurate camera framing, obstacle clearance, and turret range-check margins.
    public float ComputeMaxRadius()
    {
        if (LengthM <= 0f && WidthM <= 0f && HeightM <= 0f) return 0f;
        float len = LengthM > 0f ? LengthM : WidthM;
        float wid = WidthM > 0f ? WidthM : LengthM;
        float horizRadius = 0.5f * (float)Math.Sqrt((double)len * len + (double)wid * wid);
        float heightRadius = HeightM * 0.65f;
        return Math.Max(2f, Math.Max(horizRadius, heightRadius));
    }
}

internal static class GroundSpecs
{
    public const string Subsystem = "ground";

    // Command posts keep the donor truck's size, armour, speeds and ride height; both donors weigh 20 t (+1 t shelter).
    // One shelter per truck: its own BSMP (the HLT one has a sub-frame) and its truck's paint on the shared UVs.
    public static readonly GroundSpec HltCommandPost = new GroundSpec
    {
        Id = "cp", JsonKey = "BS_HLTCommandPost", DonorKey = "HLT-R", UnitName = "HLT Command Post", Code = "HLT-CP",
        Description = "Stock HLT 8x8 carrying a command shelter. When it stops it raises a mast radar and two satcom " +
            "dishes and shares its radar picture over the datalink.",
        MassKg = 21000f, Value = 14f, RideHeightM = 0.9f,
        ArtPrefix = "BoscaliSummer.Ground.CpHlt", Model = "BoscaliSummer.Ground.CpHlt.model", PrefabHash = 0x42534731, // 'BSG1'
    };

    public static readonly GroundSpec MsvCommandPost = new GroundSpec
    {
        Id = "cp", JsonKey = "BS_MSVCommandPost", DonorKey = "Truck2-R", UnitName = "MSV Command Post", Code = "MSV-CP",
        Description = "Stock MSV 8x8 carrying a command shelter. When it stops it raises a mast radar and two satcom " +
            "dishes and shares its radar picture over the datalink.",
        MassKg = 21000f, Value = 14f, RideHeightM = 1.26f,
        ArtPrefix = "BoscaliSummer.Ground.CpMsv", Model = "BoscaliSummer.Ground.CpMsv.model", PrefabHash = 0x42534732, // 'BSG2'
    };

    public static readonly GroundSpec Rk6 = new GroundSpec
    {
        Id = "rk6", JsonKey = "BS_RK6Lasica", DonorKey = "AFV8_IFV", UnitName = "RK-6 Lasica", Code = "RK-6",
        Description = "Fast 6x6 scout with a 30 mm unmanned turret, two ATGM tubes and a mast sensor that sees out " +
            "to 9 km. Leads recon brigades.",
        LengthM = 7.3f, WidthM = 3.0f, HeightM = 2.9f, MassKg = 17000f, Value = 2.6f, ArmorTier = 2f,
        RoadKph = 120f, OffroadKph = 75f, Acceleration = 1.6f, RideHeightM = 1.4f,
        ArtPrefix = "BoscaliSummer.Ground.Rk6", Model = "BoscaliSummer.Ground.Rk6.model", PrefabHash = 0x42534733, // 'BSG3'
    };

    public static readonly GroundSpec Tw7 = new GroundSpec
    {
        Id = "tw7", JsonKey = "BS_TW7Volot", DonorKey = "AFV8_IFV", UnitName = "TW-7 Volot", Code = "TW-7",
        Description = "Reverse-knee tactical walker for broken ground. Two 30 mm rotary cannon arms and a four-cell " +
            "missile box; fights IFVs and helicopters at close range.",
        LengthM = 4.4f, WidthM = 4.6f, HeightM = 7.0f, MassKg = 26000f, Value = 4.5f, ArmorTier = 3f,
        RoadKph = 50f, OffroadKph = 45f, Acceleration = 0.8f, RideHeightM = 3.4f,
        ArtPrefix = "BoscaliSummer.Ground.Tw7", Model = "BoscaliSummer.Ground.Tw7.model", PrefabHash = 0x42534734, // 'BSG4'
    };

    // The TW-7 rig (nomodkit vehicles/tw7/art/SPEC.md): hip centre 3.40 m up (= the ride height), legs in the planes
    // x = +-1.05, hip (0, 3.40) -> knee (0.83, 2.33) -> rear ankle (0, 1.81) in (forward, up) metres, a rigid lower leg
    // and toe plate under the ankle. The knee points forward (the bird look is the rear ankle), so no reverse knee.
    // Stride, stance centre and step keep the knee and the planted ankle within the art's +-30 deg and the hip within
    // -40..+25 deg (GroundDomainTests); it walks at 0.94 Hz up to 2.5 m/s and runs at its 12.5 m/s off-road top speed.
    public static readonly WalkerLegs Tw7Legs = new WalkerLegs(hipHeight: 3.40f, halfSpan: 1.05f, footOutset: 0f,
        thigh: 1.354f, shin: 0.979f, ankleHeight: 1.81f, stride: 1.6f, stepHeight: 0.30f, duty: 0.6f, bobHeight: 0.06f,
        reverseKnee: false, stanceCentre: -0.17f, walkSpeed: 2.5f, runSpeed: 12.5f, runDuty: 0.3f);

    public static readonly GroundSpec Ldc8 = new GroundSpec
    {
        Id = "ldc8", JsonKey = "BS_LDC8Roj", DonorKey = "Truck2-MLRS", UnitName = "LDC-8 Roj", Code = "LDC-8",
        Description = "Armoured 8-axle drone carrier. Its elevating 24-cell magazine fires salvos of loitering " +
            "munitions at datalink and fire-support targets.",
        LengthM = 16.5f, WidthM = 3.6f, HeightM = 4.0f, MassKg = 38000f, Value = 18f, ArmorTier = 2f,
        RoadKph = 80f, OffroadKph = 40f, Acceleration = 1f, RideHeightM = 1.25f,
        ArtPrefix = "BoscaliSummer.Ground.Ldc8", Model = "BoscaliSummer.Ground.Ldc8.model", PrefabHash = 0x42534735, // 'BSG5'
    };

    // DESIGN.md asks for armour tier 7 once the tiers are checked. The game compares armorTier with each weapon's
    // WeaponInfo.armorTierEffectiveness (CombatAI.AnalyzeTarget, Turret target scoring), so a tier above every
    // weapon's would leave the cruiser untargetable by AI. Kept at the MBT's 6 until the weapon tiers are measured.
    public static readonly GroundSpec Kolos = new GroundSpec
    {
        Id = "kolos", JsonKey = "BS_KolosCruiser", DonorKey = "MBT", UnitName = "Kolos Land Cruiser", Code = "KOLOS",
        Description = "Tracked land warship on four independent track units: two twin 155 mm naval railgun turrets, " +
            "a 24-cell ship VLS (NL-98 SAM and AGM-48 strike), four 30 mm naval CIWS, an 80 kW naval air-defense " +
            "laser, and a 60 km naval radar. Slow, enormous, armed for everything.",
        LengthM = 42f, WidthM = 18f, HeightM = 15f, MassKg = 3800000f, Value = 120f, ArmorTier = 6f,
        RoadKph = 30f, OffroadKph = 22f, Acceleration = 1f, RideHeightM = 2.6f,
        ArtPrefix = "BoscaliSummer.Ground.Kolos", Model = "BoscaliSummer.Ground.Kolos.model", PrefabHash = 0x42534736, // 'BSG6'
    };

    public static readonly GroundSpec Dlv2 = new GroundSpec
    {
        Id = "dlv2", JsonKey = "BS_DLV2Sokolnik", DonorKey = "Truck2-L", UnitName = "DLV-2 Sokolnik", Code = "DLV-2",
        Description = "Armoured 6-axle drone launcher. One sealed box holds a Hammerhead, a Manta, two Sakers or four " +
            "Remoras. Take control of the truck and launch: the box rises, the seal opens and you leave on rails.",
        LengthM = 15f, WidthM = 3.6f, HeightM = 4.0f, MassKg = 36000f, Value = 18f, ArmorTier = 2f,
        RoadKph = 80f, OffroadKph = 40f, Acceleration = 1f, RideHeightM = 1.25f,
        ArtPrefix = "BoscaliSummer.Ground.Dlv2", Model = "BoscaliSummer.Ground.Dlv2.model", PrefabHash = 0x42534737, // 'BSG7'
    };

    // Registration order = network index order, identical on host and clients.
    public static readonly GroundSpec[] All = { HltCommandPost, MsvCommandPost, Rk6, Tw7, Ldc8, Kolos, Dlv2 };
}

// Stock GroundVehicleJob suspension: one ray from the unit root along its down axis finds radarAlt (root height above
// the ground plane); the spring pushes springRate * max(suspensionTravel - radarAlt, 0) along the ground normal and
// the damper adds dampingRate * closing speed (compression only); nothing acts above 2 * suspensionTravel.
// Stock vehicles use springRate = 50 * mass and dampingRate = springRate / 10 (HLT-R and Truck2-R 20 t: 1e6; AFV8 30 t:
// 1.5e6; Linebreaker 40 t: 2e6; MBT 59 t: 3e6, travel 1.10 / 1.405 / 1.8 / 1.5 / 1.7, spawnOffset.y 0.9 / 1.26 / 1.6 /
// 1.35 / 1.55), so every vehicle sags g / 50 = 0.196 m, rings at sqrt(50) = 7.1 rad/s with damping ratio
// 5 / sqrt(50) = 0.35, whatever its mass. Sizing:
//     springRate = 50 * m,  dampingRate = 5 * m,  suspensionTravel = rideHeight + g / 50
// so the resting root sits exactly at rideHeight (= spawnOffset.y, where TryAttachToSurface places it).
internal readonly struct GroundSuspension
{
    public const float Gravity = 9.81f;
    public const float SpringPerKg = 50f;
    public const float DampingPerSpring = 0.1f;
    public const float Sag = Gravity / SpringPerKg;

    public readonly float Travel;
    public readonly float SpringRate;
    public readonly float DampingRate;

    public GroundSuspension(float travel, float springRate, float dampingRate)
    {
        Travel = travel;
        SpringRate = springRate;
        DampingRate = dampingRate;
    }

    public static GroundSuspension Size(float rideHeightM, float massKg)
    {
        if (!(rideHeightM > 0f) || !(massKg > 0f)) throw new ArgumentOutOfRangeException(nameof(massKg), "ride height and mass must be positive");
        float spring = SpringPerKg * massKg;
        return new GroundSuspension(rideHeightM + Sag, spring, spring * DampingPerSpring);
    }

    // Root height above the ground where the spring carries the weight.
    public static float RestHeight(float travel, float springRate, float massKg) => travel - massKg * Gravity / springRate;
}

// Two-legged walker geometry in metres, measured from the art's rest pose (feet flat on the ground plane).
internal readonly struct WalkerLegs
{
    public readonly float HipHeight;   // hip joint above the ground plane
    public readonly float HalfSpan;    // foot centre to the body centreline
    public readonly float FootOutset;  // foot centre outboard of its hip joint
    public readonly float Thigh;       // hip to knee
    public readonly float Shin;        // knee to ankle
    public readonly float AnkleHeight; // ankle above the sole
    public readonly float Stride;      // stance stroke of one foot, front to back
    public readonly float StepHeight;  // swing apex lift
    public readonly float Duty;        // stance share of a gait cycle walking, 0.5..0.9
    public readonly float BobHeight;   // body rise at mid-stance at walking pace
    public readonly bool ReverseKnee;  // knee behind the hip-to-ankle line (digitigrade); read it off the rest pose
    public readonly float StanceCentre; // middle of the stance stroke, ahead of the hip (negative: behind it)
    public readonly float WalkSpeed;   // foot speed of a full stride (Pace); 0 = always a full stride
    public readonly float RunSpeed;    // foot speed where the stance share has fallen to RunDuty (Pace); 0 = never runs
    public readonly float RunDuty;     // stance share at RunSpeed and above, below 0.5: both feet off the ground between steps

    public WalkerLegs(float hipHeight, float halfSpan, float footOutset, float thigh, float shin, float ankleHeight,
        float stride, float stepHeight, float duty, float bobHeight, bool reverseKnee = true, float stanceCentre = 0f,
        float walkSpeed = 0f, float runSpeed = 0f, float runDuty = 0f)
    {
        ReverseKnee = reverseKnee;
        StanceCentre = stanceCentre;
        WalkSpeed = walkSpeed;
        RunSpeed = runSpeed;
        RunDuty = runDuty;
        HipHeight = hipHeight;
        HalfSpan = halfSpan;
        FootOutset = footOutset;
        Thigh = thigh;
        Shin = shin;
        AnkleHeight = ankleHeight;
        Stride = stride;
        StepHeight = stepHeight;
        Duty = duty;
        BobHeight = bobHeight;
    }
}

// Joint angles in radians. Pitch is about the hip's side axis, positive toward the nose (a Unity X rotation of
// -angle swings a hanging bone forward). Apply them as offsets from the rest pose's own Leg(legs, 0, 0, 0).
internal readonly struct LegPose
{
    public readonly float Hip;     // thigh pitch from straight down
    public readonly float Knee;    // shin relative to the thigh; positive (reverse knee) swings the shin forward
    public readonly float Ankle;   // foot relative to the shin; keeps the sole level
    public readonly float Roll;    // hip splay outboard; counter it at the ankle to keep the sole flat
    public readonly float Reach;   // ankle ahead of the hip, m
    public readonly float Lift;    // sole above the ground plane, m
    public readonly bool Reached;  // false when the target was out of reach and the leg was clamped

    public LegPose(float hip, float knee, float ankle, float roll, float reach, float lift, bool reached)
    {
        Hip = hip;
        Knee = knee;
        Ankle = ankle;
        Roll = roll;
        Reach = reach;
        Lift = lift;
        Reached = reached;
    }
}

internal readonly struct WalkerPose
{
    public readonly LegPose Left;
    public readonly LegPose Right;
    public readonly float Bob;     // body rise, m
    public readonly float Sway;    // body shift toward the nose, m

    public WalkerPose(LegPose left, LegPose right, float bob, float sway = 0f)
    {
        Left = left;
        Right = right;
        Bob = bob;
        Sway = sway;
    }
}

// Procedural gait for a digitigrade (reverse-knee) two-legged walker. The caller keeps one phase per walker, advances
// it from the distance travelled and the yaw turned each frame, and solves the pose from the phase and the stroke
// shares of the current speed and yaw rate.
internal static class GroundGait
{
    // A stance foot strokes Stride * |share| backwards while the body covers the same distance, so the phase advances
    // Duty / Stride cycles per metre of foot travel; turning moves each foot HalfSpan metres per radian.
    public static float Advance(float phase, float distanceM, float yawRad, in WalkerLegs legs)
    {
        if (!(legs.Stride > 0f)) return phase; // standing (Pace at rest): no stroke to time
        float travel = Math.Abs(distanceM) + Math.Abs(yawRad) * legs.HalfSpan;
        double next = phase + travel * legs.Duty / legs.Stride;
        return (float)(next - Math.Floor(next));
    }

    // Signed stroke share of each foot: +1 walks forward, -1 backwards; turning right (positive yaw rate, Unity +Y)
    // strokes the left foot forward and the right foot back. Both are 0 standing still.
    public static void Shares(float speed, float yawRate, float halfSpan, out float left, out float right)
    {
        float arc = yawRate * halfSpan;
        float total = Math.Abs(speed) + Math.Abs(arc);
        if (total < 1e-4f)
        {
            left = right = 0f;
            return;
        }
        left = (speed + arc) / total;
        right = (speed - arc) / total;
    }

    // The legs for a foot speed (|speed| + |yaw rate| * HalfSpan, m/s). Below WalkSpeed the stride, step, bob and stance
    // centre shrink at the walking cadence, so a walker that slows down brings its feet in under the hips instead of
    // sliding them; above it the stance share falls toward RunDuty at RunSpeed, so a fast walker runs (a longer cycle,
    // the body lowest at mid-stance) instead of stepping ever faster. Feed the result to Advance and Solve alike: the
    // stance foot then stays planted at any pace. A WalkSpeed of 0 returns the legs unchanged.
    public static WalkerLegs Pace(in WalkerLegs legs, float footSpeed)
    {
        if (!(legs.WalkSpeed > 0f)) return legs;
        float pace = Math.Abs(footSpeed);
        float stroke = Math.Min(pace / legs.WalkSpeed, 1f);
        float duty = legs.Duty, bob = legs.BobHeight;
        if (legs.RunSpeed > legs.WalkSpeed && legs.RunDuty > 0f && legs.RunDuty < legs.Duty)
        {
            float run = Math.Min(Math.Max((pace - legs.WalkSpeed) / (legs.RunSpeed - legs.WalkSpeed), 0f), 1f);
            duty += (legs.RunDuty - legs.Duty) * run;
            bob *= 1f - 2f * run; // vaults over the stance leg walking, sinks onto it running
        }
        return new WalkerLegs(legs.HipHeight, legs.HalfSpan, legs.FootOutset, legs.Thigh, legs.Shin, legs.AnkleHeight,
            legs.Stride * stroke, legs.StepHeight * stroke, duty, bob * stroke, legs.ReverseKnee, legs.StanceCentre * stroke,
            legs.WalkSpeed, legs.RunSpeed, legs.RunDuty);
    }

    // Left foot leads the cycle, the right one is half a cycle behind. The body is highest at each mid-stance (lowest when
    // Pace made BobHeight negative). sway and rise move the body (idle sway) while the feet stay where they stand.
    public static WalkerPose Solve(in WalkerLegs legs, float phase, float shareLeft, float shareRight, float sway = 0f,
        float rise = 0f)
    {
        float moving = Math.Max(Math.Abs(shareLeft), Math.Abs(shareRight));
        float bob = legs.BobHeight * moving * (float)Math.Cos(4.0 * Math.PI * (phase - legs.Duty * 0.5f)) + rise;
        return new WalkerPose(Foot(legs, phase, shareLeft, bob, sway), Foot(legs, phase + 0.5f, shareRight, bob, sway), bob, sway);
    }

    private static LegPose Foot(in WalkerLegs legs, float legPhase, float share, float bob, float sway)
    {
        float p = legPhase - (float)Math.Floor(legPhase);
        float centre = legs.StanceCentre - sway;
        if (p < legs.Duty) return Leg(legs, centre + share * legs.Stride * (0.5f - p / legs.Duty), 0f, bob);
        double u = (p - legs.Duty) / (1f - legs.Duty);
        float reach = centre + share * legs.Stride * 0.5f * -(float)Math.Cos(Math.PI * u);
        float lift = Math.Abs(share) * legs.StepHeight * (float)Math.Sin(Math.PI * u);
        return Leg(legs, reach, lift, bob);
    }

    // Two-bone solve in the leg's plane (after the hip splays the leg outboard). A reverse knee sits behind the
    // hip-to-ankle line, so the thigh swings back from that line by the hip angle and the shin swings forward past the
    // thigh; a plain knee mirrors both.
    public static LegPose Leg(in WalkerLegs legs, float reach, float lift, float bob)
    {
        float drop = legs.HipHeight + bob - legs.AnkleHeight - lift;
        float roll = (float)Math.Atan2(legs.FootOutset, drop);
        double down = Math.Sqrt((double)drop * drop + (double)legs.FootOutset * legs.FootOutset);
        double t = legs.Thigh, s = legs.Shin;
        double wanted = Math.Sqrt((double)reach * reach + down * down);
        double d = Math.Min(Math.Max(wanted, Math.Abs(t - s) + 1e-4), t + s - 1e-4);
        double line = Math.Atan2(reach, down);
        double atHip = Math.Acos(Clamp((t * t + d * d - s * s) / (2.0 * t * d)));
        double atKnee = Math.Acos(Clamp((t * t + s * s - d * d) / (2.0 * t * s)));
        double bend = legs.ReverseKnee ? 1.0 : -1.0;
        double thigh = line - bend * atHip;
        double knee = bend * (Math.PI - atKnee);
        return new LegPose((float)thigh, (float)knee, (float)-(thigh + knee), roll, reach, lift,
            Math.Abs(wanted - d) < 1e-3);
    }

    private static double Clamp(double cosine) => Math.Min(1.0, Math.Max(-1.0, cosine));
}
