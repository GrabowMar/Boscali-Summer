using BoscaliSummer.Core.Chatter;
using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IChatter
    {
        bool Raise(string evt, ChatterSpeaker speaker, string key = null, params (string Name, string Value)[] facts);

        bool Say(ChatterSpeaker speaker, string key, string text, ChatterPriority priority = ChatterPriority.Status);

        bool Ask(ChatterSpeaker speaker, string evt, string key, System.Action yes, System.Action no = null, params (string Name, string Value)[] facts);

        bool Scripted(in ChatterAired line);

        void EndScripted();

        ChatterSpeaker Station(ChatterNet net, string callsign);

        ChatterSpeaker NearTower(Vector3 at);

        void Chime();

        ChatterDirector Director { get; }

        float Now { get; }
    }
}
