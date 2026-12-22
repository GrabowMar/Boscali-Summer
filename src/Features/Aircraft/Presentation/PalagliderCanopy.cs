using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The jumper's small canopy: seven cells, lines, slider, risers and pilot chute. It streams out behind, swings overhead as the cells
// fill, and after the landing sinks into the grass and lies there for a while. Axes: y from between the shoulders to the canopy, z ahead.
internal sealed class PalagliderCanopy : MonoBehaviour
{
    private const int Cells = 7, Halves = Cells * 2;
    private const float Span = 6.84f, Chord = 3.26f, Radius = .95f * Span, Height = 4.65f; // the blueprint's base_canopy
    private const float Thick = .14f * Chord, Hung = .35f, NoseDown = .09f, RiserTop = .42f, Curtain = .30f, SinkTime = 3.5f, Lies = 120f;
    private static readonly float[] Rows = { 0f, .03f, .10f, .22f, .40f, .60f, .80f, 1f }, Mouth = { 0f, .01f, .02f }, Tied = { .05f, .35f, .70f };
    private static readonly float[] Blue = { .30f, .36f }, White = { .70f, .78f, .88f, 1f };
    private static readonly Color Cream = new Color(.80f, .77f, .69f), Terracotta = new Color(.66f, .26f, .11f), Dark = new Color(.17f, .18f, .20f);

    private readonly float[] fill = new float[Cells], ribs = new float[Cells + 1];
    private PalagliderFabric cloth;
    private PalagliderCords cords;
    private float open, left, right, sinking = -1f;
    private Vector3 ground; // under the lying canopy: height, slope to the right, slope ahead

    internal static PalagliderCanopy Build(Transform parent)
    {
        PalagliderCanopy canopy = PalagliderVisuals.Child("Palaglider_canopy", parent, Vector3.zero).gameObject.AddComponent<PalagliderCanopy>();
        PalagliderFabric cloth = canopy.cloth = new PalagliderFabric("canopy", canopy.transform, PalagliderVisuals.JumpCanopy);
        for (int i = 0; i < Halves; i++)
        {
            float from = i * 2f / Halves - 1f, to = (i + 1) * 2f / Halves - 1f;
            cloth.Cell(from, to, Rows, Chord, PalagliderFabric.Top);
            cloth.Cell(from, to, Rows, Chord, PalagliderFabric.Below);
            cloth.Cell(from, to, Mouth, Chord, PalagliderFabric.Inside);
        }
        foreach (float tip in new[] { -.99f, .99f })
        {
            cloth.Cell(tip, tip, Rows, Chord, PalagliderFabric.Top);
            cloth.Cell(tip, tip, Rows, Chord, PalagliderFabric.Below);
        }
        cloth.Cell(-.05f, .05f, Blue, Chord, PalagliderFabric.Plain); // slider
        for (int i = 0; i < 4; i++) cloth.Cell(i * .1f, i * .1f + .1f, White, Chord, PalagliderFabric.Plain); // pilot chute

        PalagliderCords cords = canopy.cords = new PalagliderCords("canopy_lines", canopy.transform, PalagliderVisuals.Line);
        for (int k = 0; k <= Cells; k++)
            foreach (float _ in Tied) cords.Cord(.0011f, Cream, 3);
        for (int side = 0; side < 2; side++)
        {
            cords.Cord(.012f, Terracotta, 2); // risers, front and back
            cords.Cord(.012f, Terracotta, 2);
            cords.Cord(.011f, Terracotta, 2); // toggle, then its line up to the tail
            cords.Cord(.0012f, Terracotta, 3);
            for (int i = 0; i < 3; i++) cords.Cord(.0010f, Terracotta, 2);
        }
        cords.Cord(.006f, Dark, 3); // bridle
        return canopy;
    }

    // opened: 0 packed to 1 flying; brakes 0 to 1; hands: the fists in world space.
    internal void Fly(float opened, float brakeLeft, float brakeRight, Vector3 handLeft, Vector3 handRight)
    {
        open = opened;
        left = brakeLeft;
        right = brakeRight;
        Draw(transform.InverseTransformPoint(handLeft), transform.InverseTransformPoint(handRight));
    }

    // Down: it stays behind on whatever its owner stands on.
    internal void Drop(Transform on)
    {
        transform.SetParent(on, true);
        transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(transform.forward, Vector3.up), Vector3.up);
        float at = Under(0f, -3f), port = Under(-2f, -5f), starboard = Under(2f, -5f), ahead = (at - (port + starboard) * .5f) * .5f;
        ground = new Vector3(at + 3f * ahead, (starboard - port) * .25f, ahead);
        sinking = 0f;
    }

    private float Under(float x, float z)
    {
        const float High = 4f;
        float sea = Datum.LocalSeaY - transform.position.y;
        return Physics.Raycast(transform.TransformPoint(new Vector3(x, High, z)), Vector3.down, out RaycastHit hit, 12f, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore)
            ? Mathf.Max(High - hit.distance, sea) : Mathf.Max(-1.5f, sea);
    }

    private void LateUpdate()
    {
        if (sinking < 0f) return;
        sinking += Time.deltaTime;
        left = right = Mathf.MoveTowards(left, 0f, Time.deltaTime);
        Draw(new Vector3(-.3f, .2f, -.4f), new Vector3(.3f, .2f, -.4f));
        if (sinking < SinkTime * 1.3f) return;
        Destroy(gameObject, Lies);
        enabled = false;
    }

    private void Draw(Vector3 handLeft, Vector3 handRight)
    {
        float width = 0f, down = Mathf.Max(sinking, 0f) / SinkTime;
        for (int j = 0; j < Cells; j++)
        {
            float late = Mathf.Abs(j - Cells / 2);
            fill[j] = WingsuitFlight.Smooth(.40f + .04f * late, .80f + .06f * late, open) * (1f - .8f * WingsuitFlight.Smooth(0f, .6f, down));
            ribs[j] = width;
            width += Span / Cells * Mathf.Lerp(.12f, 1f, Mathf.Sqrt(fill[j]));
        }
        ribs[Cells] = width;
        for (int j = 0; j <= Cells; j++) ribs[j] -= width * .5f;

        for (int i = 0; i < Halves; i++)
        {
            for (int side = 0; side < 2; side++)
                for (int c = 0; c < PalagliderFabric.Across; c++)
                {
                    float g = i + c / (PalagliderFabric.Across - 1f), puff = Mathf.Sin(c / (PalagliderFabric.Across - 1f) * Mathf.PI);
                    foreach (float f in Rows) cloth.Put(Skin(g, f, side == 0, puff));
                }
            for (int c = 0; c < PalagliderFabric.Across; c++)
            {
                float g = i + c / (PalagliderFabric.Across - 1f);
                Vector3 lip = Skin(g, 0f, true, 0f), jaw = Skin(g, 0f, false, 0f);
                cloth.Put(lip);
                cloth.Put((lip + jaw) * .5f + Vector3.back * .22f * fill[Mathf.Min((int)(g * .5f), Cells - 1)]);
                cloth.Put(jaw);
            }
        }
        for (int tip = 0; tip < 2; tip++)
        {
            float g = tip * Halves;
            for (int c = 0; c < PalagliderFabric.Across; c++)
                foreach (float f in Rows) cloth.Put(Vector3.Lerp(Skin(g, f, false, 0f), Skin(g, f, true, 0f), c / (PalagliderFabric.Across - 1f)));
            // the curtain below the tip, which keeps the air from slipping round it
            for (int c = 0; c < PalagliderFabric.Across; c++)
                foreach (float f in Rows)
                {
                    Vector3 hem = Shape(g, Mathf.Clamp(f, .06f, .90f), false, 0f);
                    cloth.Put(Settle(hem + hem.normalized * -Curtain * fill[0] * c / (PalagliderFabric.Across - 1f) * (1f - f * .45f), f, g));
                }
        }

        // The slider sits under the canopy while it opens, comes down the lines to the risers, slowed by the air, and folds up behind the head.
        float reach = Reach, slid = WingsuitFlight.Smooth(.45f, .98f, open), rest = Mathf.Lerp(reach * .93f, RiserTop + .10f, slid);
        Vector3 Corner(float x, float z) => Settle(new Vector3(x * .24f, Mathf.Max(rest, .1f), z * Mathf.Lerp(.17f, .05f, slid) - .14f * slid), .5f, Cells);
        for (int c = 0; c < PalagliderFabric.Across; c++)
            for (int r = 0; r < Blue.Length; r++) cloth.Put(Corner(c / (PalagliderFabric.Across - 1f) * 2f - 1f, 1f - 2f * r) + Vector3.up * .05f * Mathf.Sin(c / 3f * Mathf.PI));

        // The pilot chute: out of the hand, full at the end of its bridle, and empty again once the canopy flies.
        Vector3 crown = Shape(Cells, .30f, true, 0f);
        float thrown = WingsuitFlight.Smooth(.13f, .22f, open), spent = WingsuitFlight.Smooth(.5f, .75f, open), wide = Mathf.Lerp(.06f, .45f, thrown) * Mathf.Lerp(1f, .3f, spent);
        Vector3 rope = Settle(Vector3.Lerp(Vector3.Lerp(handRight, new Vector3(0f, 2.4f, 0f), thrown), crown + new Vector3(0f, .75f, -1.5f), WingsuitFlight.Smooth(.22f, .45f, open)), .2f, Cells);
        for (int i = 0; i < 4; i++)
            for (int c = 0; c < PalagliderFabric.Across; c++)
            {
                float turn = (i + c / 3f) * Mathf.PI * .5f;
                for (int r = 0; r < White.Length; r++)
                {
                    float a = r / (White.Length - 1f) * 1.45f;
                    cloth.Put(rope + new Vector3(Mathf.Cos(turn) * Mathf.Sin(a) * wide, (Mathf.Cos(a) - .1f) * Mathf.Lerp(.40f, .30f, thrown), Mathf.Sin(turn) * Mathf.Sin(a) * wide));
                }
            }
        gameObject.SetActive(open > 0f); // in the pack until then
        cloth.Done();
        Tie(handLeft, handRight, Corner(-1f, 1f), Corner(1f, 1f), Corner(-1f, -1f), Corner(1f, -1f), open > .22f ? Settle(crown, .3f, Cells) : handRight, rope);
    }

    private float Reach => Mathf.Lerp(.15f, Height, WingsuitFlight.Smooth(.22f, .43f, open));

    private float Unfolded => Mathf.Lerp(.08f, 1f, WingsuitFlight.Smooth(.24f, .40f, open)); // a small bundle until the lines are out

    // A point of the canopy: g in half cells from the left tip, f from nose to tail.
    private Vector3 Skin(float g, float f, bool top, float puff) => Settle(Shape(g, f, top, puff), f, g);

    private Vector3 Shape(float g, float f, bool top, float puff)
    {
        int j = Mathf.Min((int)(g * .5f), Cells - 1);
        float full = fill[j], loose = 1f - full, arc = Mathf.Lerp(ribs[j], ribs[j + 1], g * .5f - j) / Radius;
        float tail = Mathf.Clamp01((f - .55f) / .45f), brake = g < Cells ? left : right;
        float thick = Thick * full * (top ? f < .25f ? .62f + .38f * (1f - (1f - f * 4f) * (1f - f * 4f)) : Mathf.Max(Pinched((f - .25f) / .75f), .02f) : 0f);
        float bulge = puff * full * (top ? .055f * (1f - f * .6f) : -.018f);
        // Not yet filled it is a rag in the wind: folds that run along it, and a tail that never keeps still.
        float now = Time.time, folds = Mathf.Sin(g * 5.1f + f * 4f - now * 13f) * .6f + Mathf.Sin(g * 2.3f - f * 9f + now * 21f) * .4f;
        float up = thick + bulge + folds * (loose * .22f + tail * .012f) * Unfolded;
        float depth = (Hung - f) * Chord * Mathf.Lerp(.42f, 1f, full) * Unfolded;
        float pulled = brake * tail * tail * .62f * full;
        Vector3 p = new Vector3(Mathf.Sin(arc) * (Radius + up - pulled), Reach - Radius + Mathf.Cos(arc) * (Radius + up - pulled) - depth * NoseDown, depth + pulled * .25f);
        p.x = p.x * Unfolded + loose * Unfolded * .12f * Mathf.Sin(f * 7f + g * 3.3f + now * 6f);
        return p;
    }

    // How an aerofoil thins out from its thickest place to the tail.
    private static float Pinched(float w) => (1f - w) * (1f - w) * (1f + 2f * w) * .35f + (1f - w) * .65f;

    // After the landing: over backwards, the tail first, and flat on the ground in folds.
    private Vector3 Settle(Vector3 p, float f, float g)
    {
        if (sinking <= 0f) return p;
        float t = sinking / SinkTime;
        p = PalagliderMotion.Turn(p, 1.45f * WingsuitFlight.Smooth(0f, .75f, t), 0f);
        float folds = .10f + .09f * Mathf.Sin(g * 2.9f + f * 5f) + .06f * Mathf.Sin(g * 6.1f - f * 11f);
        var flat = new Vector3(p.x * .85f, 0f, Mathf.Min(p.z, -.6f) * .62f - .5f - (1f - f) * 1.5f);
        float lying = WingsuitFlight.Smooth(.25f + .2f * (1f - f), .85f + .15f * (1f - f), t);
        flat.y = ground.x + ground.y * flat.x + ground.z * flat.z + folds;
        p = Vector3.Lerp(p, flat, lying);
        p.y = Mathf.Max(p.y, ground.x + ground.y * p.x + ground.z * p.z + .015f);
        return p;
    }

    private void Tie(Vector3 handLeft, Vector3 handRight, Vector3 frontLeft, Vector3 frontRight, Vector3 backLeft, Vector3 backRight, Vector3 crown, Vector3 rope)
    {
        float stretched = Mathf.Min(RiserTop, Reach * .8f);
        for (int k = 0; k <= Cells; k++)
        {
            bool starboard = k > Cells / 2;
            float s = starboard ? 1f : -1f;
            foreach (float f in Tied)
            {
                bool front = f < .5f;
                cords.Put(Settle(new Vector3(s * .16f, stretched, front ? .04f : -.05f), 1f, Cells));
                cords.Put(front ? starboard ? frontRight : frontLeft : starboard ? backRight : backLeft);
                cords.Put(Skin(k * 2, f, false, 0f));
            }
        }
        for (int side = 0; side < 2; side++)
        {
            float s = side == 0 ? -1f : 1f;
            Vector3 hand = side == 0 ? handLeft : handRight, ring = Settle(new Vector3(s * .17f, stretched - .06f, -.06f), 1f, Cells), eye = side == 0 ? backLeft : backRight;
            for (int back = 0; back < 2; back++)
            {
                float z = .04f - .09f * back;
                cords.Put(Settle(new Vector3(s * .15f, -.10f, z), 1f, Cells));
                cords.Put(Settle(new Vector3(s * .16f, stretched, z), 1f, Cells));
            }
            // Until the hands have them the toggles wait on the risers.
            float held = sinking < 0f ? WingsuitFlight.Smooth(.74f, .86f, open) : 0f;
            Vector3 grip = Vector3.Lerp(ring, hand, held), line = (ring - grip).sqrMagnitude > 1e-4f ? (ring - grip).normalized : Vector3.up;
            cords.Put(grip - line * .05f);
            cords.Put(grip + line * .07f);
            Vector3 fork = Vector3.Lerp(eye, Skin(side == 0 ? 2f : Halves - 2f, 1f, false, 0f), .55f);
            cords.Put(grip + line * .07f);
            cords.Put(ring);
            cords.Put(fork);
            for (int i = 0; i < 3; i++)
            {
                cords.Put(fork);
                cords.Put(Skin(side == 0 ? i * 2f : Halves - i * 2f, 1f, false, 0f));
            }
        }
        cords.Put(crown);
        cords.Put(Vector3.Lerp(crown, rope, .5f) + Vector3.down * .04f);
        cords.Put(rope);
        cords.Done();
    }

    private void OnDestroy()
    {
        cloth?.Release();
        cords?.Release();
    }
}
