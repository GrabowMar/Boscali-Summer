using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    [DefaultExecutionOrder(1000)]
    internal sealed class HawcxVisuals : MonoBehaviour
    {
        private const string Owner = "vanguard.hawcx";
        private const string Channel = "vg.hawcx";
        private const string InternalPairMount = VanguardKeys.HawcX + "_BallisticMissile1_internalx2";
        private const float InternalPairHalfSpacing = 0.475f;
        private const float BoosterLife = 20f;
        private const float FlapSlewDegPerSec = 25f;
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly Color Hot = new Color(1f, 0.42f, 0.12f) * 6f;
        private static readonly string[] SkipText = { "PLASMA", "SKIP 1", "SKIP 2", "SKIP 3" };
        private static readonly string RetaskReach = "WITHIN " + (GlideProfile.NudgeReach / 1000f).ToString("0") + " km";

        private Missile missile;
        private Transform booster, flapL, flapR;
        private Quaternion flapLRest, flapRRest;
        private Vector3 flapLAxis, flapRAxis;
        private Renderer[] sheath = System.Array.Empty<Renderer>();
        private MaterialPropertyBlock block;
        private bool separated, glow, terminal, sheathOn, hasAim;
        private float flap;
        private uint targetId;
        private GlobalPosition lastAim;
        private IHudLine line;

        internal static void FitMountedPair(WeaponMount mount)
        {
            if (mount == null || mount.jsonKey != InternalPairMount || mount.prefab == null) return;
            Transform root = mount.prefab.transform;
            foreach (Transform visual in root.GetComponentsInChildren<Transform>(true))
            {
                if (visual.name != "VanguardVisual") continue;
                Vector3 position = root.InverseTransformPoint(visual.position);
                if (Mathf.Abs(position.x) < 0.01f) continue;
                position.x = Mathf.Sign(position.x) * InternalPairHalfSpacing;
                visual.position = root.TransformPoint(position);
            }
        }

        public static void Attach(Missile missile)
        {
            if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Glider || missile.GetComponent<HawcxVisuals>() != null) return;
            Transform visual = missile.transform.Find("VanguardVisual");
            if (visual == null) return;
            var view = missile.gameObject.AddComponent<HawcxVisuals>();
            view.missile = missile;
            foreach (Transform joint in visual.GetComponentsInChildren<Transform>(true))
                switch (joint.name)
                {
                    case "Booster": view.booster = joint; break;
                    case "Sheath": view.sheath = joint.GetComponentsInChildren<Renderer>(true); break;
                    case "BodyFlapL": view.flapL = joint; break;
                    case "BodyFlapR": view.flapR = joint; break;
                }
            foreach (Renderer r in view.sheath) r.enabled = false;
            view.flapLAxis = view.Hinge(view.flapL, ref view.flapLRest);
            view.flapRAxis = view.Hinge(view.flapR, ref view.flapRRest);
            if (view.booster == null || view.sheath.Length == 0)
                Debug.Log("[Vanguard] HAWC-X model has no Booster/Sheath rig - separation/glow visuals off");
        }

        private Vector3 Hinge(Transform flapJoint, ref Quaternion rest)
        {
            if (flapJoint == null) return Vector3.right;
            rest = flapJoint.localRotation;
            return flapJoint.parent.InverseTransformDirection(missile.transform.right);
        }

        private void LateUpdate()
        {
            if (missile == null || missile.disabled)
            {
                line?.Release();
                line = null;
                enabled = false;
                return;
            }
            float age = missile.timeSinceSpawn;
            GlobalPosition here = missile.GlobalPosition();
            GlobalPosition aim = here + missile.transform.forward * 50000f;
            if (UnitRegistry.TryGetUnit(missile.targetID, out Unit target) && target != null) aim = target.GlobalPosition();
            GlidePhase phase;
            if (VanguardRegistry.TryGet(missile, out VanguardFlight flight) && age > 0f)
            {
                aim = flight.HawcxAim;
                phase = flight.HawcxPhase;
                glow = flight.HawcxGlows;
            }
            else
            {
                Vector3 to = aim - here;
                phase = GlideProfile.Plan(age, new Vector2(to.x, to.z).magnitude, here.y, 0f, terminal).Phase;
                glow = GlideProfile.Glow(phase, age, missile.speed, here.y, glow);
            }
            terminal |= phase == GlidePhase.Terminal;

            if (!separated && age >= GlideProfile.BoostTime) Separate();
            float heat = glow ? Mathf.Max(0.18f, GlideProfile.SheathGlow(missile.speed)) : 0f;
            Sheath(heat);
            Flaps(GlideProfile.FlapAngle(phase, age));
            Hud(phase, age, aim, heat);
        }

        private void Separate()
        {
            separated = true;
            if (booster == null) return;
            Vector3 velocity = missile.rb != null ? missile.rb.velocity : missile.transform.forward * missile.speed;
            booster.SetParent(Datum.origin, true);
            if (!booster.TryGetComponent<LODGroup>(out _))
                foreach (Renderer r in booster.GetComponentsInChildren<Renderer>(true))
                    if (r.name.EndsWith("_LOD1") || r.name.EndsWith("_LOD2")) r.enabled = false;
            var body = booster.gameObject.AddComponent<Rigidbody>();
            body.mass = 400f;
            body.drag = 0.3f;
            body.angularDrag = 0.2f;
            body.velocity = velocity * 0.97f - missile.transform.forward * 4f;
            body.angularVelocity = missile.transform.right * 0.6f;
            Destroy(booster.gameObject, BoosterLife);
            booster = null;
        }

        private void Sheath(float heat)
        {
            bool on = heat > 0.01f;
            if (on != sheathOn)
            {
                sheathOn = on;
                foreach (Renderer r in sheath) if (r != null) r.enabled = on;
            }
            if (!on) return;
            block ??= new MaterialPropertyBlock();
            block.SetColor(EmissionColor, Hot * heat);
            foreach (Renderer r in sheath) if (r != null) r.SetPropertyBlock(block);
        }

        private void Flaps(float wanted)
        {
            if (flapL == null && flapR == null) return;
            flap = Mathf.MoveTowards(flap, wanted, FlapSlewDegPerSec * Time.deltaTime);

            if (flapL != null) flapL.localRotation = Quaternion.AngleAxis(-flap, flapLAxis) * flapLRest;
            if (flapR != null) flapR.localRotation = Quaternion.AngleAxis(-flap, flapRAxis) * flapRRest;
        }

        private void Hud(GlidePhase phase, float age, GlobalPosition aim, float heat)
        {
            if (!UnitRegistry.TryGetUnit(missile.ownerID, out Unit owner) || !GameManager.GetLocalAircraft(out Aircraft me) || me != owner) return;
            if (!ModuleServices.TryGet(out IHudBoard board)) return;
            VanguardHudFeeds.DeclareChannel(Channel, "HAWC-X");
            uint id = missile.targetID.Id;
            if (hasAim && id != 0 && id != targetId && phase != GlidePhase.Boost)
                board.Notice(Channel, HudTone.Info, GlideProfile.ShiftText(FastMath.Distance(lastAim, aim)),
                    phase == GlidePhase.Terminal ? "FINAL DIVE" : "GLIDE");
            targetId = id;
            lastAim = aim;
            hasAim = true;
            line ??= VanguardHudFeeds.Acquire(board, Owner, Channel, missile.persistentID.Id.ToString());
            if (glow) line?.Set(HudTone.Caution, SkipText[GlideProfile.SkipAt(age)], "RETASK PAUSED", heat);
            else if (phase == GlidePhase.Terminal) line?.Set(HudTone.Info, "DIVE / RETASK", RetaskReach, 1f);
            else if (phase == GlidePhase.Boost) line?.Set(HudTone.Info, "HAWC-X BOOST", null, age / GlideProfile.BoostTime);
            else line?.Set(HudTone.Info, "GLIDE / RETASK", RetaskReach, 0f);
        }

        private void OnDestroy() => line?.Release();
    }
}
