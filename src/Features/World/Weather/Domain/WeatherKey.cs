using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal sealed class WeatherKey : IEquatable<WeatherKey>
    {
        public const byte None = 255;

        public const float DefaultSystemSpeed = 27f;

        public const int ClassCount = 7, StoryCount = WeatherStories.Count, SkyCount = 47;

        public const float EditorCloudAltitude = 1800f, OpeningBaseStep = 10f;

        private readonly uint tapeId;

        public WeatherKey(uint seed, float epoch, bool dynamic, byte missionClass = None, byte sets = 0,
            byte layoutSalt = 0, bool hasAnchor = false, float anchorX = 0f, float anchorZ = 0f,
            byte story = None, byte skyPin = None, float openingBase = 0f, float headingDeg = float.NaN,
            float offset = 0f, float systemSpeed = DefaultSystemSpeed, float setOriginSquall = 0f,
            float setOriginSupercell = 0f, float setOriginCell = 0f, byte climate = 0)
        {
            Seed = seed;
            Story = story;
            SkyPin = skyPin;
            LayoutSalt = layoutSalt;
            MissionClass = missionClass;
            OpeningBase = Math.Max(0f, Clean(openingBase));
            HeadingDeg = Scalar.IsFinite(headingDeg) ? Wrap(headingDeg) : SeededHeading(seed);
            Epoch = Clean(epoch);
            Offset = Clean(offset);
            SystemSpeed = Scalar.IsFinite(systemSpeed) ? Math.Max(0f, systemSpeed) : DefaultSystemSpeed;
            Dynamic = dynamic;
            Sets = (byte)(sets & Superstructures.AllSets);
            HasAnchor = hasAnchor && Scalar.IsFinite(anchorX) && Scalar.IsFinite(anchorZ);
            AnchorX = HasAnchor ? Clean(anchorX) : 0f;
            AnchorZ = HasAnchor ? Clean(anchorZ) : 0f;
            SetOriginSquall = Clean(setOriginSquall);
            SetOriginSupercell = Clean(setOriginSupercell);
            SetOriginCell = Clean(setOriginCell);
            tapeId = Deterministic.Hash((int)Deterministic.Hash((int)seed, story, skyPin, layoutSalt), missionClass,
                (int)Math.Round(OpeningBase / OpeningBaseStep, MidpointRounding.AwayFromZero), 0x5A9E);

            Climate = WeatherClimate.Clean(climate);
            if (Climate != 0) tapeId = Deterministic.Hash((int)tapeId, Climate, 0xC11A);
        }

        public uint Seed { get; }
        public byte Story { get; }
        public byte SkyPin { get; }
        public byte LayoutSalt { get; }
        public byte MissionClass { get; }
        public float OpeningBase { get; }

        public byte Climate { get; }

        public float HeadingDeg { get; }

        public float Epoch { get; }
        public float Offset { get; }
        public float SystemSpeed { get; }
        public bool Dynamic { get; }

        public byte Sets { get; }
        public bool HasAnchor { get; }
        public float AnchorX { get; }
        public float AnchorZ { get; }
        public float SetOriginSquall { get; }
        public float SetOriginSupercell { get; }
        public float SetOriginCell { get; }

        public uint TapeId => tapeId;

        public uint LayoutSeed => Deterministic.Hash((int)Seed, LayoutSalt, 0x4C41, 0x5EED);

        public float DownwindHeading => Wrap(HeadingDeg + 180f);

        public double OffsetAt(double t) => Dynamic ? Offset + (double)SystemSpeed * (t - Epoch) : Offset;

        public WeatherKey Rebased(float now, bool? dynamic = null, float? systemSpeed = null) =>
            Copy(epoch: now, offset: (float)OffsetAt(now), dynamic: dynamic, systemSpeed: systemSpeed);

        public WeatherKey AfterClockReset(double lastTime, float newTime) =>
            Copy(epoch: newTime, offset: (float)OffsetAt(lastTime));

        public bool SameTape(WeatherKey other) =>
            other != null && TapeId == other.TapeId && HeadingDeg == other.HeadingDeg;

        public WeatherKey WithSets(byte sets) => Copy(sets: sets);

        public WeatherKey WithOffset(float offset) => Copy(offset: offset);

        public WeatherKey WithStory(byte story) => new WeatherKey(Seed, Epoch, Dynamic, MissionClass, Sets, LayoutSalt, HasAnchor, AnchorX, AnchorZ, story, SkyPin, OpeningBase,
            HeadingDeg, Offset, SystemSpeed, SetOriginSquall, SetOriginSupercell, SetOriginCell, Climate);

        public WeatherKey With(byte story, byte skyPin, byte sets) =>
            new WeatherKey(Seed, Epoch, Dynamic, MissionClass, sets, LayoutSalt, HasAnchor, AnchorX, AnchorZ, story, skyPin, OpeningBase,
                HeadingDeg, Offset, SystemSpeed, SetOriginSquall, SetOriginSupercell, SetOriginCell, Climate);
        public WeatherKey WithLayoutSalt(byte salt) => Copy(salt: salt);
        public WeatherKey WithAnchor(float x, float z) => Copy(anchor: true, x: x, z: z);
        public WeatherKey WithoutAnchor() => Copy(anchor: false);

        public WeatherKey WithSkyPin(byte skyPin) => Copy(skyPin: skyPin);

        private WeatherKey Copy(byte? sets = null, byte? salt = null, bool? anchor = null,
            float? x = null, float? z = null, float? epoch = null, float? offset = null, bool? dynamic = null,
            float? systemSpeed = null, byte? skyPin = null) =>
            new WeatherKey(Seed, epoch ?? Epoch, dynamic ?? Dynamic, MissionClass, sets ?? Sets,
                salt ?? LayoutSalt, anchor ?? HasAnchor, x ?? AnchorX, z ?? AnchorZ, Story, skyPin ?? SkyPin, OpeningBase,
                HeadingDeg, offset ?? Offset, systemSpeed ?? SystemSpeed, SetOriginSquall, SetOriginSupercell, SetOriginCell, Climate);

        public static float SeededHeading(uint seed) => Wrap(WeatherMath.Hash01(seed, 41) * 360f + 180f);

        public static float HeadingFromWind(float windX, float windZ, float windSpeed, uint seed) =>
            Scalar.IsFinite(windX) && Scalar.IsFinite(windZ) && Scalar.IsFinite(windSpeed) && windSpeed > 0.5f
                ? Wrap(WeatherMath.VectorToHeading(windX, windZ) + 180f)
                : SeededHeading(seed);

        public static float QuantiseOpeningBase(float altitude)
        {
            if (!Scalar.IsFinite(altitude) || altitude <= 0f) return 0f;
            float quantised = (float)(Math.Round(altitude / OpeningBaseStep, MidpointRounding.AwayFromZero) * OpeningBaseStep);
            return quantised == EditorCloudAltitude ? 0f : quantised;
        }

        private static float Wrap(float degrees)
        {
            float h = WeatherMath.WrapHeading(degrees);
            return h >= 360f ? 0f : h;
        }

        private static float Clean(float value) => Scalar.IsFinite(value) ? value + 0f : 0f;

        public bool Equals(WeatherKey other)
        {
            if (other is null) return false;
            return Seed == other.Seed && Story == other.Story && SkyPin == other.SkyPin &&
                LayoutSalt == other.LayoutSalt && MissionClass == other.MissionClass &&
                OpeningBase == other.OpeningBase && HeadingDeg == other.HeadingDeg &&
                Epoch == other.Epoch && Offset == other.Offset && SystemSpeed == other.SystemSpeed &&
                Dynamic == other.Dynamic && Sets == other.Sets && HasAnchor == other.HasAnchor &&
                AnchorX == other.AnchorX && AnchorZ == other.AnchorZ && SetOriginSquall == other.SetOriginSquall &&
                SetOriginSupercell == other.SetOriginSupercell && SetOriginCell == other.SetOriginCell &&
                Climate == other.Climate;
        }

        public override bool Equals(object obj) => Equals(obj as WeatherKey);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (int)Seed;
                h = h * 31 + Story;
                h = h * 31 + SkyPin;
                h = h * 31 + LayoutSalt;
                h = h * 31 + MissionClass;
                h = h * 31 + OpeningBase.GetHashCode();
                h = h * 31 + HeadingDeg.GetHashCode();
                h = h * 31 + Epoch.GetHashCode();
                h = h * 31 + Offset.GetHashCode();
                h = h * 31 + SystemSpeed.GetHashCode();
                h = h * 31 + (Dynamic ? 1 : 0);
                h = h * 31 + Sets;
                h = h * 31 + (HasAnchor ? 1 : 0);
                h = h * 31 + AnchorX.GetHashCode();
                h = h * 31 + AnchorZ.GetHashCode();
                h = h * 31 + SetOriginSquall.GetHashCode();
                h = h * 31 + SetOriginSupercell.GetHashCode();
                h = h * 31 + SetOriginCell.GetHashCode();
                h = h * 31 + Climate;
                return h;
            }
        }
    }
}
