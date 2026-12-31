using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// What makes a home of the company's ship: chairs and beds, hot water, the galley, a cat, the ship's bell, and words to read wherever
// somebody has left some. What one does for fun is in ClauseNinePastimes.
internal sealed class ClauseNineHome : MonoBehaviour
{
    private const float Dawn = 6.5f, Dusk = 20.5f, SleepSeconds = 2.6f;
    private const float SeatUp = .75f, EyesUp = .72f, SeatReach = 1.9f;    // over the seat: what one looks at to sit down (some have high backs), and where the eyes are then
    private const float CatSeconds = 60f, PurrSeconds = 7f, WashSeconds = 60f, ShowerSeconds = 45f, ShowerReach = 5f, RipeSeconds = 90f, StoveKw = 12f, WasherKw = 4f;
    private const int Vines = 5;
    private static readonly WaitForSeconds Stroke = new WaitForSeconds(.55f), Pair = new WaitForSeconds(1.3f);

    private readonly List<(Transform Body, Transform At, ulong Places)> spots = new List<(Transform, Transform, ulong)>();    // where the cat sleeps
    private readonly ClauseNineGalley galley = new ClauseNineGalley();
    private ClauseNineRooms rooms;
    private Transform bell, shower;
    private int cat, ripe = Vines, halves = -1;
    private float catMoves, purrUntil, washLeft, showerLeft, ripens = RipeSeconds, listenUntil;
    private bool knows;     // the number of the safe

    internal void Fit(ClauseNineRooms owner)
    {
        rooms = owner;
        foreach (var text in ClauseNineTexts.Reading)
            rooms.Read(text.Key, text.Value.Prompt, text.Value.Pages, text.Key == "ledger" ? page => knows |= page == text.Value.Pages.Length - 1 : (Action<int>)null);
        foreach (var doing in ClauseNineTexts.Doings)
        {
            int said = rooms.Dice.Next(100);
            var (prompt, clip, lines) = doing.Value;
            rooms.Work(doing.Key, () => prompt, () => lines[said++ % lines.Length], null, clip);
        }
        Rest();
        Safe();
        Cat();
        Galley();
        Water();
        Instruments();
    }

    private void Rest()
    {
        float north = transform.eulerAngles.y;
        Transform seats = transform.Find("seat");
        if (seats == null) ModLog.WarnOnce("ClauseNineHome", "the map's bundle has no seats");
        else
            foreach (Transform seat in seats)
            {
                float yaw = seat.name.StartsWith("stool") ? float.NaN : seat.eulerAngles.y;
                Vector3 eyes = seat.position + Vector3.up * EyesUp;
                seat.position += Vector3.up * SeatUp;
                rooms.Offer(seat, () => OnFootState.Held ? null : "SIT DOWN", () => OnFootState.Hold(new OnFootHold(eyes, yaw)), null, SeatReach);
            }
        foreach (var (name, x, y, z, yaw) in ClauseNineLayout.Beds)
        {
            Vector3 eyes = rooms.World(x, y, z);
            rooms.Offer(name, () => OnFootState.Held ? null : ClauseNineRooms.Night ? "SLEEP UNTIL MORNING" : "SLEEP UNTIL NIGHTFALL", () =>
            {
                LevelInfo.i.SetTimeOfDay(ClauseNineRooms.Night ? Dawn : Dusk);
                OnFootState.Blink(SleepSeconds);
                OnFootState.Hold(new OnFootHold(eyes, north + yaw, "GET UP"));
            });
        }
        Vector3 lens = rooms.World(111.3f, 10.9f, 28.7f);
        rooms.Offer("telescope", () => OnFootState.Held ? null : "LOOK THROUGH THE TELESCOPE", () => OnFootState.Hold(new OnFootHold(lens, north - 70f, "STEP BACK", 7f)));
    }

    private void Safe()
    {
        int page = -1;
        rooms.Work("safe", () => page >= 0 ? page < ClauseNineTexts.InTheSafe.Length ? "LOOK INSIDE" : "SHUT THE SAFE" : knows ? "9 LEFT, 41 RIGHT, 1 LEFT" : "TRY THE SAFE", () =>
        {
            if (page < 0 && !knows) return ClauseNineTexts.Locked;
            if (page < 0)
            {
                page = 0;
                rooms.Fittings.Swing("safe", true);
                return ClauseNineTexts.Unlocked;
            }
            if (page < ClauseNineTexts.InTheSafe.Length) return ClauseNineTexts.InTheSafe[page++];
            page = -1;
            rooms.Fittings.Swing("safe", false);
            return null;
        }, null, "clause-click");
    }

    private void Cat()
    {
        var slip = new ClauseNineRooms.Slip();
        int said = rooms.Dice.Next(100);
        foreach (Transform body in transform.Find("move"))
        {
            Transform at = body.name.StartsWith("cat_") ? rooms.Place(body.name) : null;
            if (at == null) continue;
            int here = spots.Count;
            spots.Add((body, at, rooms.View.Mask("move/" + body.name)));
            rooms.Offer(at, () => cat != here ? null : slip.Or(rooms.Fish > 0 ? "GIVE BALLAST A FISH" : "STROKE THE CAT"), () =>
            {
                if (slip.Page)
                {
                    slip.Clear();
                    return;
                }
                slip.Say(rooms.Fish > 0 ? ClauseNineTexts.Fed : ClauseNineTexts.Cat[said++ % ClauseNineTexts.Cat.Length]);
                if (rooms.Fish > 0) rooms.Fish--;
                purrUntil = Time.time + PurrSeconds;
                catMoves = Time.time + CatSeconds;
            });
            rooms.Sound.Hum("clause-purr", at.position, spots[here].Places, () => cat == here && Time.time < purrUntil ? .7f : 0f, null, .5f);
        }
        Settle(rooms.Dice.Next(Math.Max(1, spots.Count)));
    }

    private void Settle(int spot)
    {
        cat = spot;
        catMoves = Time.time + CatSeconds;
        for (int i = 0; i < spots.Count; i++) spots[i].Body.gameObject.SetActive(i == cat);
    }

    private void Galley()
    {
        rooms.Work("stove", () => !rooms.Plant.Live ? "NO POWER" : galley.Lit ? "TURN THE STOVE OFF" : "LIGHT THE STOVE", () =>
        {
            if (rooms.Plant.Live) galley.Light();
            return null;
        });
        rooms.Work("curry", () => rooms.Plant.Live || !galley.Lit ? galley.Next(rooms.Tomatoes, rooms.Fish) : "NO POWER", () =>
        {
            ClauseNineGalley.Stage was = galley.Now;
            galley.Work(ref rooms.Tomatoes, ref rooms.Fish);
            return was == ClauseNineGalley.Stage.Ready ? galley.Verdict : null;
        }, null, "clause-stir");
        rooms.Sound.Hum("clause-sizzle", rooms.World(134.6f, 11.4f, 22.9f), "galley mess lobby2", () => galley.Hissing && rooms.Plant.Live ? (galley.Now == ClauseNineGalley.Stage.Onions ? .7f : .35f) : 0f,
            () => galley.Now == ClauseNineGalley.Stage.Onions ? 1f : .6f);
        rooms.Work("tomatoes", () => ripe > 0 ? "PICK A TOMATO" : "WATER THE TOMATOES", () =>
        {
            if (ripe > 0)
            {
                ripe--;
                rooms.Tomatoes++;
            }
            else ripens = Mathf.Min(ripens, RipeSeconds * .25f);
            return null;
        }, () => ClauseNinePlant.Row("Ripe", ripe.ToString()) + "\n" + ClauseNinePlant.Row("In your pockets", rooms.Tomatoes.ToString()), "clause-cloth");
    }

    private void Water()
    {
        shower = rooms.Place("shower");
        rooms.Work("shower", () => showerLeft > 0f ? "TURN THE WATER OFF" : "TAKE A SHOWER", () =>
        {
            if (showerLeft > 0f)
            {
                showerLeft = 0f;
                return null;
            }
            showerLeft = ShowerSeconds;
            return rooms.Plant.Shower(0f) ? ClauseNineTexts.Hot : ClauseNineTexts.Cold;
        }, () => ClauseNinePlant.Row("Hot water", rooms.Plant.HotWater, "C"), "clause-click");
        if (shower != null) rooms.Sound.Hum("clause-water", shower.position, "lobby3", () => showerLeft > 0f ? .8f : 0f);

        bool full = false;
        rooms.Work("washer", () => !rooms.Plant.Live ? "NO POWER" : washLeft > 0f ? "STOP THE WASHER" : full ? "TAKE THE WASHING OUT" : "START THE WASHER", () =>
        {
            if (!rooms.Plant.Live) return "STILL NO POWER";
            bool done = full && washLeft <= 0f;
            washLeft = done || washLeft > 0f ? 0f : WashSeconds;
            full = washLeft > 0f;
            return done ? ClauseNineTexts.Washed : null;
        }, () => washLeft > 0f ? ClauseNinePlant.Row("Seconds left", washLeft, "") : null);
        rooms.Machines.Turn("washer", () => washLeft > 0f && rooms.Plant.Live ? 52f * Mathf.Sign(Mathf.Sin(Time.time * .9f)) : 0f);
        rooms.Sound.Hum("clause-washer", rooms.World(123.35f, 15.2f, 25f), "lobby3", () => washLeft > 0f && rooms.Plant.Live ? .6f : 0f);
    }

    private void Instruments()
    {
        rooms.Work("barometer", () => "TAP THE GLASS", () =>
        {
            var (sky, _, _, _, glass) = ClauseNineScreens.Weather();
            return "THE GLASS\n" + glass.ToString("0", CultureInfo.InvariantCulture) + " hectopascals" + (sky != null ? ", and outside: " + sky.ToLowerInvariant() : "") +
                (glass > 1015f ? ".\nThe needle does not move. That is the good kind of news." : glass > 1000f ? ".\nThe needle drops by a hair." : ".\nThe needle drops, and goes on dropping.\nTie the coffee down.");
        }, null, "clause-click");
        bell = rooms.Place("bell");
        if (bell != null) rooms.Offer(bell, () => "RING THE BELL", () => StartCoroutine(Ring(ClauseNineGames.Bells(ClauseNineRooms.Hour), 1f)));
        rooms.Work("shortwave", () => "TURN THE DIAL", () =>
        {
            listenUntil = Time.time + ClauseNineRooms.PageSeconds;
            char[] found = ClauseNineTexts.Stations[rooms.Dice.Next(ClauseNineTexts.Stations.Length)].ToCharArray();
            for (int i = 0; i < found.Length; i++)
                if (found[i] == '#') found[i] = (char)('0' + rooms.Dice.Next(10));
            return new string(found);
        }, null, "clause-click");
        rooms.Sound.Hum("clause-shortwave", rooms.World(115f, 11.7f, 28.6f), "fore_4", () => Time.time < listenUntil && rooms.Plant.Live ? .4f : 0f);
    }

    private IEnumerator Ring(int strokes, float volume)
    {
        for (int i = 0; i < strokes; i++)
        {
            rooms.Sound.Play("clause-bell", bell.position, volume, 4f);
            yield return i % 2 == 0 ? Stroke : Pair;
        }
    }

    private void Update()
    {
        if (rooms == null) return;
        float dt = Time.deltaTime, now = Time.time;
        bool live = rooms.Plant.Live;

        // He moves only while nobody looks.
        if (spots.Count > 1 && now > catMoves && !rooms.View.Sees(spots[cat].Places))
        {
            int to = rooms.Dice.Next(spots.Count);
            if (!rooms.View.Sees(spots[to].Places)) Settle(to);
        }
        if (spots.Count > 0) spots[cat].Body.localScale = new Vector3(1f, 1f + .018f * Mathf.Sin(now * (now < purrUntil ? 2.6f : 1.7f)), 1f);

        if (live) galley.Step(dt);
        else if (galley.Lit) galley.Light();
        if (washLeft > 0f && live && (washLeft -= dt) <= 0f) rooms.Sound.Play("clause-beep", rooms.World(123.35f, 15.2f, 25f), .7f);
        rooms.Kitchen = (galley.Lit ? StoveKw : 0f) + (washLeft > 0f ? WasherKw : 0f);
        if (showerLeft > 0f)
        {
            showerLeft -= dt;
            rooms.Plant.Shower(dt);
            if ((OnFootState.Feet - shower.position).sqrMagnitude > ShowerReach * ShowerReach) showerLeft = 0f;
        }
        if (ripe < Vines && (ripens -= dt) <= 0f)
        {
            ripe++;
            ripens = RipeSeconds;
        }

        int half = (int)(ClauseNineRooms.Hour * 2f);
        if (half == halves) return;
        if (halves >= 0 && half == (halves + 1) % 48 && bell != null) StartCoroutine(Ring(ClauseNineGames.Bells(half * .5f), .6f));     // not after a night asleep
        halves = half;
    }
}
