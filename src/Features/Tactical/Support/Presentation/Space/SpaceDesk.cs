using System;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // What an armed map pick (right-click) is for. Esc disarms; only one at a time.
    internal enum SpacePick : byte { None, Station, Pad, Move, Aim, Rehome }

    // Shared state between the OPS SPACE tab (writer of selection and drafts), the space map layer
    // (reader; writes nothing but calls the Focus/Drop callbacks) and the downlink pop-up.
    // Positions are theatre uv (GeoSpace.U/V); the map layer projects them.
    internal sealed class SpaceDesk
    {
        public const int Slots = 9, Pads = 3;

        public bool Active;                 // OPS panel visible with the SPACE tab selected (CallsPanel writes it every tick)
        public int Slot = -1;               // selected own satellite slot 0..8, -1 none
        public int Hostile;                 // selected hostile track id, 0 none
        public int Pad = -1;                // selected own pad 0..2, -1 none

        public SpacePick Pick;              // armed map pick
        public string Banner = "";          // pick-mode banner shown along the map's top edge ("" = none)

        // Per-satellite aim (the card's AIM button arms one right-click that sets it).
        public readonly bool[] HasAim = new bool[Slots];
        public readonly float[] AimU = new float[Slots], AimV = new float[Slots];

        // MOVE ghost for the selected satellite: target ground-track crossing.
        public bool HasMove;
        public float MoveU, MoveV;

        // Launch wizard draft: drawn as a ghost insertion track + footprint from the chosen pad/station.
        public bool HasDraft;
        public BirdKind DraftKind;
        public SatelliteBus DraftBus;
        public int DraftPad = -1;           // -1 AUTO
        public bool HasStation;             // picked insertion crossing; survives other picks until AUTO or a queued launch
        public float StationU, StationV;

        public Action<int> FocusSlot;       // map icon click: select own satellite slot and open the SPACE tab
        public Action<int> FocusHostile;    // map icon click: select hostile track id and open the SPACE tab
        public Action<int> FocusPad;        // map pad click: select own pad and open the SPACE tab
        public Action<int, int> RehomeDrop; // link line dragged from satellite slot onto own pad: (slot, pad)
        public Action<SupportActionId> FireAbility;
        public Action<int> OpenPip;
        public Action<int> UpgradePad;
        public Action<int> OpenLaunchFromPad;
        public Action<int> InterceptTrack;

        public void Reset()
        {
            Active = false; Slot = -1; Hostile = 0; Pad = -1;
            Pick = SpacePick.None; Banner = "";
            Array.Clear(HasAim, 0, Slots);
            HasMove = HasDraft = HasStation = false; DraftPad = -1;
        }
    }
}
