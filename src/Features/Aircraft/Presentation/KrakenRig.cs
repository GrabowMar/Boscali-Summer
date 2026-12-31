using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Opens a Kraken on each player's machine: only its small leftover charge remains, the shroud panels break away in a puff
/// of gas, the darts leave the bay, and the player who fired gets a HUD notice.
/// </summary>
internal sealed class KrakenRig : MonoBehaviour, ICarrierOpening
{
    private const string Channel = "vg.kraken";
    private const float DebrisLife = 8f;
    private static readonly string[] Panels = { "ShroudA", "ShroudB", "ShroudC", "ShroudD" };
    private bool open;

    public void Open()
    {
        if (open || !TryGetComponent(out Missile carrier)) return;
        open = true;
        // Every machine works out the blast from its own copy, so the smaller charge has to be set on all of them.
        carrier.blastYield = KrakenProfile.LeftoverBlastYield;
        if (HudBus.Bound && GameManager.GetLocalAircraft(out Aircraft me) && me != null && carrier.owner == me)
        {
            VanguardHudFeeds.DeclareChannel(Channel, "KRAKEN");
            HudBus.Notice(Channel, HudTone.Info, "KRAKEN SPLIT", "8 DARTS");
        }
        if (GameManager.IsHeadless || Datum.origin == null) return;

        Vector3 velocity = carrier.rb != null ? carrier.rb.linearVelocity : transform.forward * carrier.speed;
        foreach (string name in Panels) Throw(StoreArt.Joint(transform, name), velocity);
        Puff(velocity);
        AudioClip clip = SfxClips.Get("flare-burst-pop");
        if (clip != null) AudioSource.PlayClipAtPoint(clip, transform.position, 0.8f);
        Invoke(nameof(EmptyBay), KrakenProfile.OpenSeconds);
    }

    private void EmptyBay()
    {
        Transform darts = StoreArt.Joint(transform, "Darts");
        if (darts != null) darts.gameObject.SetActive(false);
    }

    private void Throw(Transform panel, Vector3 velocity)
    {
        if (panel == null) return;
        Vector3 forward = transform.forward;
        Vector3 outward = Vector3.ProjectOnPlane(panel.position - transform.position, forward).normalized;
        VfxBuild.DetachDebris(panel, 6f, 0.6f, 0.4f, velocity * 0.95f + outward * 14f, Vector3.Cross(forward, outward) * 9f, DebrisLife);
        // The missile is drawn between two physics steps; without this the panels would appear metres ahead of it.
        panel.GetComponent<Rigidbody>().interpolation = RigidbodyInterpolation.Interpolate;
    }

    private void Puff(Vector3 velocity)
    {
        Material smoke = SmokeFx.Puff;
        if (smoke == null) return;
        ParticleSystem puff = VfxBuild.CreateParticles("KrakenPuff", Datum.origin, smoke, 24,
            ParticleSystemSimulationSpace.Custom, loop: false, playOnAwake: false, gravity: 0f, emissionEnabled: true,
            shapeEnabled: true, culling: ParticleSystemCullingMode.AlwaysSimulate, minParticleSize: 0f);
        // Half a physics step back: on average the missile is drawn that far behind its position.
        puff.transform.SetPositionAndRotation(transform.position - velocity * (0.5f * Time.fixedDeltaTime), transform.rotation);
        ParticleSystem.MainModule main = puff.main;
        main.customSimulationSpace = Datum.origin;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 16f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.2f, 2.6f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.62f, 0.62f, 0.60f, 0.55f), new Color(0.42f, 0.42f, 0.41f, 0.45f));
        ParticleSystem.EmissionModule emission = puff.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)20) });
        ParticleSystem.ShapeModule shape = puff.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.4f;
        // The gas leaves with the missile's speed and the air stops it, so it hangs back as the darts run ahead.
        var slowing = new AnimationCurve(new Keyframe(0f, 0.95f), new Keyframe(0.25f, 0.3f), new Keyframe(1f, 0.05f));
        ParticleSystem.VelocityOverLifetimeModule drift = puff.velocityOverLifetime;
        drift.enabled = true;
        drift.space = ParticleSystemSimulationSpace.World;
        drift.x = new ParticleSystem.MinMaxCurve(velocity.x, slowing);
        drift.y = new ParticleSystem.MinMaxCurve(velocity.y, slowing);
        drift.z = new ParticleSystem.MinMaxCurve(velocity.z, slowing);
        VeilCloudFx.ConfigureSmokeCurves(puff, 0.5f, 1.8f, peakAlpha: 0.8f);
        puff.gameObject.SetActive(true);
        puff.Play();
        Destroy(puff.gameObject, 2.5f);
    }
}
