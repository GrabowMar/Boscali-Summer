using System.Collections.Generic;
using System.IO;
using System;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

using Cockpit = global::Cockpit;

// Run after the game's cockpit camera (2) and before the seated hand/body rig (200).
[DefaultExecutionOrder(110)]
internal sealed class NightjarCockpit : MonoBehaviour
{
    internal static readonly Vector3 Station = new Vector3(0f, .900f, 5.640f);
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private LandingGear noseGear;
    private NightjarTaxiDisplay taxi;
    [SerializeField] private Cockpit nativeCockpit;
    [SerializeField] internal Sprite StoresProfile;
    private TacScreen profileScreen;
    private Image storesOutline;
    [SerializeField] internal Transform Deck;
    [SerializeField] private float[] headliner;
    [SerializeField] internal MeshRenderer MainDisplay, MainFlightDisplay, PortDisplay, StarboardDisplay;
    [SerializeField] internal Transform VerticalSpeedNeedle, ReserveNeedle, BusNeedle;
    [SerializeField] private Vector3 verticalAxis, reserveAxis, busAxis;
    [SerializeField] private Renderer[] donorTrim;
    [SerializeField] private MeshRenderer[] exteriorNose, forwardNose;
    private List<Mesh> ownedMeshes;
    private Material[] ownedMaterials;
    private NightjarCockpitFinish finish;
    private NightjarCockpitDisplays telemetry;
    private bool telemetryBound;
    private SpringDamper vsiSpring;
    private SpringDamper reserveSpring;
    private SpringDamper busSpring;

    internal static void Install(Aircraft aircraft)
    {
        var deck = aircraft.gameObject.AddComponent<NightjarCockpit>();
        deck.aircraft = aircraft;
        deck.Load();
    }

    private void Load()
    {
        Cockpit equipment = aircraft.GetComponentInChildren<Cockpit>(true);
        if (equipment == null || equipment.tacScreenRender == null || aircraft.cockpitViewPoint == null)
            throw new InvalidDataException("Nightjar needs the stock tactical display and pilot eye.");
        Renderer original = equipment.tacScreenRender;
        nativeCockpit = equipment;
        StoresProfile = AssetStore.Sprite("BoscaliSummer.Nightjar.nightjar-screen-stores-profile.png", 100f, 256 * 1024);
        if (StoresProfile == null)
            throw new InvalidDataException("Missing the Nightjar stores-display profile.");
        int layer = original.gameObject.layer;
        Transform root = aircraft.transform;
        // Cache on the template, before the game detaches the gear assembly.
        foreach (LandingGear leg in root.GetComponentsInChildren<LandingGear>(true))
            if (leg.steering) { noseGear = leg; break; }
        Transform warnings = null;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == "warningLights") { warnings = t; break; }
        if (warnings == null) throw new InvalidDataException("Nightjar missing warningLights.");
        Transform throttleSource = equipment.throttles[0].transform;
        var retired = new HashSet<Renderer>();
        var trimList = new List<Renderer>();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == original || r.name.StartsWith("cockpit_int", StringComparison.Ordinal) ||
                (r.name.StartsWith("canopy", StringComparison.Ordinal) && r.name.Contains("_int")) ||
                r.name == "joystick" || r.name == "throttle")
            {
                if (retired.Add(r)) trimList.Add(r);
            }
        }
        donorTrim = trimList.ToArray();

        // This parent carries both the native crew armature and the ejecting seat.
        // Moving it on the inactive prefab preserves every rest pose and linkage.
        Transform crew = aircraft.cockpit.transform.Find("pilot");
        if (crew == null || !aircraft.cockpitViewPoint.IsChildOf(crew) || crew.Find("EjectionSeat") == null)
            throw new InvalidDataException("Nightjar could not register its pilot and ejection seat.");
        Vector3 eye = root.TransformPoint(Station);
        Vector3 stationShift = eye - aircraft.cockpitViewPoint.position;
        crew.position += stationShift;
        Deck = Child("Nightjar flight deck", aircraft.cockpit.transform, layer);
        Deck.SetPositionAndRotation(eye, root.rotation);
        Transform stick = Child("Nightjar stick linkage", Deck, layer);
        stick.localPosition = new Vector3(.320f, -.470f, .300f);
        Transform throttleFrame = Child("Nightjar throttle mounting", Deck, layer);
        throttleFrame.SetPositionAndRotation(throttleSource.position + stationShift, throttleSource.rotation);
        Transform throttle = Child("Nightjar throttle linkage", throttleFrame, layer);
        // These are the game's visual animation endpoints. Keeping the stock
        // control ranges here also gives the first-person hand rig real grips.
        equipment.joysticks[0].transform = stick;
        equipment.throttles[0].transform = throttle;

        byte[] data = AssetStore.Bytes("BoscaliSummer.Nightjar.Cockpit", 64 * 1024 * 1024);
        if (data == null) throw new InvalidDataException("Missing the Nightjar pressure cell.");
        using var reader = new BinaryReader(FastCodec.OpenCompressedReadStream(data, 0, data.Length));
        uint cockpitMagic = reader.ReadUInt32();
        bool quantizedCockpit = cockpitMagic == 0x32434A4E; // "NJC2"
        if (!quantizedCockpit && cockpitMagic != 0x31434A4E) throw new InvalidDataException("Unknown Nightjar pressure cell format.");
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) throw new InvalidDataException("Missing lit cockpit shader.");
        ownedMaterials = new Material[reader.ReadInt32()];
        ownedMeshes = new List<Mesh>();
        finish = new NightjarCockpitFinish();
        for (int i = 0; i < ownedMaterials.Length; i++)
        {
            string label = reader.ReadString();
            Color linear = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            float metal = reader.ReadSingle(), roughness = reader.ReadSingle(), emission = reader.ReadSingle();
            var material = new Material(shader) { name = "Nightjar cockpit " + label, color = linear.gamma };
            ownedMaterials[i] = material;
            material.SetFloat(ShaderIds.Metallic, metal);
            material.SetFloat(material.HasProperty(ShaderIds.Smoothness) ? ShaderIds.Smoothness : NightjarCockpitFinish.GlossinessId, 1f - roughness);
            if (emission > 0f)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor(ShaderIds.EmissionColor, linear * emission);
            }
            finish.Apply(material, label, 1f - roughness);
        }

        headliner = NightjarHeadroom.EmptyGrid();
        int sections = reader.ReadInt32();
        var pendingUpload = new List<Mesh>(sections);
        for (int i = 0; i < sections; i++)
        {
            string part = reader.ReadString();
            Material material = ownedMaterials[reader.ReadByte()];
            int count = reader.ReadInt32(), indexCount = reader.ReadInt32();
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var uv = new Vector2[count];
            int[] indices;
            if (quantizedCockpit)
            {
                float minX = reader.ReadSingle(), minY = reader.ReadSingle(), minZ = reader.ReadSingle();
                float spanX = reader.ReadSingle(), spanY = reader.ReadSingle(), spanZ = reader.ReadSingle();
                CompactMeshCodec.ReadQuantizedPositions(reader, count, minX, minY, minZ, spanX, spanY, spanZ,
                    out float[] px, out float[] py, out float[] pz);
                CompactMeshCodec.ReadOctNormals(reader, count, out float[] nx, out float[] ny, out float[] nz);
                CompactMeshCodec.ReadHalfUvs(reader, count, out float[] u, out float[] v);
                for (int j = 0; j < count; j++)
                {
                    vertices[j] = new Vector3(px[j], py[j], pz[j]);
                    normals[j] = new Vector3(nx[j], ny[j], nz[j]);
                    uv[j] = new Vector2(u[j], v[j]);
                }
                indices = CompactMeshCodec.ReadDeltaIndices(reader, indexCount);
            }
            else
            {
                for (int j = 0; j < count; j++)
                {
                    vertices[j] = Vector(reader);
                    normals[j] = Vector(reader);
                    uv[j] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                }
                indices = new int[indexCount];
                for (int j = 0; j < indexCount; j++) indices[j] = reader.ReadInt32();
            }
            var mesh = new Mesh { name = "Nightjar cockpit " + part, vertices = vertices, normals = normals, uv = uv, triangles = indices };
            ownedMeshes.Add(mesh);
            if (AirframeMeshPolicy.ShouldUploadNightjarCockpitPart(part)) pendingUpload.Add(mesh);
            mesh.RecalculateBounds();
            if (material.IsKeywordEnabled("_NORMALMAP")) mesh.RecalculateTangents();
            MeshRenderer renderer = Render(part, mesh, material, layer);
            switch (part)
            {
                case "Roof":
                case "Brow":
                case "CenterPost":
                case "PortWindowFrame":
                case "StarboardWindowFrame":
                case "PortGlazing":
                case "StarboardGlazing":
                    // A raised or leaning pilot can meet the crown, glazing or frame.
                    // Mesh and material boundaries divide one physical envelope.
                    NightjarHeadroom.Include(headliner, vertices, indices);
                    break;
                case "MainDisplay":
                    MainDisplay = renderer;
                    FitMainDisplay(original, warnings, mesh, vertices, uv);
                    break;
                case "MainFlightDisplay":
                    MainFlightDisplay = renderer;
                    BindNativeGlass(renderer, mesh, uv, original.sharedMaterial,
                        Rect.MinMaxRect(.75834f, .01757f, .99733f, .42519f));
                    break;
                case "PortDisplay": PortDisplay = renderer; break;
                case "StarboardDisplay": StarboardDisplay = renderer; break;
                case "Stick": renderer.transform.SetParent(stick, true); break;
                case "Throttle": renderer.transform.SetParent(throttle, true); break;
            }
        }

        VerticalSpeedNeedle = MountNeedle("StandbyNeedle", "DialVsiFace", "Nightjar VSI spindle", out verticalAxis);
        ReserveNeedle = MountNeedle("ReserveNeedle", "DialReserveFace", "Nightjar reserve spindle", out reserveAxis);
        BusNeedle = MountNeedle("BusNeedle", "DialBusFace", "Nightjar voltmeter spindle", out busAxis);
        for (int i = 0; i < pendingUpload.Count; i++)
        {
            Mesh mesh = pendingUpload[i];
            if (mesh != null && mesh.isReadable) mesh.UploadMeshData(true);
        }
        if (MainDisplay == null || MainFlightDisplay == null || PortDisplay == null || StarboardDisplay == null)
            throw new InvalidDataException("Nightjar pressure cell has an incomplete instrument panel.");
        for (int i = 0; i < headliner.Length; i++)
            if (float.IsInfinity(headliner[i])) throw new InvalidDataException("Nightjar pilot reach extends beyond its roof.");
        equipment.tacScreenRender = MainDisplay;
        FitForwardNose(layer);
        // The camera enables every entry in cockpitRenderers on entry. Keeping the stock
        // warning lenses in this list latched them red even with an empty warning receiver.
        // The deck supplies view visibility, and CockpitWarningLights drives their flash.
        var warningLenses = new HashSet<Renderer>(warnings.GetComponentsInChildren<Renderer>(true));
        var instruments = new List<Renderer>();
        foreach (Renderer r in Deck.GetComponentsInChildren<Renderer>(true))
            if (!warningLenses.Contains(r)) instruments.Add(r);
        for (int i = 0; i < forwardNose.Length; i++) instruments.Add(forwardNose[i]);
        var cockpitSeen = new HashSet<Renderer>();
        var cockpitList = new List<Renderer>();
        for (int i = 0; i < aircraft.cockpitRenderers.Length; i++)
        {
            Renderer r = aircraft.cockpitRenderers[i];
            if (r != null && !retired.Contains(r) && !warningLenses.Contains(r) && cockpitSeen.Add(r))
                cockpitList.Add(r);
        }
        for (int i = 0; i < instruments.Count; i++)
        {
            Renderer r = instruments[i];
            if (r != null && cockpitSeen.Add(r)) cockpitList.Add(r);
        }
        aircraft.cockpitRenderers = cockpitList.ToArray();
        foreach (Renderer lens in warningLenses) lens.enabled = false;
        var extSeen = new HashSet<Renderer>();
        var extList = new List<Renderer>();
        for (int i = 0; i < aircraft.exteriorRenderers.Length; i++)
        {
            Renderer r = aircraft.exteriorRenderers[i];
            if (r != null && !retired.Contains(r) && !r.transform.IsChildOf(Deck) && extSeen.Add(r))
                extList.Add(r);
        }
        for (int i = 0; i < exteriorNose.Length; i++)
        {
            Renderer r = exteriorNose[i];
            if (r != null && extSeen.Add(r)) extList.Add(r);
        }
        aircraft.exteriorRenderers = extList.ToArray();
        for (int i = 0; i < instruments.Count; i++) instruments[i].enabled = false;
        Deck.gameObject.SetActive(false);
        HideDonorTrim();
    }

    private void FitForwardNose(int layer)
    {
        // Part boundaries serve damage, not visibility: the contiguous nose skin
        // starts behind the eye. Only the section ahead of the coaming is visible
        // from within. It still travels with the actual detachable nose part.
        var noseList = new List<MeshRenderer>();
        foreach (MeshRenderer r in aircraft.GetComponentsInChildren<MeshRenderer>(true))
            if (r.TryGetComponent(out MeshFilter f) && f.sharedMesh != null && f.sharedMesh.name == "Nightjar nose")
                noseList.Add(r);
        exteriorNose = noseList.ToArray();
        var forward = new List<MeshRenderer>();
        foreach (MeshRenderer outer in exteriorNose)
        {
            Mesh full = outer.GetComponent<MeshFilter>().sharedMesh;
            Mesh segment = CompactForwardNose(full);
            if (segment == null) continue;
            ownedMeshes.Add(segment);
            Transform node = Child("Nightjar forward nose", outer.transform, layer);
            node.gameObject.AddComponent<MeshFilter>().sharedMesh = segment;
            MeshRenderer visible = node.gameObject.AddComponent<MeshRenderer>();
            visible.sharedMaterials = outer.sharedMaterials;
            visible.shadowCastingMode = ShadowCastingMode.Off;
            forward.Add(visible);
        }
        forwardNose = forward.ToArray();
    }

    private static Mesh CompactForwardNose(Mesh full, float minZ = 6.65f)
    {
        if (full == null) return null;
        Vector3[] points = full.vertices;
        int[] all = full.triangles;
        if (points == null || points.Length == 0 || all == null || all.Length < 3) return null;

        var ahead = new List<int>();
        for (int i = 0; i + 2 < all.Length; i += 3)
        {
            int i0 = all[i], i1 = all[i + 1], i2 = all[i + 2];
            if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= points.Length || i1 >= points.Length || i2 >= points.Length)
                continue;
            if (Mathf.Min(points[i0].z, Mathf.Min(points[i1].z, points[i2].z)) < minZ) continue;
            ahead.Add(i0);
            ahead.Add(i1);
            ahead.Add(i2);
        }
        if (ahead.Count == 0) return null;

        var remap = new int[points.Length];
        for (int i = 0; i < remap.Length; i++) remap[i] = -1;
        var kept = new List<int>();
        var triangles = new int[ahead.Count];
        for (int t = 0; t < ahead.Count; t++)
        {
            int src = ahead[t];
            int dst = remap[src];
            if (dst < 0)
            {
                dst = kept.Count;
                remap[src] = dst;
                kept.Add(src);
            }
            triangles[t] = dst;
        }

        int count = kept.Count;
        Vector3[] srcNormals = full.normals;
        Vector2[] srcUv = full.uv;
        Vector2[] srcUv2 = full.uv2;
        Vector4[] srcTangents = full.tangents;
        Color[] srcColors = full.colors;

        bool hasNormals = srcNormals != null && srcNormals.Length == points.Length;
        bool hasUv = srcUv != null && srcUv.Length == points.Length;
        bool hasUv2 = srcUv2 != null && srcUv2.Length == points.Length;
        bool hasTangents = srcTangents != null && srcTangents.Length == points.Length;
        bool hasColors = srcColors != null && srcColors.Length == points.Length;

        var vertices = new Vector3[count];
        Vector3[] normals = hasNormals ? new Vector3[count] : null;
        Vector2[] uv = hasUv ? new Vector2[count] : null;
        Vector2[] uv2 = hasUv2 ? new Vector2[count] : null;
        Vector4[] tangents = hasTangents ? new Vector4[count] : null;
        Color[] colors = hasColors ? new Color[count] : null;

        for (int i = 0; i < count; i++)
        {
            int src = kept[i];
            vertices[i] = points[src];
            if (hasNormals) normals[i] = srcNormals[src];
            if (hasUv) uv[i] = srcUv[src];
            if (hasUv2) uv2[i] = srcUv2[src];
            if (hasTangents) tangents[i] = srcTangents[src];
            if (hasColors) colors[i] = srcColors[src];
        }

        var segment = new Mesh { name = "Nightjar forward nose" };
        if (count > 65535) segment.indexFormat = IndexFormat.UInt32;
        segment.vertices = vertices;
        if (hasNormals) segment.normals = normals;
        if (hasUv) segment.uv = uv;
        if (hasUv2) segment.uv2 = uv2;
        if (hasTangents) segment.tangents = tangents;
        if (hasColors) segment.colors = colors;
        segment.triangles = triangles;
        segment.RecalculateBounds();
        segment.UploadMeshData(true);
        return segment;
    }

    private void FitMainDisplay(Renderer original, Transform warnings, Mesh mesh, Vector3[] face, Vector2[] uv)
    {
        Vector3 Corner(Vector2 target)
        {
            int index = 0;
            for (int i = 1; i < uv.Length; i++)
                if ((uv[i] - target).sqrMagnitude < (uv[index] - target).sqrMagnitude) index = i;
            return face[index];
        }
        Vector3 corner = Corner(Vector2.zero);
        Vector3 width = Corner(Vector2.right) - corner, height = Corner(Vector2.up) - corner;
        Vector3 forward = Vector3.Cross(width, height).normalized;
        // This is the entire wide upper display on the Ifrit's render target.
        // It carries the native navigation controls, radar, stores and fuel page.
        BindNativeGlass(MainDisplay, mesh, uv, original.sharedMaterial, Rect.MinMaxRect(0f, .25f, .75f, 1f));

        // The paired native missile-warning lamps sit above the active screen.
        // Refit their physical plate to the actual bezel, keeping its live renderer.
        warnings.SetParent(Deck, true);
        Bounds lamps = warnings.GetComponent<MeshFilter>().sharedMesh.bounds;
        float previousWidth = warnings.TransformVector(Vector3.right * lamps.size.x).magnitude;
        warnings.localScale *= width.magnitude / previousWidth;
        Vector3 rail = corner + width * .5f + height + height.normalized * .021f - forward * .002f;
        warnings.position += Deck.TransformPoint(rail) - warnings.TransformPoint(lamps.center);
    }

    private static void BindNativeGlass(Renderer renderer, Mesh mesh, Vector2[] uv, Material feed, Rect window)
    {
        for (int i = 0; i < uv.Length; i++)
            uv[i] = window.min + Vector2.Scale(uv[i], window.size);
        mesh.uv = uv;
        renderer.sharedMaterial = feed;
    }

    private MeshRenderer Render(string name, Mesh mesh, Material material, int layer)
    {
        Transform panel = Child(name, Deck, layer);
        panel.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer result = panel.gameObject.AddComponent<MeshRenderer>();
        result.sharedMaterial = material;
        // The console castings cast shadows across their own switches and
        // bezels as the aircraft banks.
        bool housing = name == "PortConsole" || name == "StarboardConsole";
        result.shadowCastingMode = housing && material.IsKeywordEnabled("_NORMALMAP") ?
            ShadowCastingMode.On : ShadowCastingMode.Off;
        return result;
    }

    private Transform MountNeedle(string needle, string dial, string name, out Vector3 axis)
    {
        Mesh mesh = Deck.Find(dial).GetComponent<MeshFilter>().sharedMesh;
        axis = mesh.normals[0].normalized;
        if (axis.z < 0f) axis = -axis;
        Transform spindle = Child(name, Deck, Deck.gameObject.layer);
        spindle.localPosition = mesh.bounds.center;
        for (int i = Deck.childCount - 1; i >= 0; i--)
        {
            Transform node = Deck.GetChild(i);
            if (node.name == needle) node.SetParent(spindle, true);
        }
        return spindle;
    }

    private static Transform Child(string name, Transform parent, int layer)
    {
        var child = new GameObject(name) { layer = layer };
        child.transform.SetParent(parent, false);
        return child.transform;
    }

    private static Vector3 Vector(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private void OnEnable() => HideDonorTrim();

    private void HideDonorTrim()
    {
        if (donorTrim == null) return;
        foreach (Renderer obsolete in donorTrim)
            if (obsolete != null) obsolete.forceRenderingOff = true;
    }

    private void UpdateStoresProfile(bool seated)
    {
        // Cockpit instantiates its own TacScreen under the occupied aircraft. Only
        // override that instance's diagram. PylonIndicator owns all nine child
        // marker Images, their colors, and its separate ammunition readouts.
        TacScreen screen = seated && nativeCockpit != null ? nativeCockpit.tacScreen : null;
        if (screen == profileScreen) return;
        if (storesOutline != null && storesOutline.overrideSprite == StoresProfile)
            storesOutline.overrideSprite = null;
        storesOutline = null;
        profileScreen = screen;
        if (screen == null || !screen.transform.IsChildOf(nativeCockpit.transform)) return;
        // By its picture: the game has already moved it to another panel once.
        foreach (Image outline in screen.GetComponentsInChildren<Image>(true))
        {
            if (outline.sprite == null || outline.sprite.name != "multirole1_frontProfile" ||
                (outline.overrideSprite != null && outline.overrideSprite != outline.sprite)) continue;
            storesOutline = outline;
            outline.overrideSprite = StoresProfile;
            return;
        }
    }

    // Include a stopped aircraft with weight on the nose wheel.
    internal bool IsTaxiing(float speedLimit = 20f) =>
        aircraft.gearState == LandingGear.GearState.LockedExtended && noseGear != null &&
        noseGear.isActiveAndEnabled && noseGear.WeightOnWheel(.01f) && Mathf.Abs(noseGear.groundSpeed) < speedLimit;

    private void LateUpdate()
    {
        if (Deck == null) return;
        CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
        bool seated = camera != null && camera.followingUnit == aircraft &&
            camera.currentState == camera.cockpitState && !aircraft.HasEjected();
        if (Deck.gameObject.activeSelf != seated)
        {
            Deck.gameObject.SetActive(seated);
            foreach (MeshRenderer outer in exteriorNose) if (outer != null) outer.forceRenderingOff = seated;
            foreach (MeshRenderer section in forwardNose) if (section != null) section.enabled = seated;
        }
        UpdateStoresProfile(seated);
        if (!seated) StopTaxiView();
        if (!seated) return;
        if (camera.mainCamera != null)
        {
            Vector3 opticalPoint = Deck.InverseTransformPoint(camera.mainCamera.transform.position);
            Vector3 correction = NightjarHeadroom.Constrain(opticalPoint, headliner) - opticalPoint;
            if (correction.sqrMagnitude > .00000001f)
                camera.transform.position += Deck.TransformVector(correction);
        }
        float dt = Time.unscaledDeltaTime;
        if (VerticalSpeedNeedle != null && aircraft.rb != null)
        {
            float verticalSpeed = Mathf.Clamp(aircraft.rb.linearVelocity.y, -100f, 100f);
            float shownVsi = AvMotion.ReducedMotion ? verticalSpeed : vsiSpring.Step(verticalSpeed, dt, 12f, 0.88f);
            VerticalSpeedNeedle.localRotation = Quaternion.AngleAxis(-1.35f * shownVsi, verticalAxis);
        }
        if (!telemetryBound) BindTelemetry();
        // Use two speed thresholds to avoid toggling during the takeoff roll.
        if (telemetry != null && telemetry.Powered && IsTaxiing(taxi != null && taxi.Live ? 25f : 20f))
        {
            taxi ??= new NightjarTaxiDisplay(MainDisplay);
            taxi.Tick(aircraft.transform, telemetry.DisplayBrightness, noseGear != null ? noseGear.groundSpeed : 0f);
        }
        else taxi?.Idle();
        if (telemetry != null)
        {
            BootFrameState bs = telemetry.BootState;
            bool booting = !telemetry.BootOperational && !bs.IsDark;
            if (ReserveNeedle != null)
            {
                float chargeTarget = Mathf.Clamp01(telemetry.ReserveSeconds / NightjarRocket.Endurance);
                if (booting && bs.Phase == BootPhase.SilhouetteScan)
                    chargeTarget = Mathf.Sin(bs.ScanlineProgress * Mathf.PI) * 0.95f;
                float charge = AvMotion.ReducedMotion ? chargeTarget : reserveSpring.Step(chargeTarget, dt, 10f, 0.84f);
                ReserveNeedle.localRotation = Quaternion.AngleAxis(135f - 270f * Mathf.Clamp01(charge), reserveAxis);
            }
            if (BusNeedle != null)
            {
                // This is a nominal 28 V bus on a 0 to 32 V instrument.
                float busTarget = telemetry.Powered ? (booting ? (28f / 32f) * bs.ProgressBar01 : 28f / 32f) : 0f;
                float bus = (AvMotion.ReducedMotion || (telemetry.Powered && telemetry.BootOperational && Mathf.Abs(busSpring.Value - busTarget) < 0.002f))
                    ? busTarget
                    : busSpring.Step(busTarget, dt, 11f, 0.88f);
                BusNeedle.localRotation = Quaternion.AngleAxis(135f - 270f * Mathf.Clamp01(bus), busAxis);
            }
        }
    }

    private void BindTelemetry()
    {
        NightjarCockpitFinish.EnsureDeckTextureNames(Deck);
        NightjarCockpitDisplays.Bind(aircraft, new[] { PortDisplay, StarboardDisplay }, MainDisplay, MainFlightDisplay);
        telemetry = PortDisplay != null ? PortDisplay.GetComponent<NightjarCockpitDisplays>() : null;
        telemetryBound = true;
    }

    private void StopTaxiView()
    {
        taxi?.Release();
        taxi = null;
    }

    private void OnDisable()
    {
        StopTaxiView();
        UpdateStoresProfile(false);
        if (Deck != null) Deck.gameObject.SetActive(false);
        if (exteriorNose != null)
            foreach (MeshRenderer outer in exteriorNose) if (outer != null) outer.forceRenderingOff = false;
        if (forwardNose != null)
            foreach (MeshRenderer section in forwardNose) if (section != null) section.enabled = false;
    }

    internal void Release()
    {
        StopTaxiView();
        StoresProfile = null;
        if (ownedMeshes != null)
            foreach (Mesh mesh in ownedMeshes) if (mesh != null) Object.Destroy(mesh);
        if (ownedMaterials != null)
            foreach (Material material in ownedMaterials) if (material != null) Object.Destroy(material);
        ownedMeshes = null;
        ownedMaterials = null;
        finish?.Release();
        finish = null;
    }
}

// One library belongs to the inactive template. Aircraft instances share the meshes,
// mip chains and materials until the aircraft catalogue releases that template.
internal sealed class NightjarCockpitFinish
{
    internal static readonly int GlossinessId = ShaderIds.Glossiness;
    private static readonly int GlossMapScaleId = ShaderIds.GlossMapScale;

    private readonly Dictionary<string, Texture2D> maps = new Dictionary<string, Texture2D>();
    private readonly HashSet<Texture2D> ownedMaps = new HashSet<Texture2D>();

    internal void Apply(Material material, string label, float smoothness)
    {
        if (label == "Engraved faceplate")
        {
            material.color = Color.white;
            material.mainTexture = Map("faceplates");
            material.SetFloat(ShaderIds.Metallic, .08f);
            // This atlas contains the original face colors; its alpha stores the
            // absolute smoothness of powder coat, screen-printed infill and alloy.
            material.SetFloat(ShaderIds.SmoothnessTextureChannel, 1f);
            material.SetFloat(material.HasProperty(ShaderIds.Smoothness) ? ShaderIds.Smoothness : GlossinessId, .45f);
            if (material.HasProperty(GlossMapScaleId)) material.SetFloat(GlossMapScaleId, .45f);
            material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            Texture2D emit = Map("faceplates-emit", optional: true);
            if (emit != null)
            {
                material.SetTexture(ShaderIds.EmissionMap, emit);
                material.SetColor(ShaderIds.EmissionColor, Color.white * .18f);
                material.EnableKeyword("_EMISSION");
            }
            return;
        }
        if (label == "Pressure glazing")
        {
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent;
            material.SetFloat(ShaderIds.Surface, 1f);
            material.SetFloat(ShaderIds.Mode, 2f);
            material.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
            material.SetFloat(ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat(ShaderIds.SrcBlendAlpha, (float)BlendMode.One);
            material.SetFloat(ShaderIds.DstBlendAlpha, (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat(ShaderIds.ZWrite, 0f);
            material.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.EnableKeyword("_ALPHABLEND_ON");
            material.SetShaderPassEnabled("ShadowCaster", false);
            material.SetShaderPassEnabled("DepthOnly", false);
            material.SetShaderPassEnabled("DepthNormals", false);
            material.color = Color.white;
            material.mainTexture = Map("glazing");
            material.SetFloat(material.HasProperty(ShaderIds.Smoothness) ? ShaderIds.Smoothness : GlossinessId, .58f);
            return;
        }
        string family = label switch
        {
            "Pressure blue" or "Canopy liner" or "Satin graphite" or "Cap carbon" or "Milled graphite" or "BDF blue" or "Hazard yellow" or "O2 olive" or "Frame composite" => "coat",
            "Dark alloy" or "Titanium" or "Sill titanium" or "Lined edge" or "Muted brass" => "metal",
            "Glare felt" or "Seal rubber" => "rubber",
            "Seat fabric" or "Harness weave" or "Seat olive webbing" => "weave",
            "Seat hide" => "hide",
            "Cabin lining" => "lining",    // one painted map of walls, roof and floor; its alpha is the absolute smoothness
            _ => null
        };
        if (family == null) return;
        // These are pigmented or machined surfaces. Keep them on the same
        // opaque, depth-writing shader path in both the cockpit and world camera.
        material.SetOverrideTag("RenderType", "Opaque");
        material.renderQueue = (int)RenderQueue.Geometry;
        material.SetFloat(ShaderIds.Surface, 0f);
        material.SetFloat(ShaderIds.ZWrite, 1f);
        material.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.One);
        material.SetFloat(ShaderIds.DstBlend, (float)BlendMode.Zero);
        material.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
        material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_EMISSION");
        material.SetColor(ShaderIds.EmissionColor, Color.black);
        material.mainTexture = Map(family);
        material.SetFloat(ShaderIds.SmoothnessTextureChannel, 1f);
        material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
        material.SetFloat(material.HasProperty(ShaderIds.Smoothness) ? ShaderIds.Smoothness : GlossinessId, smoothness);
        if (material.HasProperty(GlossMapScaleId)) material.SetFloat(GlossMapScaleId, smoothness);
        material.SetTexture(ShaderIds.BumpMap, Map(family + "-normal"));
        material.SetFloat(ShaderIds.BumpScale, 1f);
        material.EnableKeyword("_NORMALMAP");
    }

    private Texture2D Map(string name, bool optional = false)
    {
        if (maps.TryGetValue(name, out Texture2D existing)) return existing;
        Texture2D bundled = NightjarCoating.LoadFromBundle("nightjar-deck-" + name);
        if (bundled != null)
        {
            bundled.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            bundled.name = "Nightjar deck " + name;
            maps.Add(name, bundled);
            return bundled;
        }
        string file = "BoscaliSummer.Nightjar.nightjar-deck-" + name + ".png";
        using Stream bytes = AssetStore.Open(file);
        if (bytes == null)
        {
            if (optional) return null;
            throw new InvalidDataException("Missing Nightjar cockpit map " + name);
        }
        using var png = new MemoryStream();
        bytes.CopyTo(png);
        bool normal = name.EndsWith("-normal", StringComparison.Ordinal);
        var map = new Texture2D(2, 2, TextureFormat.RGBA32, true, normal)
        {
            name = "Nightjar deck " + name,
            wrapMode = name == "glazing" || name.StartsWith("faceplates", StringComparison.Ordinal) ? TextureWrapMode.Clamp : TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        if (!map.LoadImage(png.ToArray(), true))
        {
            Object.Destroy(map);
            throw new InvalidDataException("Unreadable Nightjar cockpit map " + name);
        }
        ownedMaps.Add(map);
        maps.Add(name, map);
        return map;
    }

    internal static void EnsureDeckTextureNames(Transform deck)
    {
        if (deck == null) return;
        foreach (MeshRenderer renderer in deck.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material mat = renderer != null ? renderer.sharedMaterial : null;
            if (mat == null) continue;
            NormalizeDeckTextureName(mat.mainTexture);
            if (mat.HasProperty(ShaderIds.BumpMap)) NormalizeDeckTextureName(mat.GetTexture(ShaderIds.BumpMap));
        }
    }

    private static void NormalizeDeckTextureName(Texture texture)
    {
        if (texture == null) return;
        const string prefix = "nightjar-deck-";
        if (texture.name != null && texture.name.StartsWith(prefix, StringComparison.Ordinal))
        {
            texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            texture.name = "Nightjar deck " + texture.name.Substring(prefix.Length);
        }
    }

    internal void Release()
    {
        foreach (Texture2D texture in ownedMaps)
            if (texture != null) Object.Destroy(texture);
        ownedMaps.Clear();
        maps.Clear();
    }
}
