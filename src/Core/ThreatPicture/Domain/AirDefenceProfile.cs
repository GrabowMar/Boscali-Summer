using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Core.ThreatPicture.Domain
{
    internal readonly struct StationSample
    {
        public readonly float AntiAir;
        public readonly float MaxRange;
        public readonly float MinAltitude;
        public readonly float MaxAltitude;
        public readonly float MinIr;
        public readonly float MinRadar;
        public readonly bool Gun;
        public readonly bool Jammer;

        public StationSample(float antiAir, float maxRange, float minAltitude, float maxAltitude,
            float minIr, float minRadar, bool gun, bool jammer)
        {
            AntiAir = antiAir;
            MaxRange = maxRange;
            MinAltitude = minAltitude;
            MaxAltitude = maxAltitude;
            MinIr = minIr;
            MinRadar = minRadar;
            Gun = gun;
            Jammer = jammer;
        }
    }

    internal readonly struct AirDefenceProfile
    {
        public const float MinimumAntiAir = 0.55f;

        public const float MinimumCeiling = 50f;

        public readonly bool HasBand;
        public readonly float MaxRange;
        public readonly float MinAltitude;
        public readonly float MaxAltitude;
        public readonly AirDefenceKind Kind;

        public readonly bool RadarEmitter;

        public readonly bool AntiRadiation;

        private AirDefenceProfile(bool hasBand, float maxRange, float minAltitude, float maxAltitude,
            AirDefenceKind kind, bool radarEmitter, bool antiRadiation)
        {
            HasBand = hasBand;
            MaxRange = maxRange;
            MinAltitude = minAltitude;
            MaxAltitude = maxAltitude;
            Kind = kind;
            RadarEmitter = radarEmitter;
            AntiRadiation = antiRadiation;
        }

        public bool IsAirDefence => HasBand || RadarEmitter;

        public static AirDefenceProfile Build(StationSample[] stations, int count, bool radarEmitter)
        {
            bool hasBand = false;
            bool antiRadiation = false;
            float range = 0f, minAltitude = 0f, maxAltitude = 0f;
            AirDefenceKind kind = AirDefenceKind.Unknown;
            int n = stations == null || count <= 0 ? 0 : count < stations.Length ? count : stations.Length;
            for (int i = 0; i < n; i++)
            {
                StationSample station = stations[i];

                if (station.MinRadar > 0f && !station.Jammer) antiRadiation = true;
                if (!(station.AntiAir >= MinimumAntiAir) || !(station.MaxAltitude > MinimumCeiling) ||
                    !(station.MaxRange > 0f))
                    continue;
                AirDefenceKind stationKind = station.Gun ? AirDefenceKind.Gun
                    : station.MinIr > 0f ? AirDefenceKind.IrSam : AirDefenceKind.RadarSam;
                if (hasBand)
                {
                    int rank = Rank(stationKind), best = Rank(kind);
                    if (rank > best || (rank == best && !(station.MaxRange > range))) continue;
                }
                hasBand = true;
                range = station.MaxRange;
                minAltitude = station.MinAltitude > 0f ? station.MinAltitude : 0f;
                maxAltitude = station.MaxAltitude;
                kind = stationKind;
            }
            if (!hasBand) kind = radarEmitter ? AirDefenceKind.Sensor : AirDefenceKind.Unknown;
            return new AirDefenceProfile(hasBand, range, minAltitude, maxAltitude, kind, radarEmitter, antiRadiation);
        }

        public static int Rank(AirDefenceKind kind)
        {
            switch (kind)
            {
                case AirDefenceKind.RadarSam: return 0;
                case AirDefenceKind.Unknown: return 1;
                case AirDefenceKind.IrSam: return 2;
                case AirDefenceKind.Gun: return 3;
                default: return 4;
            }
        }
    }
}
