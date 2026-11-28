namespace BoscaliSummer.Core.Services
{
    internal static class ModuleServices
    {
        internal static ServiceRegistry Active { get; set; }

        internal static bool TryGet<T>(out T service) where T : class
        {
            if (Active != null) return Active.TryGet(out service);
            service = null;
            return false;
        }
    }
}
