using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class AlexScreen : MonoBehaviour
    {
        private const string Channel = "vg.alex";
        private readonly List<Missile> inbound = new List<Missile>();
        private Missile cartridge;
        private IRSource heat;
        private Light light;
        private IHudLine line;
        private float nextScan;

        internal static void Attach(Missile missile)
        {
            if (missile.definition.jsonKey != VanguardKeys.AleX || missile.GetComponent<AlexScreen>() != null) return;
            var screen = missile.gameObject.AddComponent<AlexScreen>();
            screen.cartridge = missile;
            screen.heat = new IRSource(missile.transform, 1f, flare: true);
            Transform oldVisual = missile.transform.Find("VanguardVisual");
            if (oldVisual != null) oldVisual.gameObject.SetActive(false);
            missile.SetTangible(false);
            missile.SetThrottle(0f);
            if (!GameManager.IsHeadless) screen.light = AlexFlareVisuals.Ignite(missile.transform);
        }

        private void FixedUpdate()
        {
            if (cartridge == null || cartridge.disabled || !cartridge.IsServer) return;
            float age = cartridge.timeSinceSpawn;
            if (age >= AlexScreenProfile.Lifetime)
            {
                VanguardFlight.RemoveQuietly(cartridge);
                return;
            }
            if (cartridge.rb != null)
            {
                var settle = new Vector3(0f, cartridge.radarAlt < 1f ? 3f : -7f, 0f);
                cartridge.rb.velocity = Vector3.Lerp(cartridge.rb.velocity, settle, 1f - Mathf.Exp(-Time.fixedDeltaTime * 2.8f));
                cartridge.rb.angularVelocity = Vector3.zero;
            }
            if (age < nextScan) return;
            nextScan = age + AlexScreenProfile.EffectInterval;
            Screen(age);
        }

        private void Screen(float age)
        {
            Unit carrier = cartridge.owner;
            if (carrier == null || carrier.disabled || cartridge.NetworkHQ == null) return;
            ThreatScan.Inbound(carrier, inbound);
            foreach (Missile threat in inbound)
            {
                if (threat.NetworkHQ == null || threat.NetworkHQ == cartridge.NetworkHQ) continue;
                float distance = FastMath.Distance(threat.GlobalPosition(), cartridge.GlobalPosition());
                string seeker = threat.GetSeekerType();
                if (!AlexScreenProfile.Covers(seeker, distance, age) ||
                    Physics.Linecast(threat.transform.position, cartridge.transform.position, PhysicsLayers.StaticsMask)) continue;
                if (seeker == "IR" && threat.TryGetComponent(out IRSeeker ir))
                {
                    ir.LoseLock();
                    ir.targetUnit = null;
                    ir.IRTarget = heat;
                }
                else if (SeductionRule.IsRadarSeeker(seeker)) SeekerCapture.Blind(threat, cartridge);
            }
        }

        private void Update()
        {
            if (cartridge == null || cartridge.disabled)
            {
                if (light != null) light.gameObject.SetActive(false);
                DropLine();
                enabled = false;
                return;
            }
            float left = Mathf.Max(0f, AlexScreenProfile.Lifetime - cartridge.timeSinceSpawn);
            if (light != null)
            {
                light.intensity = 4f * Mathf.Clamp01(left);
                bool burning = left > 0f;
                if (light.gameObject.activeSelf != burning) light.gameObject.SetActive(burning);
            }
            if (left <= 0f || !GameManager.GetLocalAircraft(out Aircraft local) || local == null || cartridge.owner != local)
            {
                DropLine();
                return;
            }
            if (line == null)
            {
                if (!ModuleServices.TryGet(out IHudBoard board)) return;
                VanguardHudFeeds.DeclareChannel(Channel, "ALE-X");
                line = VanguardHudFeeds.Acquire(board, Channel, Channel, cartridge.persistentID.Id.ToString());
            }
            line?.Set(HudTone.Info, "SCREEN ACTIVE", Mathf.CeilToInt(left) + " s LEFT", left / AlexScreenProfile.Lifetime);
        }

        private void OnDisable() => DropLine();

        private void DropLine()
        {
            line?.Release();
            line = null;
        }
    }
}
