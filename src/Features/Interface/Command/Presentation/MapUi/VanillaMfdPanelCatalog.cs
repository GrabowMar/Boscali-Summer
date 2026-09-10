namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal enum VanillaMfdPanelId
    {
        Unknown,
        Bdf,
        Map,
        Pala,
        Tgt,
        Mis,
    }

    internal static class VanillaMfdPanelCatalog
    {
        public static string Label(VanillaMfdPanelId id)
        {
            switch (id)
            {
                case VanillaMfdPanelId.Bdf: return "FAC";
                case VanillaMfdPanelId.Map: return "MAP";
                case VanillaMfdPanelId.Pala: return "PALA";
                case VanillaMfdPanelId.Tgt: return "TGT";
                case VanillaMfdPanelId.Mis: return "MIS";
                default: return "MFD";
            }
        }
    }
}
