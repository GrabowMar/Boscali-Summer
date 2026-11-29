using System;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    internal enum SpacePick : byte { None, LaunchStation, Pad, Relocate, Aim }

    // Shared state between the OPS SPACE tab, the space map layer and the downlink pop-up.
    // Positions are theatre uv (GeoSpace.U/V); the map layer projects them.
    internal sealed class SpaceDesk
    {
        public bool Active;                 // OPS panel visible with the SPACE tab selected (CallsPanel writes it every tick)
        public int Bird = -1;               // selected own bird kind 0..2, -1 none
        public int Hostile;                 // selected hostile track id, 0 none

        public SpacePick Pick;              // what an armed map pick is for
        public bool HasPreview;             // relocate target / launch crossing to preview on the map
        public float PreviewU, PreviewV;
        public bool HasAim;                 // pass grid ring
        public float AimU, AimV;
        public bool HasLaunch;              // chosen launch crossing; survives other picks until AUTO or a queued launch
        public float LaunchU, LaunchV;

        public Action<int> FocusBird;       // map icon click: select own bird and open the SPACE tab
        public Action<int> FocusHostile;    // map icon click: select hostile track and open the SPACE tab

        public void Reset()
        {
            Active = false; Bird = -1; Hostile = 0;
            Pick = SpacePick.None; HasPreview = HasAim = HasLaunch = false;
        }
    }
}
