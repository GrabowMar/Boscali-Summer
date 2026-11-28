namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal sealed class ConfirmGate
    {
        public const float Window = 3f;
        private string armed;
        private float until = float.NegativeInfinity;

        public bool Press(string target, float now)
        {
            if (armed != null && armed == target && now <= until)
            {
                armed = null;
                until = float.NegativeInfinity;
                return true;
            }
            armed = target;
            until = now + Window;
            return false;
        }

        public bool IsArmed(string target, float now) => armed != null && armed == target && now <= until;
    }
}
