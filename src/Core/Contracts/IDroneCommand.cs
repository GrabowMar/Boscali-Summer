using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal enum DroneTacticalOrder : byte { TargetedAssault, DispersedAssault, GroundStrike, Cover, RadarDecoy }

    internal interface IDroneCommand
    {
        bool Striking { get; }
        bool CanStrike { get; }
        int Ready { get; }
        void Strike();
        void Screen();
        bool RamMode { get; }
        void ToggleRamMode();
        bool HasTacticalDrones { get; }
        string TacticalOrderBlock(DroneTacticalOrder order);
        void IssueTacticalOrder(DroneTacticalOrder order);

        int Linkable { get; }
        int LinkedIndex { get; }
        Unit Track(int index);
        string Name(int index);
        string State(int index);
        void Link(int index);

        bool Owns(int index);
        bool IsShared(int index);
        bool CanPilot(int index);
        string PilotBlock(int index);
        bool Piloting { get; }
        void ToggleShare(int index);
        void Pilot(int index);
        void StopPiloting();

        string PilotWeapon { get; }
        string PilotTarget { get; }
        bool PilotCanSwitchWeapon { get; }
        bool PilotCanTarget { get; }
        bool PilotChase { get; }
        void PilotSwitchWeapon();
        void PilotNextTarget();
        void PilotSwitchView();

        bool FeedShown { get; }
        string LookWord { get; }
        string ZoomWord { get; }
        void ToggleFeed();
        void ToggleLook();
        void CycleZoom();
        Texture WantFeed();
    }
}
