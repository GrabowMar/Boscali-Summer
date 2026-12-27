namespace BoscaliSummer.Core.State;

internal interface IRadioRemotePort
{
    bool DeckAvailable { get; }
    bool DeckPlaying { get; }
    string DeckTitle { get; }
    void DeckTogglePlayback();
    void DeckNext();
    void DeckPrevious();
    bool ReceiverAvailable { get; }
    bool ReceiverOn { get; }
    string ReceiverStation { get; }
    void ReceiverToggle();
    void ReceiverSeek(int direction);
}

internal interface IRadioExtendedPort
{
    bool MilitaryChatterOn { get; }
    void ToggleMilitaryChatter();
    int StationCount { get; }
}
