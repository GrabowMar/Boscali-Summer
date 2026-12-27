namespace BoscaliSummer.Core.State;

internal interface IAoaCapabilityPort
{
    bool Fitted { get; }
    bool OverrideEngaged { get; }
    bool OverrideLatched { get; }
    string KeyLabel { get; }
    bool TryRead(out AoaTelemetry telemetry);
    void ToggleOverride();
}

internal interface ISkylarkCapabilityPort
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

internal interface ISv78CapabilityPort
{
    bool Active { get; }
    int Mode { get; }
    string Phase { get; }
    bool DoorsOpen { get; }
    string DoorsBlock { get; }
    bool HoistDeployed { get; }
    string HoistBlock { get; }
    int EmconMode { get; }
    string EmconStatus { get; }
    bool QuietRotor { get; }
    bool TfrNoe { get; }
    void SetMode(int value);
    void ToggleDoors();
    void ToggleHoist();
    void SetEmcon(int value);
    void ToggleQuietRotor();
    void ToggleTfrNoe();
}

internal interface IRh68CapabilityPort
{
    bool Active { get; }
    int FlightMode { get; }
    string Phase { get; }
    int DriveMode { get; }
    string DriveStatus { get; }
    int EmconMode { get; }
    string EmconStatus { get; }
    bool AlphaBaysOpen { get; }
    bool TfrNoe { get; }
    bool CcaLink { get; }
    bool DeckFolded { get; }
    string DeckFoldBlock { get; }
    bool HatchOpen { get; }
    string HatchBlock { get; }
    void SetFlightMode(int value);
    void SetDriveMode(int value);
    void SetEmcon(int value);
    void ToggleAlphaBays();
    void ToggleTfrNoe();
    void ToggleCcaLink();
    void ToggleDeckFold();
    void ToggleHatch();
}

internal interface IKr37CapabilityPort
{
    bool Active { get; }
    bool WingFolded { get; }
    string WingFoldBlocked { get; }
    void ToggleWingFold();
    bool VerticalSelected { get; }
    bool VectoringBlocked { get; }
    void ToggleVectoring();
}

internal interface ICb43CapabilityPort
{
    bool Active { get; }
    int EngineMode { get; }
    string Regime { get; }
    string RcsText { get; }
    bool PreOpenBays { get; }
    bool RampHeld { get; }
    bool DircmOn { get; }
    string DircmStatus { get; }
    void SetEngineMode(int mode);
    void TogglePreOpenBays();
    void ToggleRampHold();
    void ToggleDircm();
}

internal interface IGrozaCapabilityPort
{
    bool TryRead(out GrozaControlStatus status);
    void CycleFireMode();
    void CycleRailMode();
    void ToggleRampHold();
    void ToggleCargoDropAll();
}

internal interface ICarrierBayCapabilityPort
{
    bool TryRead(out CarrierBayStatus status);
    void Request(CarrierBayAction action);
    int OpenDockSlots();
    bool CanDockAircraft(Aircraft fighter);
    bool DockAircraft(Aircraft fighter);
}

internal interface ITargetCyclePort
{
    bool Enabled { get; }
    void Toggle();
}

internal interface ISkywellHudPort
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
