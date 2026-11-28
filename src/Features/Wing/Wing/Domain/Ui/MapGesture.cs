namespace BoscaliSummer.Features.Wing.Domain.Ui
{
    internal sealed class MapGesture
    {
        public const float ClickSlopPixels = 8f;

        private float pressX = float.NaN;
        private float pressY = float.NaN;

        public void NotePointerDown(float screenX, float screenY)
        {
            pressX = screenX;
            pressY = screenY;
        }

        public bool ReleasedAsClick(float screenX, float screenY, float slopPixels = ClickSlopPixels)
        {
            if (float.IsNaN(pressX) || float.IsNaN(pressY)) return false;
            float dx = screenX - pressX;
            float dy = screenY - pressY;
            Clear();
            return dx * dx + dy * dy <= slopPixels * slopPixels;
        }

        public bool Moved(float screenX, float screenY, float slopPixels = ClickSlopPixels)
        {
            if (float.IsNaN(pressX) || float.IsNaN(pressY)) return false;
            float dx = screenX - pressX;
            float dy = screenY - pressY;
            return dx * dx + dy * dy > slopPixels * slopPixels;
        }

        public void Clear()
        {
            pressX = float.NaN;
            pressY = float.NaN;
        }
    }
}
