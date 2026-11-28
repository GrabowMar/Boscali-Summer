using Mirage;
using BoscaliSummer.Features.Weather.Domain;

namespace BoscaliSummer.Features.Weather.Networking
{
    [NetworkMessage]
    internal struct WeatherSyncMessage
    {
        public byte Protocol;
        public float TargetConditions;
        public float TargetCloudHeight;
        public float TargetWindX;
        public float TargetWindZ;
        public float TargetTurbulence;

        public uint MissionTimeSeconds;
        public float ForcedRain;
        public uint FieldSeed;

        public byte FieldStory;

        public byte FieldSkyPin;

        public byte FieldSalt;

        public byte FieldMissionClass;
        public float FieldOpeningBase;

        public float FieldHeading;
        public float FieldEpoch;
        public float FieldOffset;
        public float FieldSystemSpeed;
        public bool FieldDynamic;
        public bool FieldManual;

        public byte FieldSets;

        public bool FieldHasAnchor;
        public float FieldAnchorX;
        public float FieldAnchorZ;
        public float FieldSetOriginSquall;
        public float FieldSetOriginSupercell;
        public float FieldSetOriginCell;

        public byte FieldClimate;
    }

    internal static class WeatherSyncKey
    {
        public static WeatherKeyWire.Fields Read(in WeatherSyncMessage m) => new WeatherKeyWire.Fields
        {
            Seed = m.FieldSeed, Story = m.FieldStory, SkyPin = m.FieldSkyPin, LayoutSalt = m.FieldSalt,
            MissionClass = m.FieldMissionClass, OpeningBase = m.FieldOpeningBase, HeadingDeg = m.FieldHeading,
            Epoch = m.FieldEpoch, Offset = m.FieldOffset, SystemSpeed = m.FieldSystemSpeed, Dynamic = m.FieldDynamic,
            Sets = m.FieldSets, HasAnchor = m.FieldHasAnchor, AnchorX = m.FieldAnchorX, AnchorZ = m.FieldAnchorZ,
            SetOriginSquall = m.FieldSetOriginSquall, SetOriginSupercell = m.FieldSetOriginSupercell,
            SetOriginCell = m.FieldSetOriginCell, Climate = m.FieldClimate,
        };

        public static void Write(ref WeatherSyncMessage m, in WeatherKeyWire.Fields f)
        {
            m.FieldSeed = f.Seed;
            m.FieldStory = f.Story;
            m.FieldSkyPin = f.SkyPin;
            m.FieldSalt = f.LayoutSalt;
            m.FieldMissionClass = f.MissionClass;
            m.FieldOpeningBase = f.OpeningBase;
            m.FieldHeading = f.HeadingDeg;
            m.FieldEpoch = f.Epoch;
            m.FieldOffset = f.Offset;
            m.FieldSystemSpeed = f.SystemSpeed;
            m.FieldDynamic = f.Dynamic;
            m.FieldSets = f.Sets;
            m.FieldHasAnchor = f.HasAnchor;
            m.FieldAnchorX = f.AnchorX;
            m.FieldAnchorZ = f.AnchorZ;
            m.FieldSetOriginSquall = f.SetOriginSquall;
            m.FieldSetOriginSupercell = f.SetOriginSupercell;
            m.FieldSetOriginCell = f.SetOriginCell;
            m.FieldClimate = f.Climate;
        }
    }
}
