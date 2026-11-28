using UnityEngine;

using BoscaliSummer.Modules.Wing.Domain;

#pragma warning disable IDE0051

namespace BoscaliSummer.Modules.Wing.Runtime
{
    internal sealed class BridgeState : MonoBehaviour
    {
        public static BridgeState Instance { get; private set; }

        public string Summary = "";
        public string Autopilot = "";
        public string[] Members = new string[FormationCatalog.MaxSlots];
        public double AiMsPerFrame;

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
