using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Wing.Domain.Personnel
{
    internal enum LookLayer : byte { Body, Face, Hair, Suit, Scene, Accessory }

    internal static class PilotStudio
    {
        public static int Count(LookLayer layer)
        {
            switch (layer)
            {
                case LookLayer.Body: return 2;
                case LookLayer.Face: return PilotPortraitGenerator.FacesPerBody;
                case LookLayer.Hair: return PilotPortraitGenerator.HairCount;
                case LookLayer.Suit: return PilotPortraitGenerator.UniformCount;
                case LookLayer.Accessory: return PilotPortraitGenerator.AccessoryCount;
                default: return PilotPortraitGenerator.BackdropCount;
            }
        }

        public static int Value(PortraitSelection s, LookLayer layer)
        {
            switch (layer)
            {
                case LookLayer.Body: return (int)s.Body;
                case LookLayer.Face: return s.Face;
                case LookLayer.Hair: return s.Hair;
                case LookLayer.Suit: return s.Uniform;
                case LookLayer.Accessory: return s.Accessory;
                default: return s.Backdrop;
            }
        }

        public static PortraitSelection Step(PortraitSelection s, LookLayer layer, int dir)
        {
            int n = Count(layer), v = ((Value(s, layer) + dir) % n + n) % n;
            return PilotPortraitGenerator.Normalize(new PortraitSelection(
                layer == LookLayer.Body ? (PortraitBody)v : s.Body,
                layer == LookLayer.Face ? v : s.Face,
                layer == LookLayer.Hair ? v : s.Hair,
                layer == LookLayer.Suit ? v : s.Uniform,
                layer == LookLayer.Accessory ? v : s.Accessory,
                layer == LookLayer.Scene ? v : s.Backdrop));
        }

        public static PortraitSelection RandomLook(Func<int, int> next) =>
            new PortraitSelection((PortraitBody)next(2), next(Count(LookLayer.Face)), next(Count(LookLayer.Hair)), next(Count(LookLayer.Suit)), next(Count(LookLayer.Accessory)),
                next(Count(LookLayer.Scene)));

        public static PortraitSelection Frozen(string name, string callsign, PortraitSelection? chosen, int faction = -1) =>
            chosen.HasValue ? PilotPortraitGenerator.Normalize(chosen.Value) : PilotPortraitGenerator.Select(name + "|" + callsign, PortraitRole.Pilot, faction);

        public static CustomPilotRecord DraftOf(CustomPilotRecord r) => r?.Clone();

        public static bool Same(CustomPilotRecord a, CustomPilotRecord b)
        {
            if (a == null || b == null) return ReferenceEquals(a, b);
            return a.Callsign == b.Callsign && a.Name == b.Name && a.ResolvedDialogueTag == b.ResolvedDialogueTag && a.Persona == b.Persona
                && (a.Background ?? "") == (b.Background ?? "") && a.HasCustomPortrait == b.HasCustomPortrait
                && (!a.HasCustomPortrait || a.Selection == b.Selection);
        }

        public static string TagAfterRename(string oldCallsign, string newCallsign, string tag) =>
            string.IsNullOrWhiteSpace(tag) || string.Equals(tag.Trim(), oldCallsign, StringComparison.OrdinalIgnoreCase) ? newCallsign : tag;

        public static CustomPilotRecord Generate(Func<int, int> next, Func<string, bool> taken)
        {
            var persona = (ChatterPersona)next(ChatterPersonas.Count);
            string callsign = PilotText.Callsign(PilotIdentity.Callsign(next, c => taken != null && taken(PilotText.Callsign(c))));
            var r = new CustomPilotRecord
            {
                Callsign = callsign, Name = PilotText.Name(PilotIdentity.Name(next)), DialogueTag = callsign, Persona = persona,
                Background = PilotText.Bio(PilotIdentity.Background(next, persona)),
            };
            r.ApplySelection(RandomLook(next));
            return r;
        }
    }
}
