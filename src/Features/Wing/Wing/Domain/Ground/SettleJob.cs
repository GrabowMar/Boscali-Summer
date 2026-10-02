using System;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal enum SettleTask : byte { Hold, Cargo, Rescue }

    [Flags]
    internal enum SettleAction : byte { None = 0, FireCargo = 1, TakeOff = 2 }

    internal sealed class SettleJob
    {
        public static float CargoDelay = 2f, CargoWait = 8f, RescueWait = 90f;

        public readonly SettleTask Task;
        private bool done;

        public SettleJob(SettleTask task) => Task = task;

        public bool Fired { get; private set; }

        public float DownTotal { get; private set; }

        public SettleAction Step(SettlePhase phase, float dt, bool rescued)
        {
            if (done || Task == SettleTask.Hold) return SettleAction.None;

            if (Task == SettleTask.Rescue && rescued && phase != SettlePhase.Down)
            {
                done = true;
                return SettleAction.TakeOff;
            }
            if (phase != SettlePhase.Down) return SettleAction.None;
            DownTotal += dt;
            SettleAction act = SettleAction.None;
            if (Task == SettleTask.Cargo)
            {
                if (!Fired && DownTotal >= CargoDelay - 1e-4f)
                {
                    Fired = true;
                    act |= SettleAction.FireCargo;
                }
                if (Fired && DownTotal >= CargoDelay + CargoWait - 1e-4f) act |= SettleAction.TakeOff;
            }
            else if (rescued || DownTotal >= RescueWait - 1e-4f) act |= SettleAction.TakeOff;
            if ((act & SettleAction.TakeOff) != 0) done = true;
            return act;
        }
    }
}
