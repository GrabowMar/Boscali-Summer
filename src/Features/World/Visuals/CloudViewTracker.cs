using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

// Remembers the camera of the last frame the reduced cloud pass drew, so this frame can reproject last frame's image: where
// the camera was (in global metres, so a floating-origin shift is no jump), how it was turned, and its projection. The
// decision whether that image is still any use is CloudHistoryGate's; this only measures.
internal sealed class CloudViewTracker
{
    private Camera camera;
    private RenderTexture target;
    private Rect rect;
    private bool has;
    private int generation = -1, frame = int.MinValue;
    private float fov, orthographic, nearPlane, farPlane, aspect, orthoSize;
    private Vector4 offAxis;
    private Vector3 position;
    private Quaternion rotation = Quaternion.identity;
    private Matrix4x4 previousViewProjection = Matrix4x4.identity;
    private Matrix4x4 lastViewProjection = Matrix4x4.identity;
    private Vector3 lastDelta;

    internal CloudHistoryReason Reason { get; private set; } = CloudHistoryReason.NoPrevious;

    // Last frame's view belongs to this one, whether or not the clouds blend with it: a cloud's movement on screen is known.
    internal bool MotionKnown { get; private set; }

    internal void Reset()
    {
        has = false;
        camera = null;
        target = null;
        generation = -1;
        frame = int.MinValue;
        Reason = CloudHistoryReason.NoPrevious;
        MotionKnown = false;
    }

    // viewProjection is last frame's projection times its rotation-only view, delta how far the camera has moved since. A second
    // call in the same frame (the camera rendering twice) repeats the first answer and leaves the memory alone.
    internal CloudHistoryReason Step(Camera view, Vector3 renderedGlobal, Matrix4x4 viewMatrix, Matrix4x4 projection,
        int targetsGeneration, bool temporal, int frameCount, out Matrix4x4 viewProjection, out Vector3 delta)
    {
        if (has && frameCount == frame)
        {
            viewProjection = lastViewProjection;
            delta = lastDelta;
            return Reason;
        }

        Matrix4x4 inverse = viewMatrix.inverse;
        Vector3 forward = inverse.MultiplyVector(Vector3.back).normalized;
        Quaternion turned = Quaternion.LookRotation(forward, inverse.GetColumn(1));

        bool sameCamera = has && camera == view;
        bool sameTarget = has && target == view.targetTexture && rect == view.pixelRect &&
            Mathf.Abs(projection.m33 - orthographic) < 0.001f;
        Vector4 offAxisNow = new Vector4(projection.m02, projection.m03, projection.m12, projection.m13);
        bool sameProjection = has && Close(view.nearClipPlane, nearPlane) && Close(view.farClipPlane, farPlane) &&
            Close(view.aspect, aspect) && Close(view.orthographicSize, orthoSize) &&
            Close(offAxisNow.x, offAxis.x) && Close(offAxisNow.y, offAxis.y) &&
            Close(offAxisNow.z, offAxis.z) && Close(offAxisNow.w, offAxis.w);
        delta = has ? renderedGlobal - position : Vector3.zero;
        viewProjection = has ? previousViewProjection : Matrix4x4.identity;
        bool had = has;
        int frameGap = frameCount - frame;
        float travel = delta.magnitude, turn = has ? Quaternion.Angle(turned, rotation) : 0f,
            fovChange = has ? Mathf.Abs(view.fieldOfView - fov) : 0f;
        CloudViewChange Change(bool enabled) => new CloudViewChange(enabled, had, sameCamera, sameTarget, generation == targetsGeneration,
            frameGap, travel, turn, fovChange, !had || sameProjection);
        Reason = CloudHistoryGate.Evaluate(Change(temporal));
        MotionKnown = CloudHistoryGate.Evaluate(Change(true)) == CloudHistoryReason.Reusable;

        Matrix4x4 rotationOnly = viewMatrix;
        rotationOnly.SetColumn(3, new Vector4(0f, 0f, 0f, 1f));
        previousViewProjection = projection * rotationOnly;
        position = renderedGlobal;
        rotation = turned;
        fov = view.fieldOfView;
        orthographic = projection.m33;
        nearPlane = view.nearClipPlane;
        farPlane = view.farClipPlane;
        aspect = view.aspect;
        orthoSize = view.orthographicSize;
        offAxis = offAxisNow;
        camera = view;
        target = view.targetTexture;
        rect = view.pixelRect;
        generation = targetsGeneration;
        frame = frameCount;
        has = true;
        lastViewProjection = viewProjection;
        lastDelta = delta;
        return Reason;
    }

    private static bool Close(float a, float b) =>
        !float.IsNaN(a) && !float.IsNaN(b) && !float.IsInfinity(a) && !float.IsInfinity(b) &&
        Mathf.Abs(a - b) <= 1e-4f * Mathf.Max(1f, Mathf.Max(Mathf.Abs(a), Mathf.Abs(b)));
}
