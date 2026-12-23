using System.Globalization;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Cockpit.Domain;

/// <summary>What one flight did: the speed it touched down at and what it earned on the way.</summary>
internal readonly struct Sortie
{
    public readonly float TouchMps, Score, Funds;
    public readonly int Kills;

    public Sortie(float touchMps, int kills, float score, float funds)
    {
        TouchMps = touchMps;
        Kills = kills;
        Score = score;
        Funds = funds;
    }
}

/// <summary>One flight, from leaving the ground to standing still on it again, for the line after a landing. Pure.</summary>
internal sealed class SortieLog
{
    private const float AirborneM = 20f, GroundM = 5f, StoppedMps = 2.5f; // the last two are the game's Aircraft.IsLanded
    // shortcut: like the game, a hover under 5 m counts as landed and a moving carrier's deck never does; use gear
    // contact and speed over the deck if pilots report either.
    private const float ShortestSeconds = 30f; // a hop is not a sortie

    private bool flying;
    private float since, touchMps, score0, funds0;
    private int kills0;

    public void Reset() => flying = false;

    /// <summary>Feed the pilot's own aircraft. True once per flight, when it has come to a stop.</summary>
    public bool Landed(float now, float heightM, float speedMps, int kills, float score, float funds, out Sortie sortie)
    {
        sortie = default;
        if (heightM > AirborneM)
        {
            if (!flying)
            {
                flying = true;
                since = now;
                kills0 = kills;
                score0 = score;
                funds0 = funds;
            }
            touchMps = -1f; // a touch-and-go counts from its last touch
            return false;
        }
        if (!flying || heightM >= GroundM) return false;
        if (touchMps < 0f) touchMps = speedMps;
        if (speedMps >= StoppedMps) return false;
        flying = false;
        if (now - since < ShortestSeconds) return false;
        sortie = new Sortie(touchMps, kills - kills0, score - score0, funds - funds0);
        return true;
    }

    /// <summary>"LANDED 252KM/H - 3 KILLS"</summary>
    public static string Title(in Sortie s, AvUnits units)
    {
        var speed = new char[24];
        int n = AvUnitTable.SpeedReading(speed, 0, s.TouchMps, units);
        string kills = s.Kills <= 0 ? "NO KILLS" : s.Kills == 1 ? "1 KILL" : s.Kills + " KILLS";
        return "LANDED " + new string(speed, 0, n).ToUpperInvariant() + " - " + kills;
    }

    /// <summary>"SCORE +12.4 · FUNDS +$4.2m"; the money arrives already written in the game's own way.</summary>
    public static string Detail(in Sortie s, string funds) =>
        "SCORE " + (s.Score < 0f ? "" : "+") + s.Score.ToString("0.#", CultureInfo.InvariantCulture) + " · FUNDS " + funds;
}
