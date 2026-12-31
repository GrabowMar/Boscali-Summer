using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

// What the cloud picture depends on beside the camera, as the dressing set it this frame (CloudStillGate).
internal struct CloudStillScene
{
    public Vector3 Sun;
    public Color SunColor, Ambient, Ground, Fog;
    public float Extinction, Flash;
    public Vector4 FlashA, FlashB;
    public int Stamp;     // the discrete rest: map, blasts, plumes, hero clouds, lights, settings
    public bool Moving;   // a cache volume is being drawn or a young nuclear cloud is rising
}

// The reduced-resolution cloud march: each frame of the main camera it marches the sky into small targets, blends them with
// the frames before (CloudReducedTargets), and leaves the composite to the volume's cube, which draws at the cloud queue so
// water, cloud and smoke keep their order. The same camera hook also runs in full resolution, where it only keeps the cube to
// the main camera and gives the march its view. Nothing here decides anything by whether a frame happened to render: a window
// that stops drawing must not flip the clouds to the native layer and back.
internal sealed class CloudReducedPass : ScriptableRenderPass, ICommandBufferPass, IDisposable
{
    // Applies the march's view uniforms for the camera about to draw (into the command buffer, or straight into the globals
    // when it is null) and returns where that camera stands in global metres.
    internal delegate Vector3 ViewApplier(Camera camera, Matrix4x4 view, Matrix4x4 projection, CommandBuffer cmd);

    private const int FailuresBeforeBackOff = 2;
    private const int CameraStartsBeforeGivingUp = 90;
    private const float BackOffSeconds = 4f;

    private static Camera resolvedCamera;

    // How far each value of the gate may drift from where the still spell began: camera metres, view and up vectors, projection
    // (fov), sun direction (a fifth of a degree), colours, fog density and lightning.
    private static readonly float[] StillTolerance = Tolerances(
        (3, 0.05f), (6, 2e-4f), (2, 1e-4f), (3, 0.0035f), (12, 0.008f), (1, 1e-6f), (10, 0.001f));

    private static float[] Tolerances(params (int count, float limit)[] runs)
    {
        var all = new System.Collections.Generic.List<float>();
        foreach ((int count, float limit) in runs)
            for (int i = 0; i < count; i++) all.Add(limit);
        return all.ToArray();
    }

    private readonly CloudStillGate stillGate = new CloudStillGate();
    private static readonly int HazeId = Shader.PropertyToID("_CloudHaze"); // the AtmosphericHaze setting
    private readonly float[] stillValues = new float[37];
    private readonly CloudReducedTargets targets = new CloudReducedTargets();
    private readonly CloudViewTracker tracker = new CloudViewTracker();
    private Material march, composite, marchPassOwner, compositePassOwner;
    private readonly CloudMotionPass motion = new CloudMotionPass();
    private int marchPass = -1, resolvePass = -1;
    private Camera camera;
    private Renderer volume;
    private ViewApplier applyView;
    private bool reduced, temporal, hooked, suspended;
    private int failures, startsWithoutDrawing, historyFrames, historyFrame = -1;
    private float failedUntil;
    private RenderTextureDescriptor screenTarget;
    private Matrix4x4 projectionNow, projectionStableNow;

    internal CloudReducedPass()
    {
        renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingTransparents - 2);
        ConfigureInput(ScriptableRenderPassInput.Depth);
    }

    // The pass has drawn into its current targets and has not failed since: the composite may be used. Until then (the first
    // frames, a switch from full resolution, the one frame in which a set that no longer suits is rebuilt) the cube draws the
    // full-resolution march, so the sky never goes back to the native clouds in between.
    internal bool Ready { get; private set; }

    internal CloudStillScene Scene;

    // The picture was kept as it is in the last frame drawn (read by the sim probes).
    internal bool Still { get; private set; }

    // The shader lacks the passes, the pool refused the targets twice in a row, or the camera kept starting without the pass
    // ever drawing: the clouds step aside for a few seconds.
    internal bool Failed => Unsupported || Time.unscaledTime < failedUntil;

    internal bool Unsupported { get; private set; }
    internal int Width => targets.Width;
    internal int Height => targets.Height;
    internal long TargetBytes => targets.TargetBytes;
    internal CloudHistoryReason HistoryReason => tracker.Reason;

    internal void Configure(Camera target, Renderer volumeRenderer, Material marchMaterial, Material compositeMaterial,
        bool reducedNow, bool temporalNow, ViewApplier onView)
    {
        bool newCamera = camera != target;
        if (newCamera || (reduced && !reducedNow))
        {
            targets.Dispose();
            tracker.Reset();
            Ready = false;
            failures = startsWithoutDrawing = historyFrames = 0;
            historyFrame = -1;
        }
        camera = target;
        volume = volumeRenderer;
        march = marchMaterial;
        composite = compositeMaterial;
        reduced = reducedNow;
        temporal = temporalNow;
        applyView = onView;
        suspended = false;
        FindPasses();
        if (!hooked && target != null)
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }
    }

    // The weather regime changed (a new sky or tape arrived): the cached history shows the old clouds, so start the blend
    // over from the next marched frame while keeping the targets allocated.
    internal void InvalidateHistory()
    {
        tracker.Reset();
        historyFrames = 0;
        historyFrame = -1;
    }

    // The clouds cannot be drawn for now (no camera, no weather field, maps still building): stop drawing, keep the targets.
    internal void Suspend()
    {
        suspended = true;
        Ready = false;
        if (volume != null) volume.forceRenderingOff = false;
        Shader.SetGlobalFloat(CloudReducedTargets.CoverFrameId, 0f);
    }

    private void FindPasses()
    {
        if (march != null && !ReferenceEquals(march, marchPassOwner)) { marchPass = march.FindPass("CloudReduced"); marchPassOwner = march; }
        if (composite != null && !ReferenceEquals(composite, compositePassOwner)) { resolvePass = composite.FindPass("CloudResolve"); compositePassOwner = composite; }
        Unsupported = march != null && composite != null && (marchPass < 0 || resolvePass < 0);
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (rendering == null)
        {
            Shader.SetGlobalFloat(CloudReducedTargets.CoverFrameId, 0f);
            resolvedCamera = null;
            return;
        }
        UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
        bool isOverlay = data != null && data.renderType == CameraRenderType.Overlay;
        if (!isOverlay)
        {
            Shader.SetGlobalFloat(CloudReducedTargets.CoverFrameId, 0f);
            resolvedCamera = null;
        }
        if (suspended) return;
        bool excluded = WeatherState.IsCameraExcluded(rendering);
        if (volume != null) volume.forceRenderingOff = rendering != camera || excluded;
        if (rendering != camera || excluded) return;
        // The cube draws the full-resolution march whenever the composite is not in use: it needs the view as the camera
        // starts. Once the pass is drawing, its own recording applies the view into the same command buffer instead.
        if (!reduced || !Ready) applyView?.Invoke(rendering, rendering.worldToCameraMatrix, rendering.projectionMatrix, null);
        if (!reduced) return;

        if (volume != null) volume.transform.position = rendering.worldToCameraMatrix.inverse.GetColumn(3);
        if (march == null || composite == null || Unsupported || Failed) return;
        if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
        if (++startsWithoutDrawing > CameraStartsBeforeGivingUp)
        {
            failedUntil = Time.unscaledTime + BackOffSeconds;
            startsWithoutDrawing = 0;
            return;
        }
        data.scriptableRenderer.EnqueuePass(this);
        data.scriptableRenderer.EnqueuePass(motion);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        if (!reduced || march == null || composite == null || cameraData.camera != camera) return;
        if (WeatherState.IsCameraExcluded(camera)) return;
        screenTarget = cameraData.cameraTargetDescriptor;
        projectionNow = cameraData.GetProjectionMatrix();
        // The rendered projection carries URP's temporal jitter, and UniversalCameraData.GetProjectionMatrixNoJitter is internal
        // in this URP build. The march, the image and its history all use Camera.nonJitteredProjectionMatrix: with the jitter in
        // the rays but not in the reprojection the history slid off the new rays every frame, and a kept picture shook under
        // DLSS. The composite puts the jitter back (CloudJitter.ScreenShift).
        Camera viewCamera = cameraData.camera;
        projectionStableNow = viewCamera != null ? viewCamera.nonJitteredProjectionMatrix : cameraData.GetProjectionMatrix();
        UnsafeFxPass.Record(renderGraph, frameData, "Boscali Clouds", this);
    }

    void ICommandBufferPass.Draw(CommandBuffer cmd, RTHandle color, RTHandle depth)
    {
        RenderTextureDescriptor screen = screenTarget;
        // A set the composite is reading that no longer suits (a size the plan changes, the blend switched on without a
        // history) is not replaced in the frame it is shown: the cloud came out blank for that frame. This frame draws with the
        // set it has and clears Ready, so the next frame's cube shows the full-resolution march while the new set is built and
        // drawn into once; only then does the composite read it.
        CloudTargetStep step = CloudTargetPlan.Decide(Ready, targets.Usable, targets.Fits(screen.width, screen.height, temporal));
        bool rebuildNext = step == CloudTargetStep.DrawThenRebuild;
        if (step == CloudTargetStep.RebuildNow && !targets.Ensure(screen.width, screen.height, temporal))
        {
            if (++failures >= FailuresBeforeBackOff)
            {
                failedUntil = Time.unscaledTime + BackOffSeconds;
                Ready = false;
            }
            return;
        }
        failures = 0;

        cmd.DisableScissorRect();
        Matrix4x4 view = camera.worldToCameraMatrix;
        Vector3 global = applyView != null ? applyView(camera, view, projectionStableNow, cmd) : Vector3.zero;
        CloudHistoryReason reason = tracker.Step(camera, global, view, projectionStableNow, targets.Generation, temporal,
            Time.frameCount, out Matrix4x4 previousViewProjection, out Vector3 delta);
        if (historyFrame != Time.frameCount)
        {
            historyFrames = reason == CloudHistoryReason.Reusable ? historyFrames + 1 : 0;
            historyFrame = Time.frameCount;
        }
        Still = StillNow(global, view, reason);
        int rays = CloudJitter.Step(Time.frameCount, stillGate.Held - 1);
        (float shiftX, float shiftY) = Still ? (0f, 0f) : CloudJitter.Shift(rays, temporal);
        var inputs = new CloudResolveInputs
        {
            Temporal = temporal,
            HistoryUsable = reason == CloudHistoryReason.Reusable,
            HistoryFrames = historyFrames,
            PreviousViewProjection = previousViewProjection,
            CameraDelta = delta,
            JitterPhase = Still ? 0f : CloudJitter.Phase(rays, temporal),
            MarchShift = new Vector2(shiftX, shiftY),
            ScreenShift = new Vector2(CloudJitter.ScreenShift(projectionStableNow.m02, projectionNow.m02),
                CloudJitter.ScreenShift(projectionStableNow.m12, projectionNow.m12)),
            Still = Still,
        };
        targets.Record(cmd, march, marchPass, composite, resolvePass, inputs);
        motion.Drawn(composite, tracker.MotionKnown && !rebuildNext);

        cmd.SetRenderTarget(color, depth);
        cmd.SetViewport(new Rect(0f, 0f, screen.width, screen.height));
        Ready = !rebuildNext;
        startsWithoutDrawing = 0;
        resolvedCamera = camera;
    }

    private bool StillNow(Vector3 global, Matrix4x4 view, CloudHistoryReason reason)
    {
        Matrix4x4 world = view.inverse;
        Vector3 forward = world.MultiplyVector(Vector3.back).normalized, up = world.GetColumn(1);
        int n = 0;
        void Add(float value) => stillValues[n++] = value;
        void Add3(Vector3 v) { Add(v.x); Add(v.y); Add(v.z); }
        void AddColour(Color c) { Add(c.r); Add(c.g); Add(c.b); }
        void Add4(Vector4 v) { Add(v.x); Add(v.y); Add(v.z); Add(v.w); }
        Add3(global);
        Add3(forward);
        Add3(up.normalized);
        Add(projectionStableNow.m00);
        Add(projectionStableNow.m11);
        Add3(Scene.Sun);
        AddColour(Scene.SunColor);
        AddColour(Scene.Ambient);
        AddColour(Scene.Ground);
        AddColour(Scene.Fog);
        Add(Scene.Extinction);
        Add(Scene.Flash);
        Add4(Scene.FlashA);
        Add4(Scene.FlashB);
        Add(Shader.GetGlobalFloat(HazeId));
        return stillGate.Step(stillValues, StillTolerance, Scene.Stamp,
            temporal && !Scene.Moving && reason == CloudHistoryReason.Reusable);
    }

    public void Dispose()
    {
        if (ReferenceEquals(resolvedCamera, camera)) resolvedCamera = null;
        Shader.SetGlobalFloat(CloudReducedTargets.CoverFrameId, 0f);
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = false;
        if (volume != null) volume.forceRenderingOff = false;
        camera = null;
        volume = null;
        applyView = null;
        march = composite = marchPassOwner = compositePassOwner = null;
        motion.Drawn(null, false);
        marchPass = resolvePass = -1;
        Unsupported = false;
        targets.Dispose();
        tracker.Reset();
        Ready = false;
        failures = startsWithoutDrawing = historyFrames = 0;
        historyFrame = -1;
        failedUntil = 0f;
    }
}
