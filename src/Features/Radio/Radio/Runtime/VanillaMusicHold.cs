namespace BoscaliSummer.Features.Radio.Runtime
{
    internal sealed class VanillaMusicHold
    {
        private bool receiver;
        private bool deck;

        public bool Held => receiver || deck;

        public void EngageReceiver() => receiver = true;

        public void ReleaseReceiver() => receiver = false;

        public void SetDeckEngaged(bool engaged) => deck = engaged;

        public void Reset()
        {
            receiver = false;
            deck = false;
        }
    }
}
