namespace BoscaliSummer.Core.Contracts
{
    internal interface ISkylarkControl
    {
        bool Active { get; }

        int Drive { get; }

        int Vector { get; }

        string Battery { get; }

        void SetDrive(int mode);
        void SetVector(int mode);

        bool MastDeployed { get; }
        void ToggleMast();

        bool AutopilotOwnsFans { get; set; }
    }
}
