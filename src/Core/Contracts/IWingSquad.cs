using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal struct CustomPilotView
    {
        public string Name;
        public string Callsign;
        public string DialogueTag;
        public string Background;
        public int Persona;
        public int Xp;
        public int Kills;
        public int Sorties;
        public bool HasPortrait;
        public int Body;
        public int Face;
        public int Hair;
        public int Uniform;
        public int Accessory;
        public int Backdrop;

        public Sprite File;
    }

    internal interface IWingSquad
    {
        bool TryCreatePilot(int seed, out string name, out string callsign,
            out string background, out int persona);

        Sprite PersonnelPortrait(string name, string callsign, PortraitRole role, int faction = -1);

        Aircraft[] SpawnWingAt(Aircraft target, FactionHQ enemyHq, int seed, int tier,
            int count, string callsign, float ingressX, float ingressZ);

        bool SetWingTarget(Aircraft[] wing, Aircraft target);

        void ReleaseWing(Aircraft[] wing, bool destroy);

        void Chatter(string callsign, string context, string message);

        int SurvivorStatus(PersistentID aircraftId);

        bool RecoverSurvivor(PersistentID aircraftId);

        int AbilityMask(Aircraft aircraft);

        Sprite PortraitForSelection(int body, int face, int hair, int uniform,
            int accessory, int backdrop, bool preview = false);
        bool TryGetCustomPilot(string callsign, out CustomPilotView record);

        string[] SavedPilotCallsigns();

        void BuildSquadron(int page, BoscaliSummer.Ui.Fui.AvFlow flow, BoscaliSummer.Ui.Fui.AvConsole console);

        string SquadronLine { get; }
    }
}
