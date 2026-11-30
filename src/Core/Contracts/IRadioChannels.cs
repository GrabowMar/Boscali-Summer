using BoscaliSummer.Core.Chatter;

namespace BoscaliSummer.Core.Contracts
{
    // Index i is (int)ChatterChannel.
    internal interface IRadioChannels
    {
        int Count { get; }

        string Label(int i);

        bool Enabled(int i);

        void SetEnabled(int i, bool on);

        float Volume(int i);

        void SetVolume(int i, float v);

        float SecondsSinceAired(int i);

        ChatterDensity Density { get; set; }
    }
}
