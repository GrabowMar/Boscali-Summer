namespace BoscaliSummer.Features.Radio.Domain;

// Rules of Heat Radio: which of a track's five synced loops plays at a given heat, and when it may change.
internal static class HeatMusic
{
    public const int Levels = 5;
    private const float Release = 0.03f;
    private static readonly float[] Thresholds = { 0.05f, 0.25f, 0.50f, 0.75f, 1f };
    private static readonly string[] Names = { "CALM", "NOTICED", "TRACKED", "MARKED", "LOCKED", "HUNTED" };

    public static readonly Track[] Tracks =
    {
        new Track("spiked", "Spiked", 120, 16),
        new Track("notch", "Notch", 128, 16),
        new Track("gorilla", "Gorilla", 96, 12),
        new Track("merge", "Merge", 150, 16),
        new Track("pitbull", "Pitbull", 160, 16),
    };

    public static string Name(int level) => Names[level];

    // 0 = silent, 5 = hunted. Heat drops back to zero once the aces launch, so the hunt itself holds the top level.
    public static int LevelFor(float heat, bool hunted, int current)
    {
        if (hunted) return Levels;
        int level = 0;
        while (level < Levels && heat >= Thresholds[level] - (level < current ? Release : 0f)) level++;
        return level;
    }

    internal readonly struct Track
    {
        public readonly string Id, Title;
        private readonly int bpm, bars;

        public Track(string id, string title, int bpm, int bars)
        {
            Id = id;
            Title = title;
            this.bpm = bpm;
            this.bars = bars;
        }

        // Four beats to the bar.
        public int SamplesPerBar(int frequency) => frequency * 240 / bpm;

        // The bar the loop is in once `lead` samples have passed; the last bar's lead already counts as bar 0.
        public int BarAt(int samples, int lead, int frequency) => (samples + lead) / SamplesPerBar(frequency) % bars;
    }
}
