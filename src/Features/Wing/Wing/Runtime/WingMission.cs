using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal interface IWingService
    {
        string Name { get; }
        void Activate();
        void Deactivate();
        void Tick(float dt);
        void FixedTick(float dt);
    }

    [Flags]
    internal enum WingUpdates { None = 0, Frame = 1, Physics = 2 }
    internal enum WingMissionRole { Inactive, Client, Host }

    internal sealed class WingMission
    {
        private enum Phase { Activate, Frame, Physics, Late }

        private sealed class Service
        {
            public IWingService Value;
            public WingUpdates Updates;
            public bool HostOnly, Running, Faulted;
            public Action Late, Release;
        }

        private readonly List<Service> services = new List<Service>();
        private readonly List<Service> lateServices = new List<Service>();
        private readonly Action<string, Exception> report;
        public WingMissionRole Role { get; private set; }

        public WingMission(Action<string, Exception> report) => this.report = report;

        public void Register(IWingService service, WingUpdates updates, bool hostOnly = false,
            Action release = null, Action late = null)
        {
            var entry = new Service { Value = service, Updates = updates, HostOnly = hostOnly, Release = release, Late = late };
            services.Add(entry);
            if (late != null) lateServices.Add(entry);
            StartIfEligible(entry);
        }

        public void ChangeRole(WingMissionRole next)
        {
            if (Role == next) return;
            Role = next;
            for (int i = services.Count - 1; i >= 0; i--)
            {
                Service s = services[i];
                if (next == WingMissionRole.Inactive || (s.HostOnly && next != WingMissionRole.Host)) Stop(s);
                if (next == WingMissionRole.Inactive) s.Faulted = false;
            }
            if (next != WingMissionRole.Inactive)
                foreach (Service s in services) StartIfEligible(s);
        }

        private void StartIfEligible(Service s)
        {
            if (Role == WingMissionRole.Inactive || s.Running || s.Faulted || (s.HostOnly && Role != WingMissionRole.Host)) return;
            // A service may have acquired resources before its activation faults.
            s.Running = true;
            Run(s, Phase.Activate, 0f);
        }

        public void Tick(float dt) => Dispatch(WingUpdates.Frame, Phase.Frame, dt);
        public void FixedTick(float dt) => Dispatch(WingUpdates.Physics, Phase.Physics, dt);

        public void LateTick()
        {
            foreach (Service s in lateServices)
                if (s.Running) Run(s, Phase.Late, 0f);
        }

        private void Dispatch(WingUpdates updates, Phase phase, float dt)
        {
            if (Role == WingMissionRole.Inactive) return;
            foreach (Service s in services)
                if (s.Running && (s.Updates & updates) != 0) Run(s, phase, dt);
        }

        private void Run(Service s, Phase phase, float dt)
        {
            try
            {
                switch (phase)
                {
                    case Phase.Activate: s.Value.Activate(); break;
                    case Phase.Frame: s.Value.Tick(dt); break;
                    case Phase.Physics: s.Value.FixedTick(dt); break;
                    case Phase.Late: s.Late(); break;
                }
            }
            catch (Exception e)
            {
                s.Faulted = true;
                report(s.Value.Name + " failed during " + phase, e);
                Stop(s);
            }
        }

        private void Stop(Service s)
        {
            if (!s.Running) return;
            s.Running = false;
            try { s.Value.Deactivate(); }
            catch (Exception e) { report(s.Value.Name + " failed during deactivation", e); }
        }

        public void Release()
        {
            ChangeRole(WingMissionRole.Inactive);
            for (int i = services.Count - 1; i >= 0; i--)
            {
                Service s = services[i];
                try { s.Release?.Invoke(); }
                catch (Exception e) { report(s.Value.Name + " failed during release", e); }
            }
            services.Clear();
            lateServices.Clear();
        }
    }
}
