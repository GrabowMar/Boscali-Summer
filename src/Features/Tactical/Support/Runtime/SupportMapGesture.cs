using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class SupportMapGesture
    {
        private int? completedFrame;

        private float pressX = float.NaN;
        private float pressY = float.NaN;

        public bool Armed => MapPicker.IsOwner(MapPicker.Support);

        public bool TryArm(string prompt)
        {
            if (!MapPicker.TryArm(MapPicker.Support, MapPicker.GestureRight, prompt)) return false;
            completedFrame = null;
            ClearPress();
            return true;
        }

        public void Complete(int frame) => completedFrame = frame;

        public void NotePointerDown(float screenX, float screenY)
        {
            pressX = screenX;
            pressY = screenY;
        }

        public bool ReleasedAsClick(float screenX, float screenY, float slopPixels)
        {
            if (float.IsNaN(pressX) || float.IsNaN(pressY)) return false;
            float dx = screenX - pressX;
            float dy = screenY - pressY;
            return dx * dx + dy * dy <= slopPixels * slopPixels;
        }

        public void Advance(int frame)
        {
            if (completedFrame.HasValue && completedFrame.Value != frame) Reset();
        }

        public void Reset()
        {
            completedFrame = null;
            ClearPress();
            MapPicker.Disarm(MapPicker.Support);
        }

        private void ClearPress()
        {
            pressX = float.NaN;
            pressY = float.NaN;
        }
    }
}
