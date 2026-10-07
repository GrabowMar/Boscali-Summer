namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed partial class VanguardFlight
    {
        private GlaiveDrone gunDrone;

        private void InitGunship(Unit requested, GlobalPosition aimpoint)
        {
            gunDrone = GlaiveDrone.Attach(missile);
            if (gunDrone != null) gunDrone.Configure(requested, aimpoint);
        }

        private void TickGunship()
        {
            if (gunDrone == null) Detonate();
            else gunDrone.TickHost();
        }
    }
}
