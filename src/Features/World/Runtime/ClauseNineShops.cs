using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// Her workshops below the hangar: machines that can be set to work on a piece, a weld, a print, the robot's arm, and the engine on the
// test stand. What they take from the generators goes through ClauseNineRooms.Shops.
internal sealed class ClauseNineShops : MonoBehaviour
{
    private const float ThrottleRate = .16f, ArmHeads = 60f;
    private static readonly float[] Throttle = { 0f, .3f, .6f, 1f };
    private static readonly Vector3 Seam = new Vector3(81.48f, -1.86f, 7.13f);

    private sealed class Job
    {
        internal float Seconds, Power, Left;
        internal string[] Results;
        internal int Done;
        internal Transform At;
        internal readonly ClauseNineRooms.Slip Slip = new ClauseNineRooms.Slip();
        internal bool Runs => Left > 0f;
        internal float Part => 1f - Left / Seconds;
    }

    private readonly List<Job> jobs = new List<Job>();
    private ClauseNineRooms rooms;
    private Job weld, robot;
    private Transform arm;
    private Quaternion armRest;
    private int notch;

    internal void Fit(ClauseNineRooms owner)
    {
        rooms = owner;
        ClauseNineMachines machines = owner.Machines;
        Job lathe = Machine("lathe", "TURN A BUSH", 40f, 11f, "clause-lathe", 1f, "machine_shop",
            "THE LATHE\nOne bush, and it fits. Nobody is more surprised than the lathe.", "THE LATHE\nOne more bush. There is a tin of them now, each a little better than the last.");
        machines.Turn("lathe", () => lathe.Runs ? 620f : 0f);
        Machine("mill", "MILL A BRACKET", 35f, 9f, "clause-lathe", 1.35f, "machine_shop",
            "THE MILL\nA bracket, for a pod that was never made for this aircraft.\nNow it was.", "THE MILL\nThe same bracket for the other wing. A mirror image, this time.");
        Machine("drill", "DRILL THE PLATE", 12f, 2f, "clause-drill", 1f, "machine_shop", "THE DRILL\nFour holes, in line as long as one does not look for long.");
        Machine("grinder", "GRIND AN EDGE", 8f, 2f, "clause-grinder", 1f, "machine_shop", "THE GRINDER\nA chisel one could shave with.\nDo not.");
        Machine("press", "PRESS THE BEARING OUT", 2.2f, 6f, "clause-press", 1f, "machine_shop", "THE PRESS\nTwelve tonnes ask politely. The bearing comes out.");
        Machine("printer", "PRINT A PART", 75f, 8f, "clause-servo", 1.3f, "machine_shop",
            "THE PRINTER\nA latch for a Cricket's cowling, still warm.\nThe old one lasted thirty years. Nobody promises that for this one.", "THE PRINTER\nA 46 millimetre spanner. It is plastic, it is orange, and nobody will ever lose it.");
        weld = Machine("weld", "WELD THE SEAM", 9f, 14f, "clause-weld", 1f, "machine_shop",
            "THE SEAM\nIt looks like a caterpillar.\nRao says a caterpillar holds.", "THE SEAM\nBetter. Two caterpillars, and they have met.");
        robot = Machine("robot", "LET THE ARM RUN", 9f, 3f, "clause-servo", .9f, "engine_shop", "THE ARM\nIt picks up nothing, carries it round, and puts it down with great care.\nIt used to build cars.");
        arm = Nearest(transform.Find("props/engine_shop"), "robot_arm", rooms.World(84.3f, 3.6f, 6.2f));
        if (arm != null) armRest = arm.localRotation;

        rooms.Work("test_engine", () => notch == Throttle.Length - 1 ? "SHUT THE ENGINE DOWN" : notch == 0 ? "RUN THE ENGINE UP" : "GIVE IT MORE", () =>
        {
            notch = (notch + 1) % Throttle.Length;
            return null;
        }, () =>
        {
            float speed = rooms.Screens.TestSpeed;
            return string.Join("\n", ClauseNinePlant.Row("Lever", 100f * Throttle[notch], "%"), ClauseNinePlant.Row("Turbine", 37500f * speed, "RPM"),
                ClauseNinePlant.Row("Exhaust", speed > .02f ? 190f + 450f * speed : 31f, "C"), ClauseNinePlant.Row("Gives", 560f * speed * speed, "KW"));
        });
        machines.Turn("test", () => 500f * rooms.Screens.TestSpeed);
        rooms.Sound.Hum("clause-test", rooms.World(91.4f, 11f, 7.4f), "engine_shop", () => rooms.Screens.TestSpeed > .01f ? .35f + .65f * rooms.Screens.TestSpeed : 0f, () => .35f + .75f * rooms.Screens.TestSpeed, 4f);
    }

    private Job Machine(string name, string prompt, float seconds, float power, string clip, float pitch, string places, params string[] results)
    {
        var job = new Job { Seconds = seconds, Power = power, Results = results, At = rooms.Place(name) };
        if (job.At == null) return job;
        jobs.Add(job);
        rooms.Offer(job.At, () => job.Runs ? "STOP THE MACHINE" : job.Slip.Or(rooms.Plant.Live ? prompt : "NO POWER"), () =>
        {
            if (job.Slip.Page) job.Slip.Clear();
            else if (job.Runs) job.Left = 0f;
            else if (rooms.Plant.Live) job.Left = seconds;
            else return;
            rooms.Sound.Play("clause-switch", job.At.position, .7f);
        }, () => job.Runs ? ClauseNinePlant.Row("Done", 100f * job.Part, "%") : null);
        rooms.Sound.Hum(clip, job.At.position, places, () => job.Runs ? .8f : 0f, () => job.Runs ? pitch : pitch * .5f);
        return job;
    }

    private static Transform Nearest(Transform room, string prop, Vector3 to)
    {
        Transform best = null;
        if (room == null) return null;
        foreach (Transform one in room)
            if (one.name == prop && (best == null || (one.position - to).sqrMagnitude < (best.position - to).sqrMagnitude)) best = one;
        return best;
    }

    private void Update()
    {
        if (rooms == null) return;
        bool live = rooms.Plant.Live;
        rooms.Shops = 0f;
        foreach (Job job in jobs)
        {
            if (!job.Runs) continue;
            job.Left -= Time.deltaTime;
            if (!live) job.Left = 0f;
            else if (job.Runs) rooms.Shops += job.Power;
            else
            {
                job.Slip.Say(job.Results[Math.Min(job.Done++, job.Results.Length - 1)]);
                rooms.Sound.Play("clause-switch", job.At.position, .7f);
            }
        }
        // An arc gutters, but slowly enough to look at.
        rooms.Light.Arc(Seam, weld.Runs ? .55f + .45f * Mathf.PerlinNoise(Time.time * 7f, 1f) : 0f);
        if (arm != null)        // round to one side, down to the other, home
            arm.localRotation = armRest * Quaternion.Euler(0f, robot.Runs ? ArmHeads * Mathf.Sin(robot.Part * 4f * Mathf.PI) * Mathf.SmoothStep(0f, 1f, 4f * Mathf.Min(robot.Part, 1f - robot.Part)) : 0f, 0f);
        rooms.Screens.TestSpeed = Mathf.MoveTowards(rooms.Screens.TestSpeed, live ? Throttle[notch] : 0f, ThrottleRate * Time.deltaTime);
        if (!live) notch = 0;
    }
}
