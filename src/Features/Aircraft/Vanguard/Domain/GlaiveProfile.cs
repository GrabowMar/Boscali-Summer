using System;
using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal enum GlaivePhase : byte { Launch, Ingress, Orbit, Depart }

    internal static class GlaiveProfile
    {
        public const float LaunchSeconds = 3f;
        public const float CruiseSpeed = 90f;
        public const float OrbitRadius = 450f;
        public const float OrbitHeight = 350f;
        public const float MinOrbitAgl = 150f;
        public const float CaptureRange = 900f;
        public const float Lookahead = 250f;
        public const float SlideSpeed = 60f;
        public const float HandOffShown = 50f;
        public const float Reach = 350f;
        public const float GunRange = 900f;
        public const float RetireHeight = 35f;
        public const float Endurance = 210f;
        public const float SurveyRadius = 3800f;
        public const float SurveyInterval = 1.5f;
        public const int SurveyCap = 24;
        public const float DesignationRange = 2200f;
        public const float ShotInterval = .2f;
        public const float BurstPeriod = 3f;
        public const float BurstLength = 1f;
        public const int Rounds = 240;
        public const float RecoilImpulse = 12f;
        public const float AimRate = 55f;
        public const float OrbitBank = 30f;
        public const float BankRate = 25f;
        public const float YawMin = -170f, YawMax = -10f;
        public const float PitchMin = -30f, PitchMax = 80f;

        public static float Height(float range) => Mathf.Clamp(range*.04f,OrbitHeight,1500f);
        public static bool Capture(float range,float agl,float age,float speed) =>
            age > LaunchSeconds+2f && range < CaptureRange && agl > 70f && speed > 45f && speed < 160f;

        public static bool Burst(float onStation) => onStation >= 1f && (onStation-1f)%BurstPeriod < BurstLength;

        public static bool CanFire(float distance,float heightBelow,float speed,float alignment) =>
            distance > 20f && distance <= GunRange && heightBelow > 30f && speed >= 45f && speed <= 150f && alignment >= .998f;
        public static bool Retire(float onStation) => onStation >= Endurance;
        public static bool MaySurvey(float flatRangeSquared, bool vehicle, bool ship) =>
            (vehicle || ship) && flatRangeSquared <= SurveyRadius * SurveyRadius;

        public static bool RetiredMount(string key) => key != null &&
            (key == VanguardKeys.Glaive2A || key.StartsWith(VanguardKeys.Glaive2A + "_", StringComparison.Ordinal));

        public static string SpectreMount(string retired) =>
            RetiredMount(retired) ? VanguardKeys.Glaive2S + retired.Substring(VanguardKeys.Glaive2A.Length) : null;
        public static bool Crashing(float agl,float age) => age > 5f && agl <= RetireHeight;
        public static float Throttle(float speed) => Mathf.Clamp(.4f+(CruiseSpeed-speed)*.025f,0f,1f);
        public static float Bank(GlaivePhase phase) => phase == GlaivePhase.Orbit ? OrbitBank : 0f;

        public static Vector3 OrbitOffset(Vector3 radial,Vector3 forward)
        {
            radial.y=0f; forward.y=0f;
            float radius=radial.magnitude;
            Vector3 normal=radius > 1f ? radial/radius : (forward.sqrMagnitude > .01f ? forward.normalized : Vector3.forward);
            Vector3 tangent=new Vector3(-normal.z,0f,normal.x);
            float correction=Mathf.Clamp((OrbitRadius-radius)/OrbitRadius,-1f,1f);
            return (tangent+normal*correction).normalized*Lookahead;
        }

        public static Vector3 SlideStep(Vector3 toObjective,float dt)
        {
            Vector3 flat=Vector3.ClampMagnitude(new Vector3(toObjective.x,0f,toObjective.z),SlideSpeed*dt);
            return new Vector3(flat.x,toObjective.y,flat.z);
        }

        public static Vector2 GunAngles(Vector3 local) => new Vector2(Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg,
            Mathf.Atan2(-local.y,new Vector2(local.x,local.z).magnitude)*Mathf.Rad2Deg);

        public static Vector3 Barrel(float yaw,float pitch)
        {
            float y=yaw*Mathf.Deg2Rad, p=pitch*Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(p)*Mathf.Sin(y),-Mathf.Sin(p),Mathf.Cos(p)*Mathf.Cos(y));
        }
        public static Vector2 ClampGun(Vector2 angles) =>
            new Vector2(Mathf.Clamp(angles.x,YawMin,YawMax),Mathf.Clamp(angles.y,PitchMin,PitchMax));

        public static string HudText(GlaivePhase phase,int roundsLeft,float slide)
        {
            switch (phase)
            {
                case GlaivePhase.Depart: return roundsLeft <= 0 ? "SPECTRE WINCHESTER" : "SPECTRE OFF STATION";
                case GlaivePhase.Orbit: return slide >= HandOffShown ? HandOffText(slide) : "SPECTRE IN ORBIT";
                default: return "SPECTRE INBOUND";
            }
        }

        private static readonly string[] HandOff = new string[1000];
        private static string HandOffText(float slide)
        {
            int tenths = Mathf.RoundToInt(slide / 100f);
            return tenths >= 0 && tenths < HandOff.Length ? HandOff[tenths] ??= "HAND-OFF " + Km(tenths * 100f) : "HAND-OFF " + Km(slide);
        }

        public static string Km(float metres) => (metres/1000f).ToString("0.0",CultureInfo.InvariantCulture) + " km";
    }
}
