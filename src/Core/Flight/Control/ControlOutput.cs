namespace BoscaliSummer.Core.Flight.Control
{
    internal struct ControlOutput
    {
        public float Pitch, Roll, Yaw, Throttle, Brake;

        public float Aux;

        public bool Airbrake;
    }
}
