using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>Reads the kaiju for the unit control HUD, which draws it like any ground unit.</summary>
internal sealed class KaijuHud
{
    private const float Refresh = 0.1f;

    private static readonly (KaijuMove move, string key)[] Moves =
    {
        (KaijuMove.Claw, "LMB"), (KaijuMove.Jaws, "F"), (KaijuMove.Lance, "RMB"), (KaijuMove.Barrage, "Q"),
        (KaijuMove.Pounce, "SPC"), (KaijuMove.Roar, "R"), (KaijuMove.Burrow, "X"),
    };

    private readonly BeastHud data = new BeastHud
    {
        Name = "KAIJU",
        Hint = "WASD  WALK      SHIFT  GALLOP      HOLD SPC  AIM LEAP      ESC  LEAVE",
        Attacks = new BeastHud.Attack[Moves.Length],
        Plates = new string[(int)KaijuZone.Core],
        Broken = new bool[(int)KaijuZone.Core],
    };
    private float nextRefresh;

    public void Hide()
    {
        UnitControlState.ShowBeast(null);
        data.Target = null;
        nextRefresh = 0f;
    }

    public void Update(KaijuBody body, KaijuCamera view, FactionHQ side)
    {
        Vector3 aim = view.AimPoint.ToLocalPosition();
        data.Position = body.Position;
        data.Side = side;
        data.SpeedMps = body.Speed;
        data.HeadingDeg = body.Yaw;
        data.CameraYawDeg = view.Yaw;
        data.AimRange = view.AimHit ? Vector3.Distance(body.Chest, aim) : 0f;
        data.Landing = body.Move == KaijuMove.Pounce && body.Stage == KaijuStage.Windup ? Landing(body, aim) : (Vector3?)null;
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + Refresh;
            Read(body, view, aim, side);
        }
        UnitControlState.ShowBeast(data);
    }

    private void Read(KaijuBody body, KaijuCamera view, Vector3 aim, FactionHQ side)
    {
        data.Target = KaijuBrain.Lock(body, aim, side);
        KaijuBand band = KaijuBeast.BandOf(body.Heat);
        data.Heat01 = body.Heat / 100f;
        data.Cold = band == KaijuBand.Cold;
        data.Molten = band == KaijuBand.Molten;
        data.HeatNote = body.Move == KaijuMove.Vent ? "CHOKING" : data.Cold ? "COLD: SLOW, HARD SHELL" : data.Molten ? "MOLTEN: STRONG, SOFT CORE" : "HOT";
        data.Core01 = body.Health(KaijuZone.Core);
        data.CoreOpen = KaijuBeast.Taken(KaijuZone.Core, body.Heat, body.Broken) > 0f;
        data.Pace = body.Move == KaijuMove.Burrow ? "BURROW" : body.Speed < 1f ? "STAND" : KaijuGait.Gallops(body.Speed, false) ? "GALLOP" : "WALK";

        for (int i = 0; i < Moves.Length; i++)
        {
            KaijuMove move = Moves[i].move;
            if (move == KaijuMove.Claw && KaijuDrive.TailBehind(body, view)) move = KaijuMove.Tail;
            byte wait = (byte)(body.Waits >> (((int)move - 1) * 8));
            data.Attacks[i] = new BeastHud.Attack
            {
                Key = Moves[i].key,
                Name = move == KaijuMove.Claw && body.Held > 0 ? "THROW" : move == KaijuMove.Jaws && body.Held > 0 ? "EAT"
                    : move == KaijuMove.Burrow && body.Move == KaijuMove.Burrow ? "ERUPT" : move.ToString(),
                Lost = wait == 255,
                Wait = Mathf.CeilToInt(wait / 4f),
                Active = body.Move == move,
            };
        }
        for (int i = 0; i < data.Broken.Length; i++)
        {
            data.Plates[i] = KaijuRig.Zones[i].Name;
            data.Broken[i] = !body.Alive((KaijuZone)i);
        }
    }

    private static Vector3 Landing(KaijuBody body, Vector3 aim)
    {
        Vector3 from = body.Position.ToLocalPosition() + body.transform.forward * 45f, flat = aim - from;
        flat.y = 0f;
        Vector3 to = from + Vector3.ClampMagnitude(flat, KaijuBeast.Of(KaijuMove.Pounce).Reach);
        to.y = KaijuMotion.Floor(to, body.Owns);
        return to;
    }
}
