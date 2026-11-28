namespace BoscaliSummer.Core.Contracts.Scope
{
    internal enum WingState : byte { Form, Join, Engage, Defend, Winch, Rtb, Refit, Damaged, Ground, Land }

    internal struct WingBoardMember
    {
        public int Number;
        public string Name;
        public WingState State;
        public float X, Y;

        public float HeadingDeg;

        public bool HasSlot;
        public float SlotX, SlotY, SlotErrM;

        public float Fuel, Ammo;
        public bool Bingo, Joker;

        public bool Damaged;

        public bool HasHull;
        public float Hull;

        public bool HasField;
        public float FieldM;
        public string Field;

        public bool HasTarget;
        public float TargetBearingDeg, TargetRangeM;
        public string TargetName;

        public bool HasThreat;
        public float ThreatX, ThreatY, ThreatTtiS;
        public string ThreatSeeker, ThreatReply;
    }

    internal struct WingBoardAck
    {
        public string Who, Text;

        public float Id;
        public float AgeS;
        public bool Accepted;
    }

    internal struct WingBoardScope
    {
        public int Count;
        public WingBoardMember[] Members;

        public string Shape;
        public bool Engaged;
        public bool Client;
        public int AckCount;
        public WingBoardAck[] Acks;

        public bool HasAutopilot;
        public string ApText, ApSub;

        public float ApProgress;
    }
}
