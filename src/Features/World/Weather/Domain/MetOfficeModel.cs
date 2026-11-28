using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal enum MetFrontKind : byte { Warm, Cold, Occluded, Squall }

    internal struct MetLayer
    {
        public bool Present;
        public string Label;
        public float BaseMetres, Cover;
    }

    internal sealed class MetFront
    {
        public const int MaxPoints = 32;
        public MetFrontKind Kind;
        public int Count;
        public readonly float[] X = new float[MaxPoints], Z = new float[MaxPoints];
    }

    internal struct MetBlock { public float FromKm, ToKm; public WeatherRegimeType Class; public string Code, Name; }

    internal struct MetMark { public float AtKm; public MetFrontKind Kind; public string Label; }

    internal sealed class MetOfficeModel
    {
        public const int MaxFronts = 4, MaxBlocks = 12, MaxMarks = 6, LayerCount = 3;

        public bool Host, Captured, HasCamera;

        public WeatherRegimeType Class;
        public float Cover;

        public int SkyNumber;
        public string SkyName = "", Metar = "";

        public readonly MetLayer[] Layers = new MetLayer[LayerCount];

        public int PinnedSky = -1;

        public bool Forced;

        public float WindMps;
        public int WindFromDeg;
        public int FrontCount;
        public readonly MetFront[] Fronts = NewFronts();
        public float CamX, CamZ;

        public string StoryName = "", SkyRole = "";
        public int BlockCount, MarkCount;
        public readonly MetBlock[] Blocks = new MetBlock[MaxBlocks];
        public readonly MetMark[] Marks = new MetMark[MaxMarks];

        public int LayoutSalt;
        public float MissionSeconds;

        private static MetFront[] NewFronts()
        {
            var fronts = new MetFront[MaxFronts];
            for (int i = 0; i < fronts.Length; i++) fronts[i] = new MetFront();
            return fronts;
        }

        public void Reset()
        {
            Host = Captured = HasCamera = false;
            Class = WeatherRegimeType.Clear; Cover = 0f; SkyNumber = 0; SkyName = Metar = ""; PinnedSky = -1; Forced = false;
            Array.Clear(Layers, 0, Layers.Length);
            WindMps = 0f; WindFromDeg = 0; FrontCount = 0; CamX = CamZ = 0f;
            StoryName = SkyRole = ""; BlockCount = MarkCount = 0;
            LayoutSalt = 0; MissionSeconds = 0f;
        }

        private static float Fin(float v) => Scalar.IsFinite(v) ? v : 0f;
        private static float Unit(float v) => Scalar.IsFinite(v) ? Scalar.Clamp01(v) : 0f;

        public void Sanitize()
        {
            Cover = Unit(Cover); WindMps = Fin(WindMps); MissionSeconds = Fin(MissionSeconds); CamX = Fin(CamX); CamZ = Fin(CamZ);
            for (int i = 0; i < Layers.Length; i++) { Layers[i].Cover = Unit(Layers[i].Cover); Layers[i].BaseMetres = Fin(Layers[i].BaseMetres); }
            for (int i = 0; i < Blocks.Length; i++) { Blocks[i].FromKm = Fin(Blocks[i].FromKm); Blocks[i].ToKm = Fin(Blocks[i].ToKm); }
            for (int i = 0; i < Marks.Length; i++) Marks[i].AtKm = Fin(Marks[i].AtKm);
            for (int i = 0; i < Fronts.Length; i++)
                for (int p = 0; p < MetFront.MaxPoints; p++) { Fronts[i].X[p] = Fin(Fronts[i].X[p]); Fronts[i].Z[p] = Fin(Fronts[i].Z[p]); }
        }
    }

    internal interface IWeatherChartSource
    {
        void Fill(MetOfficeModel into);
    }

    internal interface IMetOfficeCommands
    {
        bool PinSky(int sky);
        bool Reroll();
    }
}
