using BepInEx.Logging;

namespace BoscaliSummer.Core.Diagnostics
{
    internal static class ModLog
    {
        // A source that is not registered with BepInEx: it forwards to the plugin's real one with the
        // standard tag, so the 800-odd existing ManualLogSource call sites are standardised without edits.
        public static ManualLogSource For(ManualLogSource root, string tag)
        {
            var source = new ManualLogSource(root.SourceName + "/" + tag);
            source.LogEvent += (_, e) => root.Log(e.Level, LogTag.Format(tag, e.Data?.ToString()));
            return source;
        }
    }
}
