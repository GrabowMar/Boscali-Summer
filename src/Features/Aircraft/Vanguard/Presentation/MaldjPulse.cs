using UnityEngine;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class MaldjPulse : MonoBehaviour
    {
        private const int Segments = 32;
        private const float Seconds = 0.55f;
        private static readonly Color Spark = new Color(0.43f, 0.8f, 1f);
        private LineRenderer horizontal, vertical;
        private Material material;
        private float age;

        public static void Play(GlobalPosition at)
        {
            if (GameManager.IsHeadless || Datum.origin == null) return;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) return;
            var go = new GameObject("Vanguard / Shadow EMP pulse");
            go.transform.SetParent(Datum.origin, false);
            go.transform.position = at.ToLocalPosition();
            var pulse = go.AddComponent<MaldjPulse>();
            pulse.material = new Material(shader);
            LanceFxPlayer.MakeAdditive(pulse.material);
            pulse.horizontal = pulse.AddRing(go.transform, Vector3.up);
            pulse.vertical = pulse.AddRing(go.transform, Vector3.right);
            pulse.Show(0f);
            AudioClip clip = SfxClips.Get("emp-crack");
            if (clip != null) AudioSource.PlayClipAtPoint(clip, go.transform.position, 0.7f);
        }

        private LineRenderer AddRing(Transform parent, Vector3 normal)
        {
            var child = new GameObject("Pulse ring");
            child.transform.SetParent(parent, false);
            child.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, normal);
            var line = child.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.positionCount = Segments;
            line.loop = true;
            line.useWorldSpace = false;
            for (int i = 0; i < Segments; i++)
            {
                float a = i * 2f * Mathf.PI / Segments;
                line.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f));
            }
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private void Update()
        {
            age += Time.deltaTime;
            if (age >= Seconds) Destroy(gameObject);
            else Show(age / Seconds);
        }

        private void Show(float progress)
        {
            float radius = Mathf.Lerp(2f, 53f, Mathf.Sqrt(progress));
            Color tint = Spark;
            tint.a = 0.9f * (1f - progress);
            horizontal.transform.localScale = Vector3.one * radius;
            vertical.transform.localScale = Vector3.one * radius * 0.8f;
            material.color = tint;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", tint);
            horizontal.widthMultiplier = vertical.widthMultiplier = Mathf.Lerp(1.4f, 0.12f, progress);
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
