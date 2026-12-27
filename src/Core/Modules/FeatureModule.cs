using System;

namespace BoscaliSummer.Core.Modules;

internal abstract class FeatureModule
{
    private ModuleMetadata metadata;

    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public virtual string Summary => DisplayName;
    public virtual string Description => DisplayName;
    public virtual bool AffectsBattlefield => false;
    public virtual string[] Dependencies => Array.Empty<string>();
    public virtual bool ClientOnly => false;
    public virtual Type[] PatchTypes => Array.Empty<Type>();
    public virtual bool IsAvailable(SettingsRegistry settings) => true;
    public abstract void Install(ModuleContext ctx);

    public ModuleMetadata Metadata => metadata ??=
        new ModuleMetadata(Id, DisplayName, Summary, Description, AffectsBattlefield, Dependencies);
}
