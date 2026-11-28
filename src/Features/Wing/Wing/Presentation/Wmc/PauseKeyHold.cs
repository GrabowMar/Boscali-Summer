using UnityEngine;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class PauseKeyHold
    {
        private const string Owner = "wing.wmc";
        private static readonly KeyHold hold = new KeyHold();

        public static void Set(int owner, bool on, bool now = false)
        {
            hold.Set(owner, on, Time.frameCount, now);
            Apply();
        }

        public static void ReleaseAll()
        {
            hold.Clear();
            Apply();
        }

        public static void Tick() => Apply();

        private static void Apply() => Core.Ui.PauseKey.Hold(Owner, hold.Held(Time.frameCount));
    }
}
