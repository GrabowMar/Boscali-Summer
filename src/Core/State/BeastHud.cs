using UnityEngine;

namespace BoscaliSummer.Core.State;

/// <summary>What a beast that the local player drives shows on the unit control HUD: Mission fills it every frame, Wing draws it.</summary>
internal sealed class BeastHud
{
    public struct Attack
    {
        public string Key, Name;
        /// <summary>Seconds until it can be used again.</summary>
        public int Wait;
        public bool Lost, Active;
    }

    public string Name, Pace, HeatNote, Hint;
    public GlobalPosition Position;
    public FactionHQ Side;
    public float SpeedMps, HeadingDeg, CameraYawDeg, Heat01, Core01, AimRange;
    public bool Cold, Molten, CoreOpen;
    public Attack[] Attacks;
    public string[] Plates;
    public bool[] Broken;
    public Unit Target;
    /// <summary>Where a leap would come down.</summary>
    public Vector3? Landing;
}
