namespace BoscaliSummer.Core.Contracts
{
    internal enum BoardLayout { Wide, Stack }

    internal enum BoardDeclutter { Full, Lean, Minimal }

    internal enum BoardScopeMode : byte { Manual = 0, Off = 1, Auto = 2 }

    internal enum BoardPage { Threat, Shot, MissileCam, Approach, Wing, Strike, Dock, Objective, Systems, Cargo }

    internal interface ITacBoardSettings
    {
        bool Enabled { get; set; }
        BoardLayout Layout { get; set; }

        float Scale { get; set; }

        float Shade { get; set; }

        BoardDeclutter Declutter { get; set; }
        BoardScopeMode ScopeMode { get; set; }

        bool ShowStores { get; set; }

        bool PageMissileCam { get; set; }
        bool ShowLamps { get; set; }
        bool ShowGauges { get; set; }
        bool ShowTicker { get; set; }

        bool ShowSystems { get; set; }

        bool Sway { get; set; }

        bool Corners { get; set; }

        bool CentreAlerts { get; set; }

        bool ArPath { get; set; }

        bool ArDomes { get; set; }

        bool ArMissiles { get; set; }

        bool ArBeacons { get; set; }

        bool HudFx { get; set; }

        bool Brow { get; set; }

        bool Arcs { get; set; }

        bool Boot { get; set; }

        bool Reactive { get; set; }

        float VisorSound { get; set; }

        float TextEdge { get; set; }

        void ResetToDefaults();
    }
}
