using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// How the hangar shows the aircraft on the apron: as it is, with glass for a skin, or coloured by how much it takes.
internal enum HangarView { Skin, Xray, Armour }

// What is under the skin, in the order of the list and its number keys.
internal enum HangarSystem { Engines, Fuel, Crew, Weapons, Sensors, Defence }

// What one round does to a part. The sums are the game's own: UnitPart.TakeDamage and DamageEffects.ArmorPenetrate, for a
// round that arrives at full speed and hits square on.
internal static class HangarHit
{
    internal const float Health = 100f;
    // More rounds than this is a part that this gun does not get through in a fight.
    internal const int Many = 200;

    public static float Damage(float pierce, float blast, float armour, float pierceTolerance, float blastTolerance) =>
        Math.Max(pierce - armour, 0f) / Math.Max(pierceTolerance, .01f) + Math.Max(blast, 0f) / Math.Max(blastTolerance, .01f);

    // Rounds until the part has lost this much health. 0: no number of them is enough.
    public static int Rounds(float damage, float health) => damage <= 0f ? 0 : (int)Math.Min(Math.Ceiling(health / damage), 9999d);

    // What is left of a round behind the armour. The game lets it go on while it keeps about a third of its speed.
    public static float Behind(float pierce, float armour, float atMuzzle)
    {
        float left = pierce - armour * 2f;
        return pierce > armour && left > atMuzzle * .3162f ? left : 0f;
    }

    // The colour step: 0 falls to a burst, 4 shrugs this round off.
    public static int Step(int rounds) => rounds <= 0 || rounds > Many ? 4 : rounds <= 2 ? 0 : rounds <= 5 ? 1 : rounds <= 15 ? 2 : 3;
}

// Sizes of the things the game has only figures for. They are drawn as big as their figures say.
internal static class HangarShapes
{
    // Metres across. A fighter engine of 98 kN is about 0.9 m, and thrust goes with the area.
    public static float JetWidth(float newtons) => Clamp(.9f * (float)Math.Sqrt(Math.Max(newtons, 0f) / 98000f), .3f, 2.6f);

    // Fuel takes 0.8 kg a litre. The tank has the shape of the part around it, a skin's shape fills about half of its box.
    public static float TankScale(float kilograms, float boxVolume)
    {
        if (boxVolume <= 0f) return .6f;
        return Clamp((float)Math.Pow(kilograms / 800f / (boxVolume * .5f), 1d / 3d), .35f, .85f);
    }

    private static float Clamp(float value, float low, float high) => Math.Min(Math.Max(value, low), high);
}

// The game names parts for programmers: "wing1_L", "Fuselage_Aft". This says which place that is.
internal enum HangarPlace { Body, Nose, Cockpit, MidBody, RearBody, Engine, Wing, WingTip, Aileron, Flap, Fin, Rudder, Tailplane, Rotor, Gear }

internal static class HangarPlaces
{
    private static readonly (string Word, HangarPlace Place)[] Words =
    {
        // The narrower word first: a wing tip is a wing too, and a rudder may be called a tail.
        ("wingtip", HangarPlace.WingTip), ("aileron", HangarPlace.Aileron), ("elevon", HangarPlace.Aileron), ("flap", HangarPlace.Flap),
        ("ruddervator", HangarPlace.Tailplane), ("rudder", HangarPlace.Rudder), ("vstab", HangarPlace.Fin), ("vtail", HangarPlace.Fin), ("tailfin", HangarPlace.Fin),
        ("elevator", HangarPlace.Tailplane), ("hstab", HangarPlace.Tailplane), ("tailplane", HangarPlace.Tailplane), ("canard", HangarPlace.Tailplane),
        ("rotor", HangarPlace.Rotor), ("blade", HangarPlace.Rotor), ("gear", HangarPlace.Gear), ("engine", HangarPlace.Engine), ("nacelle", HangarPlace.Engine),
        ("wing", HangarPlace.Wing), ("nose", HangarPlace.Nose), ("cockpit", HangarPlace.Cockpit), ("cabin", HangarPlace.Cockpit),
        ("tail", HangarPlace.RearBody), ("aft", HangarPlace.RearBody), ("fin", HangarPlace.Fin),
        ("fuselage_r", HangarPlace.RearBody), ("fuselage_a", HangarPlace.RearBody), ("fuselage_f", HangarPlace.Nose), ("mid", HangarPlace.MidBody),
        ("center", HangarPlace.MidBody), ("fuselage_m", HangarPlace.MidBody),
    };

    public static HangarPlace Of(string partName)
    {
        foreach ((string word, HangarPlace place) in Words)
            if ((partName ?? "").IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return place;
        return HangarPlace.Body;
    }
}
