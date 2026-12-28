using System;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// Checked, read-only description of one module: id, name and texts for the mission-start prompt, dependencies, and whether
/// it changes the battlefield.
/// </summary>
internal sealed class ModuleMetadata
{
    public string Id { get; }
    public string DisplayName { get; }
    public string Summary { get; }
    public string Description { get; }
    public bool AffectsBattlefield { get; }
    public string[] Dependencies { get; }

    public ModuleMetadata(string id, string displayName, params string[] dependencies)
        : this(id, displayName, displayName, displayName, false, dependencies) { }

    public ModuleMetadata(
        string id,
        string displayName,
        string summary,
        string description,
        bool affectsBattlefield,
        params string[] dependencies)
    {
        if (!ModuleId.IsValid(id))
            throw new ArgumentException("Module IDs must use lowercase letters, digits, and single hyphens.", nameof(id));
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("A module display name is required.", nameof(displayName));

        Id = id;
        DisplayName = displayName;
        Summary = string.IsNullOrWhiteSpace(summary) ? displayName : summary;
        Description = string.IsNullOrWhiteSpace(description) ? displayName : description;
        AffectsBattlefield = affectsBattlefield;
        Dependencies = dependencies == null
            ? Array.Empty<string>()
            : (string[])dependencies.Clone();

        for (int i = 0; i < Dependencies.Length; i++)
        {
            string dependency = Dependencies[i];
            if (!ModuleId.IsValid(dependency))
                throw new ArgumentException("Module dependency IDs must be valid module IDs.", nameof(dependencies));
            if (string.Equals(dependency, Id, StringComparison.Ordinal))
                throw new ArgumentException("A module cannot depend on itself.", nameof(dependencies));
        }
    }
}

internal static class ModuleId
{
    public static bool IsValid(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 48 || value[0] == '-' || value[value.Length - 1] == '-')
            return false;

        bool previousHyphen = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool hyphen = c == '-';
            if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && !hyphen)
                return false;
            if (hyphen && previousHyphen) return false;
            previousHyphen = hyphen;
        }
        return true;
    }
}
