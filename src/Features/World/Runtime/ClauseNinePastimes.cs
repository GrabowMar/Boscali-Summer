using System;
using System.Collections;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;
using Row = System.Func<string>;

namespace BoscaliSummer.Features.World.Runtime;

// What the crew of the company's ship does when nothing flies, as one plays it: music, the picture house, the machine in the corner,
// table tennis, football on rods, the hoop, darts, the line, the grill, the weights. The rules are in ClauseNineGames.
internal sealed class ClauseNinePastimes : MonoBehaviour
{
    private static readonly Color32 Orange = new Color32(210, 105, 31, 255), White = new Color32(226, 226, 218, 255), Brass = new Color32(176, 138, 60, 255), RedFlight = new Color32(168, 40, 31, 255);

    // The hoop hangs on the front of the house; ClauseNineGames.Ball counts from the middle of its ring.
    private static readonly Vector3 Ring = new Vector3(110.84f, 10.9f, 22.55f);
    private const float Loft = 33f, Softest = 5.9f, Hardest = 9f, Swing = .75f, CourtReach = 9f, NextBall = 2.4f;
    // The dart board hangs on a wall that looks forward.
    private static readonly Vector3 Board = new Vector3(116.135f, 12.85f, 26.33f);
    private const float Oche = 1.7f, SnugReach = 4.5f, DartSeconds = .16f, Shaky = 1.5f, Steady = .5f, SteadySeconds = 2.5f;
    private const float RepSeconds = 1.15f;

    private ClauseNineRooms rooms;
    private Transform hand;             // follows a metre before the eyes, so that whatever is in the hand is what the use key works
    private OnFootThing held;
    private Action putAway;
    private Vector3 taken;              // where it was taken up
    private float leash;

    private readonly ClauseNineGames.Rally rally = new ClauseNineGames.Rally();
    private readonly ClauseNineGames.Grill grill = new ClauseNineGames.Grill();
    private readonly ClauseNineGames.Darts darts = new ClauseNineGames.Darts();
    private readonly Transform[] dart = new Transform[3];
    private ClauseNineGames.Line line;
    private ClauseNineGames.Ball flying;
    private Transform ball, little, food, bob;
    private bool court, scored, atArcade;
    private int thrown, hits, inHand;
    private float thrownAt, still, repAt;

    internal void Fit(ClauseNineRooms owner)
    {
        rooms = owner;
        hand = rooms.Place("hand", 0f, 0f, 0f);
        Music();
        Pictures();
        Arcade();
        Tennis();
        Football();
        Hoop();
        Darts();
        Fishing();
        Grill();
        Weights();
    }

    private static string Rows(params string[] rows) => string.Join("\n", rows);

    // ---- in the hand: one thing at a time, put away as soon as one walks off with it ---------------------------------------------------

    private void Take(float reach, Func<string> label, Action use, Row detail, Action away)
    {
        PutAway();
        (taken, leash, putAway) = (OnFootState.Feet, reach, away);
        held = rooms.Offer(hand, label, use, detail);
    }

    private void PutAway()
    {
        if (held == null) return;
        rooms.Withdraw(held);
        held = null;
        putAway();
    }

    // ---- music and pictures ----------------------------------------------------------------------------------------------------------------

    private void Music()
    {
        bool on = false;
        rooms.Work("record", () => on ? "LIFT THE NEEDLE" : "PUT A RECORD ON", () =>
        {
            on = !on;
            return on ? "RONIN AND THE RUST\nSide one. Recorded in this hold, one evening, in one take.\nThe bang in the second song is a ballast pump." : null;
        }, null, "clause-click");
        rooms.Machines.Turn("record", () => on && rooms.Plant.Live ? 33f : 0f);
        rooms.Sound.Hum("clause-record", rooms.World(115.96f, 13.1f, 25.5f), "fore_3", () => on ? .55f : 0f, () => rooms.Plant.Live ? 1f : .3f);
        rooms.Machines.Turn("ball", () => rooms.Plant.Live ? 4f : 0f);
        int chord = 0, beat = 0, key = 4;
        Transform guitar = rooms.Place("guitar"), drums = rooms.Place("drums"), synth = rooms.Place("synth");
        if (guitar != null) rooms.Offer(guitar, () => "PLAY THE GUITAR", () => rooms.Sound.Play("clause-guitar-" + (1 + chord++ % 4), guitar.position, .9f));
        int[] pattern = { 1, 3, 2, 3, 1, 1, 2, 3 };
        if (drums != null) rooms.Offer(drums, () => "PLAY THE DRUMS", () => rooms.Sound.Play("clause-drum-" + pattern[beat++ % pattern.Length], drums.position, 1f, 3f));
        int[] scale = { 0, 3, 5, 7, 10, 12, 15, 17, 19, 22 };       // whatever one plays on these it is a tune
        if (synth != null)
            rooms.Offer(synth, () => "PLAY THE SYNTH", () =>
            {
                key = Mathf.Clamp(key + rooms.Dice.Next(-2, 3), 0, scale.Length - 1);
                rooms.Sound.Play("clause-synth", synth.position, .7f, 1.5f, Mathf.Pow(2f, scale[key] / 12f));
            });
    }

    private void Pictures()
    {
        rooms.Work("cinema", () => !rooms.Plant.Live ? "NO POWER" : rooms.Screens.Film < 0f ? "START THE FILM" : "STOP THE FILM", () =>
        {
            if (!rooms.Plant.Live) return "STILL NO POWER";
            rooms.Screens.Film = rooms.Screens.Film < 0f ? 0f : -1f;
            return null;
        }, () => rooms.Screens.Film < 0f ? "THE EASY PART\nIN COLOUR, MOSTLY" : null);
        rooms.Sound.Hum("clause-film", rooms.World(182.6f, -2.35f, 9.4f), "aft_store", () => rooms.Screens.Film >= 0f ? .6f : 0f);
    }

    private void Arcade()
    {
        ClauseNineArcade game = rooms.Screens.Arcade;
        Transform screen = rooms.Place("arcade");
        if (screen == null) return;
        screen.position = rooms.World(180.4f, 4.45f, 9.52f);    // any deeper and the cabinet itself stops the look at it
        Vector3 eyes = rooms.World(180.4f, 3.95f, 9.62f);
        rooms.Offer(screen, () => !rooms.Plant.Live ? "NO POWER" : atArcade ? (game.Playing ? "THROTTLE" : "ANOTHER GAME") : "PLAY BOSCALI ACE", () =>
        {
            if (!rooms.Plant.Live) return;
            if (!atArcade)
            {
                atArcade = true;
                OnFootState.Hold(new OnFootHold(eyes, transform.eulerAngles.y + 90f, "STEP BACK"));
            }
            game.Press();
            rooms.Sound.Play("clause-flap", screen.position, .5f, 1f);
        });
    }

    // ---- balls ---------------------------------------------------------------------------------------------------------------------------------

    private void Tennis()
    {
        Transform at = rooms.Place("tennis");
        if (at == null) return;
        little = rooms.Loose("Table tennis ball", PrimitiveType.Sphere, Vector3.one * .04f, White);
        little.gameObject.SetActive(false);
        rooms.Offer(at, () => rally.On ? "HIT IT" : "KEEP THE BALL UP", () =>
        {
            if (rally.Strike()) rooms.Sound.Play("clause-ping", at.position, .8f, 1.5f, 1f + .02f * Mathf.Min(rally.Count, 12));
        }, () => Rows(ClauseNinePlant.Row("In a row", rally.Count.ToString()), ClauseNinePlant.Row("Best", rally.Best.ToString()), "Hit it when it comes down."));
    }

    private void Football()
    {
        var table = new ClauseNineGames.Table(rooms.Dice);
        var slip = new ClauseNineRooms.Slip();
        Transform at = rooms.Place("football");
        if (at == null) return;
        rooms.Offer(at, () => slip.Or(table.RedShoots ? "SHOOT FOR RED" : "SHOOT FOR BLUE"), () =>
        {
            slip.Say(table.Shoot());
            rooms.Sound.Play("clause-football", at.position);
        });
    }

    private void Hoop()
    {
        ball = rooms.Loose("Ball", PrimitiveType.Sphere, Vector3.one * (2f * ClauseNineGames.Ball.Radius), Orange);
        ball.gameObject.SetActive(false);
        rooms.Offer("hoop", () => court ? "PUT THE BALL BACK" : "TAKE A BALL", () =>
        {
            if (court)
            {
                PutAway();
                return;
            }
            Take(CourtReach, () => flying == null ? "THROW" : scored ? "IN" : null, Throw, () => Rows(ClauseNinePlant.Row("Strength", new string('|', 1 + (int)(14f * Strength))), ClauseNinePlant.Row("In", hits + " OF " + thrown)), () =>
            {
                court = false;
                flying = null;
                ball.gameObject.SetActive(false);
            });
            court = true;
            thrown = hits = 0;
            ball.gameObject.SetActive(true);
        });
    }

    // Swings up and down; the ball sinks in the hands as it grows.
    private static float Strength => Mathf.PingPong(Time.time * Swing, 1f);

    private void Throw()
    {
        if (flying != null) return;
        Transform eye = Camera.main.transform;
        Vector3 look = eye.eulerAngles, away = transform.InverseTransformDirection(Quaternion.Euler(look.x - Loft, look.y, 0f) * Vector3.forward) * Mathf.Lerp(Softest, Hardest, Strength);
        Vector3 from = rooms.Drawn(eye.position + eye.forward * .4f + Vector3.up * .12f);
        flying = new ClauseNineGames.Ball { X = from.y - Ring.y, Y = from.z - Ring.z, Z = Ring.x - from.x, Vx = away.x, Vy = away.y, Vz = away.z };
        thrown++;
        thrownAt = Time.time;
        scored = false;
        rooms.Sound.Play("clause-cloth", eye.position, .4f);
    }

    private void Darts()
    {
        for (int i = 0; i < dart.Length; i++)
        {
            Transform body = rooms.Place("Dart", 0f, 0f, 0f);       // its point is at its origin, and points forward
            Transform shaft = rooms.Loose("shaft", PrimitiveType.Cylinder, new Vector3(.006f, .055f, .006f), Brass), flight = rooms.Loose("flight", PrimitiveType.Cube, new Vector3(.036f, .002f, .04f), RedFlight),
                other = rooms.Loose("flight", PrimitiveType.Cube, new Vector3(.002f, .036f, .04f), RedFlight);
            foreach (Transform part in new[] { shaft, flight, other }) part.SetParent(body, false);
            shaft.localPosition = new Vector3(0f, 0f, -.055f);
            shaft.localRotation = Quaternion.Euler(90f, 0f, 0f);
            flight.localPosition = other.localPosition = new Vector3(0f, 0f, -.13f);
            dart[i] = body;
            body.gameObject.SetActive(false);
        }
        var slip = new ClauseNineRooms.Slip();
        rooms.Offer("darts", () => held != null && inHand > 0 ? null : "TAKE THE DARTS", () =>
        {
            Take(SnugReach, () => slip.Or(inHand == 0 ? "PULL THEM OUT" : Range() < Oche ? "STAND FURTHER BACK" : "THROW"), () =>
            {
                if (slip.Page) slip.Clear();
                else if (inHand == 0) Fresh();
                else if (Range() >= Oche && ThrowDart()) slip.Say("GAME\n301 in " + darts.Thrown + " darts.\n" + (darts.Thrown <= 12 ? "WIDOW puts the glass down." : darts.Thrown <= 30 ? "Not bad. SPEEDBUMP says the board moved." : "The wall had it coming."));
            }, () => Rows(ClauseNinePlant.Row("Left", darts.Left.ToString()), ClauseNinePlant.Row("Last", darts.Last ?? "-"), ClauseNinePlant.Row("In hand", inHand.ToString())), () =>
            {
                inHand = 0;
                foreach (Transform one in dart) one.gameObject.SetActive(false);
            });
            Fresh();
        });

        void Fresh()
        {
            inHand = dart.Length;
            foreach (Transform one in dart) one.gameObject.SetActive(false);
            rooms.Sound.Play("clause-click", rooms.World(Board.x, Board.y, Board.z), .6f);
        }
    }

    private float Range() => Board.x - rooms.View.Eye.x;

    // Nobody's hand is still, and it is stiller after a breath.
    private Vector3 Aim(Transform eye)
    {
        float t = Time.time, shake = Mathf.Lerp(Shaky, Steady, still / SteadySeconds);
        return eye.rotation * Quaternion.Euler(shake * (.8f * Mathf.Sin(t * 1.9f + 2f) + .35f * Mathf.Sin(t * 4.3f)), shake * (Mathf.Sin(t * 1.4f) + .35f * Mathf.Sin(t * 3.7f + 1f)), 0f) * Vector3.forward;
    }

    private bool ThrowDart()
    {
        Transform eye = Camera.main.transform, body = dart[--inHand];
        Vector3 from = rooms.Drawn(eye.position), way = Aim(eye), local = transform.InverseTransformDirection(way);
        float aft = -local.z, range = aft > .3f ? (Board.x - from.x) / aft : 0f;     // her aft is where the board hangs
        Vector3 hit = from + new Vector3(aft, local.x, local.y) * range;
        still = 0f;
        rooms.Sound.Play("clause-cloth", eye.position, .25f, 1f, 1.6f);
        // Seen from the thrower, who looks aft, her port side is to the right.
        float right = range > 0f ? Board.y - hit.y : 9f, up = range > 0f ? hit.z - Board.z : 9f;
        bool stays = right < .6f && right > -1.2f && up < .7f && up > -.9f;     // the passage begins beside it, the shelf of records below
        StartCoroutine(Fly(body, eye.position + way * .5f, rooms.World(hit.x, hit.y, hit.z), Quaternion.LookRotation(way), stays));
        return darts.Throw(right, up);
    }

    private IEnumerator Fly(Transform body, Vector3 from, Vector3 to, Quaternion facing, bool stays)
    {
        body.gameObject.SetActive(true);
        for (float t = 0f; t < 1f && stays; t += Time.deltaTime / DartSeconds)
        {
            body.SetPositionAndRotation(Vector3.Lerp(from, to, t), facing);
            yield return null;
        }
        body.SetPositionAndRotation(to, facing);
        body.gameObject.SetActive(stays && held != null);
        rooms.Sound.Play("clause-dart", to, .9f);
    }

    // ---- outside ---------------------------------------------------------------------------------------------------------------------------------

    private void Fishing()
    {
        line = new ClauseNineGames.Line(rooms.Dice);
        bob = rooms.Loose("Float", PrimitiveType.Sphere, Vector3.one * .14f, RedFlight);
        bob.gameObject.SetActive(false);
        Vector3 water = rooms.World(21.5f, -14.7f, 7.2f);
        rooms.Work("fish", () => !line.Out ? "CAST A LINE" : line.Biting ? "PULL" : "REEL IT IN", () =>
        {
            if (!line.Out)
            {
                line.Cast();
                rooms.Sound.Play("clause-splash", water, .5f, 6f, 1.3f);
                return null;
            }
            var (name, food) = line.Haul();
            if (food) rooms.Fish++;
            return name == null ? "NOTHING ON IT" : "ON THE HOOK\n" + name[0] + name.Substring(1).ToLowerInvariant() + "." + (food ? "\nIt goes into your pocket. The galley or the grill will want it." : "\nThe sea wants it back. It gets it.");
        }, () => ClauseNinePlant.Row("Fish in your pockets", rooms.Fish.ToString()), "clause-reel");
    }

    private void Grill()
    {
        food = rooms.Loose("On the grill", PrimitiveType.Capsule, new Vector3(.035f, .07f, .035f), new Color32(196, 118, 84, 255));
        food.SetPositionAndRotation(rooms.World(102.6f, 8.5f, 20.355f), transform.rotation * Quaternion.Euler(0f, 0f, 90f));
        food.gameObject.SetActive(false);
        rooms.Work("grill", () => grill.Next(rooms.Fish), () => grill.Work(ref rooms.Fish), null, "clause-stir");
        rooms.Sound.Hum("clause-sizzle", rooms.World(102.4f, 8.4f, 20.4f), "outside", () => grill.Hissing ? .5f : 0f, () => grill.Coal ? .5f : .85f);
    }

    private void Weights()
    {
        int reps = 0;
        rooms.Work("barbell", () => Time.time - repAt < RepSeconds ? "BREATHE" : "LIFT", () =>
        {
            if (Time.time - repAt < RepSeconds) return null;
            if (Time.time - repAt > 6f * RepSeconds) reps = 0;
            repAt = Time.time;
            return ++reps % 10 == 0 ? ClauseNineTexts.TenReps : null;
        }, () => ClauseNinePlant.Row("In a row", Time.time - repAt > 6f * RepSeconds ? "0" : reps.ToString()), "clause-clang");
    }

    // ---- frame by frame ------------------------------------------------------------------------------------------------------------------------------

    private void Update()
    {
        if (rooms == null) return;
        float dt = Time.deltaTime;
        ClauseNineScreens screens = rooms.Screens;
        if (!OnFootState.Held) atArcade = false;
        if (screens.Film >= 0f)
        {
            screens.Film += dt;
            if (!rooms.Plant.Live || screens.Film > ClauseNinePages.FilmSeconds) screens.Film = -1f;
        }
        int before = screens.Arcade.Score;
        if (screens.Arcade.Step(dt)) rooms.Sound.Play("clause-crash", rooms.World(180.4f, 4.6f, 9.5f), .6f, 1f);
        else if (screens.Arcade.Score > before) rooms.Sound.Play("clause-beep", rooms.World(180.4f, 4.6f, 9.5f), .35f, 1f, 1.6f);

        bool up = rally.On;
        rally.Step(dt);
        if (little != null)
        {
            if (little.gameObject.activeSelf != rally.On) little.gameObject.SetActive(rally.On);
            if (rally.On) little.position = rooms.World(153.05f, -3.6f, 7.12f + rally.Height);
            else if (up) rooms.Sound.Play("clause-ping", rooms.World(153f, -3.6f, 6.3f), .5f, 1.5f, .7f);
        }

        if (line.Step(dt)) rooms.Sound.Play("clause-splash", rooms.World(21.5f, -14.7f, 7.2f), .9f, 6f);
        if (bob.gameObject.activeSelf != line.Out) bob.gameObject.SetActive(line.Out);
        if (line.Out) bob.position = rooms.World(21.5f, -14.7f, 7.2f + .03f * Mathf.Sin(Time.time * 1.7f) - (line.Biting ? .12f + .08f * Mathf.Sin(Time.time * 19f) : 0f));

        grill.Step(dt);
        if (food.gameObject.activeSelf != grill.Sides >= 0) food.gameObject.SetActive(grill.Sides >= 0);
        if (grill.Hissing) food.localRotation = Quaternion.Euler(0f, 0f, 90f) * Quaternion.Euler(0f, grill.Sides * 180f, 0f);
    }

    private void LateUpdate()
    {
        if (held == null) return;
        Camera view = Camera.main;
        if (view == null || !OnFootState.Walking || (OnFootState.Feet - taken).sqrMagnitude > leash * leash)
        {
            PutAway();
            return;
        }
        Transform eye = view.transform;
        hand.position = eye.position + eye.forward;
        if (court) Bounce(eye);
        else if (inHand > 0)
        {
            still = Mathf.Min(still + Time.deltaTime, SteadySeconds);
            Transform next = dart[inHand - 1];
            Vector3 way = Aim(eye);
            next.gameObject.SetActive(true);
            next.SetPositionAndRotation(eye.position + way * .5f, Quaternion.LookRotation(way));
        }
    }

    private void Bounce(Transform eye)
    {
        if (flying == null)
        {
            ball.position = eye.position + eye.forward * .55f + eye.right * .1f - eye.up * (.2f + .14f * Strength);
            return;
        }
        flying.Step(Time.deltaTime);
        Vector3 at = rooms.World(Ring.x - flying.Z, Ring.y + flying.X, Ring.z + flying.Y);
        ball.position = at;
        if (flying.TakeKnock()) rooms.Sound.Play(Mathf.Abs(flying.Y) < .3f && Mathf.Abs(flying.Z) < .5f ? "clause-rim" : "clause-bounce", at, .8f, 3f);
        if (flying.In && !scored)
        {
            scored = true;
            hits++;
            rooms.Sound.Play("clause-net", at, .7f, 3f);
        }
        if (Time.time - thrownAt > NextBall || flying.Resting) flying = null;
    }
}
