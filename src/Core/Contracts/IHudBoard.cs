namespace BoscaliSummer.Core.Contracts
{
    internal interface IHudLine
    {
        void Set(HudTone tone, string text, string detail, float bar);

        void Release();
    }

    internal interface IHudBoard
    {
        IHudLine Acquire(string owner, string channel, string key);

        void Notice(string channel, HudTone tone, string text, string detail = null);

        bool TryGetScreenBox(out float left, out float top, out float right, out float bottom);

        bool ShowsWing { get; }
    }
}
