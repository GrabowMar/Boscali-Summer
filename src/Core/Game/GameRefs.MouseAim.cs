using System.Reflection;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static partial class GameRefs
{
    /// <summary>
    /// Private and guarded method lookups for the arcade mouse-aim flight controller: 3rd-person orbit camera updates and
    /// 3D cockpit HUD virtual-joystick rendering.
    /// </summary>
    internal static class MouseAimRefs
    {
        public static readonly MethodInfo CameraOrbitStateUpdateState = Reflect.TryMethod(
            typeof(CameraOrbitState), nameof(CameraOrbitState.UpdateState), new[] { typeof(CameraStateManager) });

        public static readonly MethodInfo PhysicalHudCenterSetVirtualJoystick = Reflect.TryMethod(
            typeof(PhysicalHUDCenter), nameof(PhysicalHUDCenter.SetVirtualJoystick), new[] { typeof(Vector3) });

        public static readonly MethodInfo PhysicalHudCenterUpdateFlightInstruments = Reflect.TryMethod(
            typeof(PhysicalHUDCenter), nameof(PhysicalHUDCenter.UpdateFlightInstruments),
            new[] { typeof(Aircraft), typeof(float), typeof(float) });
    }
}
