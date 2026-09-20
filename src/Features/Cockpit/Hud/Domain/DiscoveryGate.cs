namespace BoscaliSummer.Features.Hud.Domain
{
    internal struct DiscoveryGate
    {
        private int aircraft, manager;
        private bool done;

        public bool Needs(int aircraftId, int managerId)
        {
            if (aircraftId != 0 && aircraftId != aircraft) { aircraft = aircraftId; done = false; }
            if (managerId != 0 && managerId != manager) { manager = managerId; done = false; }
            if (done) return false;
            done = true;
            return true;
        }

        public void Reset()
        {
            aircraft = manager = 0;
            done = false;
        }
    }
}
