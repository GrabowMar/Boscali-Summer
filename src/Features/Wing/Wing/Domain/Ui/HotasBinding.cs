using System;
using System.Globalization;

namespace BoscaliSummer.Features.Wing.Domain.Ui
{
    internal struct HotasBinding
    {
        public string Device;
        public int Button;

        public static bool IsUnbound(string text) => string.IsNullOrWhiteSpace(text);

        public static bool TryParse(string text, out HotasBinding binding)
        {
            binding = default;
            if (IsUnbound(text)) return false;
            int colon = text.LastIndexOf(':');
            if (colon <= 0 || colon == text.Length - 1) return false;
            string device = text.Substring(0, colon).Trim();
            if (device.Length == 0) return false;
            if (!int.TryParse(text.Substring(colon + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int button) || button < 1)
                return false;
            binding = new HotasBinding
            {
                Device = string.Equals(device, "any", StringComparison.OrdinalIgnoreCase) ? null : device,
                Button = button,
            };
            return true;
        }

        public bool Matches(string deviceName) =>
            Device == null || (deviceName != null && deviceName.IndexOf(Device, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
