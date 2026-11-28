namespace BoscaliSummer.Core.Contracts
{
    internal interface IRadioRemote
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

        void StopAll();
    }
}
