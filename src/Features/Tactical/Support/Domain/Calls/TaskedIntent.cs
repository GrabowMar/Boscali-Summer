namespace BoscaliSummer.Features.Support.Domain.Calls
{
    internal sealed class TaskedIntent
    {
        private int postId, mirrorGeneration, callGeneration;
        private float armedAt;

        public int PostId => postId;

        public ArmStep Press(int post, int mirrorGen, int callGen, float now)
        {
            if (post <= 0) { Clear(); return ArmStep.Armed; }
            if (postId == post && mirrorGeneration == mirrorGen && callGeneration == callGen && now - armedAt <= ArmState.ArmSeconds)
            {
                Clear();
                return ArmStep.Fire;
            }
            postId = post; mirrorGeneration = mirrorGen; callGeneration = callGen; armedAt = now;
            return ArmStep.Armed;
        }

        public bool Tick(float now)
        {
            if (postId == 0 || now - armedAt <= ArmState.ArmSeconds) return false;
            Clear();
            return true;
        }

        public bool Revalidate(int mirrorGen, int callGen)
        {
            if (postId == 0 || (mirrorGeneration == mirrorGen && callGeneration == callGen)) return false;
            Clear();
            return true;
        }

        public void Clear() { postId = 0; mirrorGeneration = callGeneration = 0; }
    }
}
