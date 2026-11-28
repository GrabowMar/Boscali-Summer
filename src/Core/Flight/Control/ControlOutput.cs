namespace BoscaliSummer.Core.Flight
{
    internal struct ControlOutput
    {
        public float Pitch, Roll, Yaw, Throttle, Brake;

        public float Aux;

        public bool Airbrake;
    }
}
