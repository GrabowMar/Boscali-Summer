using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Modules.Cinematography.Runtime;
using UnityEngine;

namespace BoscaliSummer.Modules.Cinematography
{
    internal sealed class CinematographyModule : IModule
    {
        public ModuleMetadata Metadata => new ModuleMetadata("cinematography", "Scripted camera shots for filming with nomodkit");
        public Type[] PatchTypes => Array.Empty<Type>();
        public void Install(ModuleContext context)
        {
            if (!Application.isBatchMode) context.AddSceneService<CinematicDirector>(90);
        }
    }
}
