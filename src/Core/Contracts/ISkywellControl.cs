namespace BoscaliSummer.Core.Contracts
{
    internal interface ISkywellControl
    {
        bool Carried { get; }

        bool Deployed { get; }

        string Stock { get; }

        void Toggle();

        bool PitAvailable { get; }

        byte PitMode { get; }

        void SetPitMode(byte mode);

        int PitStationCount { get; }

        int PitStationAt(int slot);

        string PitStationLabel(int station);

        string PitStationStatus(int station);

        void PrioritiseStation(int station);
    }
}
