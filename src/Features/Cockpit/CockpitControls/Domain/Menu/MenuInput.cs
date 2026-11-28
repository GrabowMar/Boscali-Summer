namespace BoscaliSummer.Features.CockpitControls.Domain.Menu
{
    internal enum MenuMode : byte { Hold, Latched }

    internal enum MenuDevice : byte { Mouse, Key, Pad }

    internal enum PressSource : byte { None, Lmb, Enter, Space, Pad, Digit }

    internal struct MenuInput
    {
        public float Time;

        public bool CHeld;

        public bool CanOpen;

        public float DeltaX, DeltaY;

        public float PointerX, PointerY;

        public bool PointerMoved;

        public int Digit;

        public bool Left, Right, Up, Down;

        public bool FromPad;
        public bool Press;
        public PressSource PressSource;
        public bool Back;

        public bool PadBack;

        public int Wheel;
        public bool Rmb, Lmb, Esc;
        public bool LmbHeld, EnterHeld, SpaceHeld, PadAHeld;

        public int DigitHeld;

        public float StickX, StickY;

        public static MenuInput Idle(float time) => new MenuInput { Time = time, Digit = -1, DigitHeld = -1 };
    }

    internal enum MenuCommandKind : byte { Execute, Close, Back, Pulse }

    internal readonly struct MenuCommand
    {
        public MenuCommand(MenuCommandKind kind, MenuRow row = null) { Kind = kind; Row = row; }
        public MenuCommandKind Kind { get; }

        public MenuRow Row { get; }
    }
}
