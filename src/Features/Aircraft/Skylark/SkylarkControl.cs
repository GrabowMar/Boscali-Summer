using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Features.Skylark
{
    internal sealed class SkylarkControl : MonoBehaviour, ISkylarkControl, ISceneService
    {
        private Aircraft cached;
        private SkylarkDrive drive;
        private SkylarkFlightMode vector;
        private SkylarkMast mast;
        private int battery = -1;
        private string batteryText = "";
        private static readonly string[] Flags = { "", " HEAVY", " BOOST", " DRY" };

        public void ResetForScene()
        {
            cached = null;
            FansHeld = false;
        }

        private bool Local()
        {
            if (!GameManager.GetLocalAircraft(out Aircraft mine) || mine == null || mine.disabled || mine.definition == null || mine.definition.jsonKey != SkylarkTemplate.Key)
                return false;
            if (mine != cached)
            {
                cached = mine;
                drive = mine.GetComponent<SkylarkDrive>();
                vector = mine.GetComponent<SkylarkFlightMode>();
                mast = mine.GetComponent<SkylarkMast>();
            }
            return drive != null && vector != null;
        }

        public bool Active => Local();
        public int Drive => Local() ? (int)drive.Mode : 0;
        public int Vector => Local() ? (int)vector.Mode : 0;
        public bool MastDeployed => Local() && mast != null && mast.Deployed;

        public string Battery
        {
            get
            {
                if (!Local()) return "";

                int percent = Mathf.RoundToInt(drive.Charge * 100f), flag = drive.Dry ? 3 : drive.Boost ? 2 : drive.Heavy ? 1 : 0, key = percent * 4 + flag;
                if (key != battery) { battery = key; batteryText = "BAT " + percent + "%" + Flags[flag]; }
                return batteryText;
            }
        }

        public void SetDrive(int mode)
        {
            if (!Local() || mode < 0 || mode > (int)DriveMode.Hybrid) return;
            if (mode == (int)DriveMode.Ev && (drive.Dry || drive.Charge <= SkylarkDrive.Floor)) { Say("EV: BATTERY LOW"); return; }
            SkylarkNet.Request(cached, SkylarkNet.DriveAction, (byte)mode);
        }

        public void SetVector(int mode)
        {
            if (Local() && mode >= 0 && mode <= (int)VectorMode.Plane) vector.Request((VectorMode)mode);
        }

        public bool AutopilotOwnsFans { get => FansHeld; set => FansHeld = value; }

        internal static bool FansHeld;

        public void ToggleMast()
        {
            if (Local() && mast != null) mast.Request(!mast.Deployed);
        }

        internal static void Say(string text, float seconds = 4f)
        {
            AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
            if (report != null) report.ReportText(text, seconds);
        }
    }
}
