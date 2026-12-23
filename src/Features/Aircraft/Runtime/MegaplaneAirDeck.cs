using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The stern air deck: cranes under the roof carry two stored fighters over a floor hatch and lower them through the belly;
// a car on rails out of the open ramp catches them again. MegaplaneBay decides, this only moves: every host runs the same table
// from the berth states it was sent, so nothing but those states crosses the network.
internal sealed class MegaplaneAirDeck : MonoBehaviour
{
    private const float HatchOuter = 90f, HatchInner = 180f, BellyTurn = 95f, ArmTurn = 50f, ClawTurn = 65f;
    private const float MastTop = 7.02f, YokeTop = .45f, MastDrawn = .25f;

    private enum Job { None, Launch, Prepare, Recover }

    private readonly struct Part
    {
        private readonly Transform t;
        private readonly Vector3 rest;
        internal Part(Transform t) { this.t = t; rest = t != null ? t.localPosition : Vector3.zero; }
        internal void Move(float up, float ahead) { if (t != null) t.localPosition = rest + new Vector3(0f, up, ahead); }
        // Degrees about the ship's long axis, as the model's own scripts count them.
        internal void Roll(float degrees) { if (t != null) t.localRotation = Quaternion.AngleAxis(-degrees, Vector3.forward); }
        internal void Pitch(float radians) { if (t != null) t.localRotation = Quaternion.AngleAxis(-radians * Mathf.Rad2Deg, Vector3.right); }
        internal void Stretch(float k) { if (t != null) t.localScale = new Vector3(1f, k, 1f); }
    }

    private readonly Part[] arms = new Part[2], outer = new Part[2], inner = new Part[2], belly = new Part[2], booms = new Part[2],
        lines = new Part[2], masts = new Part[2], yokes = new Part[2], claws = new Part[4];
    private readonly Transform[] slots = new Transform[2];
    private readonly Vector3[] slotRest = new Vector3[2];
    private Part car;
    private Aircraft aircraft;
    private MegaplaneBay bay;
    private MegaplaneRamp ramp;
    private Job job;
    private int berth;
    private float clock;
    private bool cached;
    private AudioSource motor;
    private float motorVolume;
    private AirDeckPose last = AirDeckPose.Rest;
    private bool moving;

    internal bool Working => job != Job.None;
    internal float HatchOpen { get; private set; }
    internal bool Open => job != Job.None || ramp != null && ramp.Open > .05f;
    internal bool WantsRamp => job == Job.Prepare || job == Job.Recover && clock < AirDeckMotion.RampFree;

    internal bool Hanging(int slot) => On(Job.Launch, slot) && clock >= AirDeckMotion.Drop;
    internal bool Waiting(int slot) => On(Job.Prepare, slot) && clock >= AirDeckMotion.PrepareEnd;
    internal bool Stowed(int slot) => On(Job.Recover, slot) && clock >= AirDeckMotion.RecoverEnd;
    private bool On(Job which, int slot) => job == which && slot == MegaplaneBay.Cells + berth;

    private void Cache()
    {
        if (cached) return;
        cached = true;
        aircraft = GetComponent<Aircraft>();
        bay = GetComponent<MegaplaneBay>();
        ramp = GetComponent<MegaplaneRamp>();
        var all = new Dictionary<string, Transform>();
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (!all.ContainsKey(t.name)) all.Add(t.name, t);
        Part Find(string name) => new Part(all.TryGetValue(name, out Transform t) ? t : null);
        car = Find("AirDeck_Car");
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "L" : "R";
            arms[i] = Find("AirDeck_CarArm_" + side);
            outer[i] = Find("AirDeck_Hatch_" + side + "O");
            inner[i] = Find("AirDeck_Hatch_" + side + "I");
            belly[i] = Find("BayDoor_" + side);
            booms[i] = Find("AirDeck_Boom_" + (i + 1));
            lines[i] = Find("AirDeck_Line_" + (i + 1));
            masts[i] = Find("AirDeck_Mast_" + (i + 1));
            yokes[i] = Find("AirDeck_Yoke_" + (i + 1));
            claws[2 * i] = Find("AirDeck_Claw_" + (i + 1) + "L");
            claws[2 * i + 1] = Find("AirDeck_Claw_" + (i + 1) + "R");
            if (all.TryGetValue("FighterSlot_" + MegaplaneBayTemplate.SternSlots[i], out slots[i])) slotRest[i] = slots[i].localPosition;
        }
    }

    // Everything back to where it lies when nothing moves: a fresh fit, or an empty deck.
    internal void Stow()
    {
        Cache();
        job = Job.None;
        clock = 0f;
        for (int i = 0; i < 2; i++) Pose(AirDeckPose.Rest, i, false);
    }

    // A wreck, or a deck that is no longer fitted, is never stepped again: its motor falls silent and the ramp is let go.
    internal void Halt()
    {
        job = Job.None;
        moving = false;
        if (motor != null && motor.isPlaying) motor.Stop();
    }

    internal void Step(float dt)
    {
        Hum(moving, dt);
        moving = false;
        int state = 0;
        if (job == Job.None)
        {
            for (int i = 0; i < 2 && job == Job.None; i++)
            {
                state = bay.State[MegaplaneBay.Cells + i];
                job = state == 1 ? Job.Launch : state == 3 ? Job.Prepare : state == 4 ? Job.Recover : Job.None;
                berth = i;
            }
            clock = 0f;
            if (job == Job.None) return;
        }
        else state = bay.State[MegaplaneBay.Cells + berth];

        float end = job == Job.Launch ? AirDeckMotion.LaunchEnd : job == Job.Prepare ? AirDeckMotion.PrepareEnd : AirDeckMotion.RecoverEnd;
        bool back = false;
        switch (job)
        {
            case Job.Launch:                            // holds the fighter under the belly until it may fall; called off, it winds back up
                back = state == 0;
                if (state == 1) end = AirDeckMotion.Drop;
                break;
            case Job.Prepare:
                if (state == 4) { job = Job.Recover; clock = 0f; end = AirDeckMotion.RecoverEnd; }
                else if (state == 3 && ramp != null && ramp.Open < 1f) dt = 0f;
                back = state != 3 && state != 4;
                break;
        }
        clock = back ? clock - dt : Mathf.Min(Mathf.Max(clock, end), clock + dt);
        if (back ? clock <= 0f : clock >= end && (job == Job.Launch && state != 1 || job == Job.Recover && state != 4))
        {
            Stow();
            return;
        }
        AirDeckFighter fighter = AirDeckFighter.Of(bay.SlotFighterKey[MegaplaneBay.Cells + berth]);
        AirDeckPose now = job == Job.Launch ? AirDeckMotion.Launch(clock) : job == Job.Prepare ? AirDeckMotion.Prepare(clock) : AirDeckMotion.Recover(clock, fighter);
        // While a fighter comes in, its slot marks the catch at the end of the rails: that is what it flies to.
        if (job == Job.Prepare && !back) { Pose(now, berth, false); now.Car = AirDeckMotion.Catch; Hold(now, berth, true, fighter); }
        else Pose(now, berth, job == Job.Recover && clock < AirDeckMotion.Grip);
    }

    private void Pose(in AirDeckPose now, int which, bool onCar)
    {
        HatchOpen = now.Hatch;
        moving |= now.Hatch != last.Hatch || now.Belly != last.Belly || now.Boom != last.Boom || now.Car != last.Car || now.Line != last.Line || now.Spine != last.Spine;
        // Twenty tonnes taken or let go are felt all through the ship.
        if (job != Job.None && now.Claw > .5f != last.Claw > .5f) aircraft.ShakeAircraft(.3f, .1f);
        last = now;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            arms[i].Roll(-side * ArmTurn * now.Arms);
            outer[i].Roll(side * HatchOuter * now.Hatch);
            inner[i].Roll(-side * HatchInner * now.Hatch);
            belly[i].Roll(-side * BellyTurn * now.Belly);
            claws[2 * which + i].Roll(-side * ClawTurn * (1f - now.Claw));
            float slide = AirDeckMotion.Reach * (i + 1) * now.Boom, tilt = AirDeckMotion.RampTurn * Mathf.Deg2Rad;
            booms[i].Move(slide * Mathf.Sin(tilt), -slide * Mathf.Cos(tilt));
        }
        (float height, float pitch) = AirDeckMotion.Ride(now.Car);
        car.Move(height - AirDeckMotion.Deck, now.Car - AirDeckMotion.Hub);
        car.Pitch(pitch);
        lines[which].Move(0f, AirDeckMotion.LineShift(which, now.Line));
        yokes[which].Move(now.Spine - AirDeckMotion.Stow, 0f);
        masts[which].Stretch((MastTop - now.Spine - YokeTop) / MastDrawn);
        Hold(now, which, onCar, AirDeckFighter.Of(bay != null ? bay.SlotFighterKey[MegaplaneBay.Cells + which] : null));
    }

    // The ramp's own motor, running for as long as anything on the deck moves.
    private void Hum(bool on, float dt)
    {
        if (motor == null)
        {
            BayDoor door = ramp != null ? ramp.Door : null;
            if (!on || GameManager.IsHeadless || door == null || door.doorAudioSource == null) return;
            var at = new GameObject("BS_AirDeckMotor");
            at.transform.SetParent(door.transform.parent, false);
            at.transform.position = transform.TransformPoint(new Vector3(0f, AirDeckMotion.Deck, AirDeckMotion.Hub));
            motor = MegaplaneStores.CopySound(door.doorAudioSource, at, 1f);
            motorVolume = motor.volume;
            motor.clip = door.openStartSound;
            motor.pitch = .85f;
            motor.loop = true;
            motor.volume = 0f;
        }
        motor.volume = Mathf.MoveTowards(motor.volume, on ? motorVolume : 0f, motorVolume * dt / .4f);
        if (on != motor.isPlaying && (on || motor.volume <= 0f)) { if (on) motor.Play(); else motor.Stop(); }
    }

    // The slot node lies on its crane's own line, so its frame reads in the ship's metres.
    private void Hold(in AirDeckPose now, int which, bool onCar, AirDeckFighter fighter)
    {
        if (slots[which] == null) return;
        (float station, float height, float pitch) = AirDeckMotion.Seat(now, which, onCar, fighter);
        slots[which].SetLocalPositionAndRotation(slotRest[which] + new Vector3(0f, height, station - AirDeckMotion.Berth(which)),
            Quaternion.AngleAxis(-pitch * Mathf.Rad2Deg, Vector3.right));
    }
}
