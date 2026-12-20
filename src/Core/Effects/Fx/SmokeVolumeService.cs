using System.Collections.Generic;
using BoscaliSummer.Core.Effects.PostFx;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

internal sealed class SmokeVolumeService : MonoBehaviour, ISceneService, IClientEffect
{
    public string EffectId => "smoke-volume";

    private EffectsSettings settings;

    internal void Configure(EffectsSettings config) => settings = config;

    public void ResetForScene() => SmokeVolume.ResetForScene();

    public void ReleaseFx() => SmokeVolume.Release();

    public void DescribeFx(IDictionary<string, object> state) => SmokeVolume.Describe(state);

    private void Update()
    {
        bool enabled = settings != null && settings.PseudoVolumeSmoke.Value;
        float particleScale = FxBus.Scales.Particles;
        using (FxBus.Time(EffectId))
            SmokeVolume.Drive(enabled, particleScale, Time.time);
    }

    private void OnDestroy() => SmokeVolume.Release();
}
