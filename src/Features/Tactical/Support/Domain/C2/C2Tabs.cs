namespace BoscaliSummer.Modules.Support.Domain.C2
{
    internal static class C2Tabs
    {
        public static bool KeyAllowed(bool pointerOverPage, bool fullScreenOpen, bool textFieldFocused) =>
            (pointerOverPage || fullScreenOpen) && !textFieldFocused;
    }
}
