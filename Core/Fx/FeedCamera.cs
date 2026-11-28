using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Core.Fx
{
    internal enum FeedLook : byte
    {
        Seeker,

        Eo,

        WhiteHot,
    }

    internal sealed class FeedCamera
    {
        private readonly string name;
        private readonly int width, height;
        private readonly bool point;
        private FeedLook look;
        private Camera cam;
        private VolumeStack stack;
        private RenderTexture picture;
        private float nextFrame;
        private int enabledFrame;
        private bool refused;

        public float Fps = 15f, FieldOfView = 40f;

        private static readonly System.Reflection.FieldInfo GameExposure = AccessTools.Field(typeof(ExposureController), "colorAdjustments");
        private ColorAdjustments ours;

        private bool Hdr => true;

        private static readonly System.Collections.Generic.HashSet<Camera> Lenses = new System.Collections.Generic.HashSet<Camera>();

        internal static bool IsLens(Camera camera) => Lenses.Contains(camera);

        public FeedCamera(string name, int width, int height, FeedLook look, bool pointFilter)
        {
            this.name = name;
            this.width = width;
            this.height = height;
            this.look = look;
            point = pointFilter;
        }

        public Texture Texture => picture;

        public FeedLook Look
        {
            get => look;
            set
            {
                if (look == value) return;
                look = value;
                if (stack != null) Grade(stack, look);
                if (cam != null) cam.allowHDR = Hdr;
            }
        }

        public bool Shoot(Vector3 position, Quaternion rotation, float now)
        {
            Settle();
            if (!Ensure()) return false;
            cam.transform.SetPositionAndRotation(position, rotation);
            cam.fieldOfView = FieldOfView;
            if (now < nextFrame) return true;
            nextFrame = now + 1f / Mathf.Max(1f, Fps);
            if (Hdr && ours != null)
                ours.postExposure.value = Exposure() + (look == FeedLook.WhiteHot ? -0.4f : 0f);
            cam.enabled = true;
            enabledFrame = Time.frameCount;
            return true;
        }

        public bool Project(Vector3 world, out Vector2 viewport)
        {
            viewport = default;
            if (cam == null) return false;
            Vector3 p = cam.WorldToViewportPoint(world);
            viewport = new Vector2(p.x, p.y);
            return p.z > 0f;
        }

        public void Idle()
        {
            Settle();
            if (cam != null) cam.enabled = false;
        }

        private void Settle()
        {
            if (cam != null && cam.enabled && Time.frameCount > enabledFrame) cam.enabled = false;
        }

        private bool Ensure()
        {
            if (refused) return false;
            if (picture == null)
            {
                picture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = name, filterMode = point ? FilterMode.Point : FilterMode.Bilinear };
                picture.Create();
                if (!FxRtPool.Own(picture))
                {
                    picture.Release();
                    Object.Destroy(picture);
                    picture = null;
                    refused = true;
                    return false;
                }
            }
            if (cam != null) return true;
            CameraStateManager state = SceneSingleton<CameraStateManager>.i;
            Camera main = state != null ? state.mainCamera : null;
            if (main == null) return false;
            cam = new GameObject(name + "Camera", typeof(Camera)).GetComponent<Camera>();
            cam.CopyFrom(main);
            cam.enabled = false;
            Lenses.Add(cam);
            cam.targetTexture = picture;
            cam.ResetAspect();
            cam.fieldOfView = FieldOfView;
            cam.nearClipPlane = 0.5f;
            cam.allowHDR = Hdr;
            cam.allowMSAA = false;
            cam.depth = -10f;
            cam.cullingMask = main.cullingMask & ~((1 << PhysicsLayers.UI) | (1 << PhysicsLayers.HUD) | (1 << PhysicsLayers.Cockpit));
            UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
            if (data != null)
            {
                data.antialiasing = AntialiasingMode.None;
                data.renderShadows = false;

                data.requiresDepthTexture = true;

                stack = VolumeManager.instance.CreateStack();
                Grade(stack, look);
                ours = stack.GetComponent<ColorAdjustments>();
                cam.SetVolumeFrameworkUpdateMode(VolumeFrameworkUpdateMode.ViaScripting);
                data.volumeStack = stack;
                data.renderPostProcessing = true;
            }
            return true;
        }

        private static void Grade(VolumeStack s, FeedLook look)
        {
            bool mono = look == FeedLook.WhiteHot;
            ColorAdjustments color = s.GetComponent<ColorAdjustments>();
            color.saturation.value = mono ? -100f : 0f;
            color.contrast.value = 0f;
            color.postExposure.value = 0f;
            s.GetComponent<Tonemapping>().mode.value = TonemappingMode.ACES;
            s.GetComponent<Bloom>().active = false;
            s.GetComponent<FilmGrain>().active = false;
            s.GetComponent<Vignette>().active = false;
            s.GetComponent<ChromaticAberration>().active = false;
        }

        public void Release()
        {
            Lenses.Remove(cam);
            if (cam != null) Object.Destroy(cam.gameObject);
            cam = null;

            if (stack != null && ReferenceEquals(VolumeManager.instance.stack, stack)) VolumeManager.instance.ResetMainStack();

            stack = null;
            ours = null;
            if (picture != null)
            {
                FxRtPool.Disown(picture);
                picture.Release();
                Object.Destroy(picture);
            }
            picture = null;
            nextFrame = 0f;
            refused = false;
        }

        private static float Exposure()
        {
            try
            {
                var game = GameExposure?.GetValue(null) as ColorAdjustments;
                return game != null ? game.postExposure.value : 0f;
            }
            catch (System.Exception) { return 0f; }
        }

        private static Texture2D noise;

        internal static Texture2D Noise()
        {
            if (noise != null) return noise;
            const int size = 128;

            noise = new Texture2D(size, size, TextureFormat.RGBA32, false, true) { name = "BoscaliSummer.Grain", wrapMode = TextureWrapMode.Repeat };
            var bytes = new byte[size * size * 4];
            var rng = new System.Random(1);
            rng.NextBytes(bytes);
            for (int i = 0; i < bytes.Length; i += 4)
                bytes[i + 1] = bytes[i + 2] = bytes[i + 3] = bytes[i];
            noise.LoadRawTextureData(bytes);
            noise.Apply(false, true);
            return noise;
        }
    }
}
