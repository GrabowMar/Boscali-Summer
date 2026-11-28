using BoscaliSummer.Core.Lifecycle;
using UnityEngine;

namespace BoscaliSummer.Modules.Command.Presentation.MapUi
{
    internal sealed class FactionResourceRecorder : MonoBehaviour, ISceneService
    {
        private void Update() => FactionResourceHistoryStore.Sample();

        public void ResetForScene() => FactionResourceHistoryStore.Clear();

        private void OnDestroy() => FactionResourceHistoryStore.Clear();
    }
}
