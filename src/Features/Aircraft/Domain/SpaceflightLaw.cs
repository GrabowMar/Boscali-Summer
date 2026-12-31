using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>What a spacecraft's engines and steering jets can do. Metres, seconds, newtons, radians.</summary>
internal struct SpaceHull
{
    public float TopMs;                     // speed of a full throttle with flight assist
    public float MainN;                     // all main engines
    public float SideMs2, RetroMs2;         // the steering jets: across, and against the flight
    public float PitchRate, YawRate, RollRate, TurnMs2; // turning: rates, and how fast they build up (rad/s2)
    public float LiftMs;                    // rolling speed at which a pull on the stick lifts it off; 0 for a ship that never lands
}

internal enum SpacePhase : byte { Rest, Flight }

/// <summary>
/// How the airless maps' ships fly. No air holds or turns them: jets turn the hull, the main engines push along the nose and nowhere else.
/// ASSIST is the computer that makes that flyable, as on the Apollo lunar module's rate-command mode: it kills the sideways drift and holds the
/// speed the throttle asks for. DRIFT is Newton alone.
/// </summary>
internal static class SpaceflightLaw
{
    private const float RateGain = 4f, SlipGain = 1.1f, SpeedGain = 1.2f;
    public const float SettleMs = 3.5f, TouchMs = 1.2f, SettleBelowMs = 30f;

    /// <summary>The aircraft that fly on the airless maps, and nowhere else.</summary>
    public static bool IsSpacecraft(string jsonKey) => jsonKey is Sf92Domain.JsonKey or Ff12Domain.JsonKey;

    public static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

    /// <summary>Turning acceleration about one axis for a stick position of -1 to 1.</summary>
    public static float Turn(float stick, float mostRate, float rate, float most) => Clamp((Clamp(stick, -1f, 1f) * mostRate - rate) * RateGain, -most, most);

    /// <summary>Acceleration that takes a drift out.</summary>
    public static float Slip(float drift, float most) => Clamp(-drift * SlipGain, -most, most);

    /// <summary>Share of the main engines' thrust, and the push of the jets against the flight, for a lever from 0 to 1.</summary>
    public static (float main, float retro) Drive(in SpaceHull hull, bool assist, float lever, float brake, float ahead, float kg)
    {
        lever = Clamp(lever, 0f, 1f);
        if (!assist) return (brake > .1f ? 0f : lever, brake > .1f ? Clamp(ahead * SpeedGain, -hull.RetroMs2, hull.RetroMs2) * brake : 0f);
        float missing = lever * hull.TopMs * (1f - brake) - ahead;
        return missing >= 0f && lever > 0f
            ? (Clamp(missing * SpeedGain * kg / hull.MainN, 0f, 1f), 0f)
            : (0f, Clamp(-missing * SpeedGain, -hull.RetroMs2, hull.RetroMs2)); // at rest the jets also stop a drift backwards
    }

    /// <summary>Weight on the wheels until the pilot pulls at speed or orders a lift-off; in flight until the wheels carry it again.</summary>
    public static SpacePhase Next(SpacePhase now, in SpaceHull hull, bool wheelsDown, bool legsOut, float speed, float climb, float pull, bool liftOff) => now switch
    {
        SpacePhase.Rest when liftOff || (!wheelsDown && !legsOut) || (speed > hull.LiftMs && (pull > .1f || !wheelsDown)) => SpacePhase.Flight,
        SpacePhase.Flight when wheelsDown && legsOut && climb < .5f && !liftOff && (pull < .3f || speed < hull.LiftMs) => SpacePhase.Rest,
        _ => now,
    };

    /// <summary>Climb rate wanted straight up or down while the ship is let down on its legs.</summary>
    public static float Settle(float height) => -Clamp(height * .25f, TouchMs, SettleMs);

    /// <summary>Brakes on, legs out and slow: the ship is let down where it stands.</summary>
    public static bool Settling(bool legsOut, float brake, float speed) => legsOut && brake > .4f && speed < SettleBelowMs;

    /// <summary>Speed left in the tanks, by the rocket equation.</summary>
    public static float DeltaV(float exhaustMs, float kg, float fuelKg) =>
        fuelKg <= 0f || kg <= fuelKg ? 0f : exhaustMs * (float)Math.Log(kg / (kg - fuelKg));
}
