namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class MissileCam
    {
        public static bool IsOwnMissileView(out Aircraft own, out Missile missile)
        {
            own = null;
            missile = null;
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            Aircraft candidate = hud != null ? hud.aircraft : null;
            if (cam == null || candidate == null || candidate.disabled || candidate.HasEjected() || candidate.Player == null || !candidate.Player.IsLocalPlayer) return false;
            if (!(cam.followingUnit is Missile followed) || followed.disabled || followed.owner != candidate) return false;
            if (cam.currentState != cam.orbitState) return false;
            own = candidate;
            missile = followed;
            return true;
        }
    }
}
