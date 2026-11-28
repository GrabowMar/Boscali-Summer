using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.QoL.Runtime;

namespace BoscaliSummer.Features.QoL
{
    internal sealed class QoLModule : IModule
    {
        private static readonly ModuleMetadata Module = new ModuleMetadata("qol", "Quality of life");

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Array.Empty<Type>();

        public void Install(ModuleContext context)
        {
            ObservationManager observations = context.AddSceneService<ObservationManager>(54);
            observations.Configure(context.Settings.QoL);
            context.AddService<IObservationSource>(observations);
            context.AddClientSetting("FLIGHT AIDS", "CAMERA MARKS",
                "MARK KEY marks what the camera looks at as a map observation for your side.", context.Settings.QoL.ObservationEnabled);
            context.AddClientKey("MARK KEY", "Marks what the camera looks at (CAMERA MARKS on).", context.Settings.QoL.MarkCameraKey, false);
            context.Logger.LogInfo("CameraObservation=" + NativeCamera.Available);
        }
    }
}
