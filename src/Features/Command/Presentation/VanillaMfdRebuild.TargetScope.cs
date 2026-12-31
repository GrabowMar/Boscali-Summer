using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>The part of the Targets page that draws the contacts on a scope, with the numbers their rows carry in the list below.</summary>
internal static partial class VanillaMfdRebuild
{
    internal struct ScopeMark
    {
        public Vector2 At;
        public App6Kind Kind;
        public bool Held, Numbered, Missile;
    }

    internal sealed class ScopeGraphic : MaskableGraphic
    {
        public const float MarkSize = 11f;
        public readonly List<ScopeMark> Marks = new List<ScopeMark>(128);
        public Vector2 Own;
        public float Radius, Below;
        public int Pointed = -1;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (Radius <= 1f) return;
            Vector2 own = Own;
            Color line = AvInk.Select;
            for (int i = 1; i <= 4; i++) Ring(vh, own, Radius * i * .25f, Below, line.WithAlpha(i % 2 == 0 ? .5f : .28f));
            // The cone 30 degrees to each side of the nose.
            Cone(vh, own, Radius, line.WithAlpha(.018f));
            for (int side = -1; side <= 1; side += 2)
            {
                var dir = new Vector2(side * .5f, .866f);
                AvMesh.Segment(vh, own + dir * 22f, own + dir * Radius, .5f, line.WithAlpha(.18f));
            }
            // Left and right of the aircraft: what lies under this line is behind it.
            for (int side = -1; side <= 1; side += 2)
                AvMesh.Segment(vh, own + new Vector2(side * 18f, 0f), own + new Vector2(side * Radius, 0f), .5f, line.WithAlpha(.28f));
            foreach (ScopeMark m in Marks)
            {
                if (m.Numbered) continue;
                Color ink = m.Held ? AvInk.Ink : App6Graphic.ColorFor(m.Kind);
                if (m.Missile) Filled(vh, own + m.At, 6f, 3, Mathf.PI * .5f, ink);
                else AvMesh.Disc(vh, own + m.At, 3.5f, ink);
            }
            for (int i = Marks.Count - 1; i >= 0; i--)
            {
                ScopeMark m = Marks[i];
                if (!m.Numbered) continue;
                Color ink = m.Held ? AvInk.Ink : App6Graphic.ColorFor(m.Kind);
                Vector2 at = own + m.At;
                Shape(vh, at, m.Kind, MarkSize + 1f, 0f, AvInk.Ground);
                if (m.Held) Shape(vh, at, m.Kind, MarkSize, 0f, ink.WithAlpha(.16f));
                Shape(vh, at, m.Kind, MarkSize, m.Held ? 1.3f : .8f, ink);
            }
            if (Pointed >= 0 && Pointed < Marks.Count) Ring(vh, own + Marks[Pointed].At, MarkSize + 7f, float.MaxValue, AvInk.Ink, 1f);
            AvMesh.Quad(vh, own + new Vector2(0f, 12f), own + new Vector2(9f, -9f), own + new Vector2(0f, -4f), own + new Vector2(-9f, -9f), AvInk.Ink);
        }

        // A full circle, left open where it would go deeper than the room below the aircraft.
        private static void Ring(VertexHelper vh, Vector2 c, float r, float below, Color ink, float stroke = .6f)
        {
            const int parts = 96;
            Vector2 last = new Vector2(r, 0f);
            for (int i = 1; i <= parts; i++)
            {
                float a = Mathf.PI * 2f * i / parts;
                Vector2 next = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                if (Mathf.Min(last.y, next.y) >= -below) AvMesh.Segment(vh, c + last, c + next, stroke, ink);
                last = next;
            }
        }

        private static void Cone(VertexHelper vh, Vector2 c, float r, Color ink)
        {
            const int parts = 12;
            int first = vh.currentVertCount;
            vh.AddVert(c, ink, Vector4.zero);
            for (int i = 0; i <= parts; i++) vh.AddVert(Corner(c, r, Mathf.PI / 3f, i, parts * 6), ink, Vector4.zero);
            for (int i = 1; i <= parts; i++) vh.AddTriangle(first, first + i, first + i + 1);
        }

        // A diamond for hostile, a box for friendly, an octagon for the rest: the side reads without its colour. A stroke of 0 fills it.
        private static void Shape(VertexHelper vh, Vector2 at, App6Kind kind, float size, float stroke, Color ink)
        {
            int corners = kind is App6Kind.Hostile or App6Kind.Friendly ? 4 : 8;
            float r = kind == App6Kind.Hostile ? size * 1.3f : kind == App6Kind.Friendly ? size * 1.3f : size;
            float start = kind == App6Kind.Hostile ? 0f : Mathf.PI / corners;
            if (stroke <= 0f) { Filled(vh, at, r, corners, start, ink); return; }
            for (int i = 0; i < corners; i++) AvMesh.Segment(vh, Corner(at, r, start, i, corners), Corner(at, r, start, i + 1, corners), stroke, ink);
        }

        private static void Filled(VertexHelper vh, Vector2 at, float r, int corners, float start, Color ink)
        {
            int first = vh.currentVertCount;
            for (int i = 0; i < corners; i++) vh.AddVert(Corner(at, r, start, i, corners), ink, Vector4.zero);
            for (int i = 1; i + 1 < corners; i++) vh.AddTriangle(first, first + i, first + i + 1);
        }

        private static Vector2 Corner(Vector2 at, float r, float start, int i, int corners)
        {
            float a = start + i * Mathf.PI * 2f / corners;
            return at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
        }
    }

    private sealed partial class TargetPresenter
    {
        private sealed class ScopePart : AvPart
        {
            // shortcut: only the nearest contacts carry a number, more would cover each other; raise it with a larger scope.
            private const int MaxNumbers = 8;
            private const float Height = 292f, Below = 74f, Foot = Below + 16f, Head = 16f;
            private readonly ScopeGraphic graphic;
            private readonly TMP_Text halfLabel, fullLabel;
            private readonly TMP_Text[] numbers = new TMP_Text[MaxNumbers];
            private readonly List<TargetCandidate> shown = new List<TargetCandidate>(128);
            private readonly List<bool> held = new List<bool>(128);
            private readonly Action<int> onPick;
            private readonly List<int> nearest = new List<int>(128);
            private float heading, chosenKm, rangeKm, w, h;

            public ScopePart(RectTransform parent, Action<int> onPick)
            {
                this.onPick = onPick;
                Rect = AvLay.Child(parent, "TargetScope");
                var go = new GameObject("Scope", typeof(RectTransform), typeof(CanvasRenderer));
                go.transform.SetParent(Rect, false);
                graphic = go.AddComponent<ScopeGraphic>();
                AvLay.Fill(graphic.rectTransform);
                AvHit hit = AvHit.On(graphic);
                hit.Focusable = false; // the rows below do the same for a controller
                hit.Click = Click;
                AvTip.Set(graphic.rectTransform, MfdStrings.Tips.ScopeHelp);
                halfLabel = AvText.Make(Rect, "Half", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
                fullLabel = AvText.Make(Rect, "Full", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
                for (int i = 0; i < MaxNumbers; i++)
                {
                    numbers[i] = AvText.Make(Rect, "Number" + (i + 1), AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
                    AvLay.Show(numbers[i], false);
                }
                halfLabel.raycastTarget = fullLabel.raycastTarget = false;
                foreach (TMP_Text n in numbers) n.raycastTarget = false;
                Restyle();
            }

            public void Bind(List<TargetCandidate> contacts, List<Unit> selected, float chosen)
            {
                chosenKm = chosen;
                shown.Clear(); held.Clear(); nearest.Clear();
                foreach (TargetCandidate c in contacts)
                {
                    shown.Add(c);
                    held.Add(c.Unit != null && selected.Contains(c.Unit));
                    nearest.Add(nearest.Count);
                }
                nearest.Sort((a, b) => shown[a].DistanceKm.CompareTo(shown[b].DistanceKm));
                Draw();
            }

            public void SetHeading(float deg)
            {
                if (Mathf.Abs(Mathf.DeltaAngle(heading, deg)) < .5f) return;
                heading = deg;
                Draw();
            }

            /// <summary>Rings the contact whose row the player points at; -1 for none.</summary>
            public void Point(int index)
            {
                if (graphic.Pointed == index) return;
                graphic.Pointed = index;
                graphic.SetVerticesDirty();
            }

            private void Draw()
            {
                if (w < 1f) return;
                float radius = Mathf.Min(w * .5f - ScopeGraphic.MarkSize - 6f, h - Foot - Head);
                // The scope spans the nearest contacts; anything farther stands on its rim.
                float far = nearest.Count == 0 ? 0f : shown[nearest[Mathf.Min(MaxNumbers, nearest.Count) - 1]].DistanceKm;
                float range = rangeKm = TargetScope.Range(chosenKm, far, rangeKm);
                graphic.Radius = radius;
                graphic.Below = Below;
                graphic.Own = new Vector2(graphic.rectTransform.rect.center.x, graphic.rectTransform.rect.yMin + Foot);
                graphic.Marks.Clear();
                for (int i = 0; i < shown.Count; i++)
                {
                    TargetCandidate c = shown[i];
                    (float x, float y) = TargetScope.Place(c.BearingDeg, heading, c.DistanceKm, range, radius, Below);
                    graphic.Marks.Add(new ScopeMark { At = new Vector2(x, y), Kind = UnitApp6Kind(c.Unit), Held = held[i], Missile = c.Unit is Missile });
                }
                int used = 0;
                for (int n = 0; n < nearest.Count && n < MaxNumbers; n++)
                {
                    int i = nearest[n];
                    ScopeMark m = graphic.Marks[i];
                    if (shown[i].DistanceKm > range || !HasRoom(m.At.x, m.At.y)) continue;
                    m.Numbered = true;
                    graphic.Marks[i] = m;
                    TMP_Text number = numbers[used++];
                    AvText.Set(number, (i + 1).ToString());
                    AvLay.Place(number.rectTransform, w * .5f + m.At.x - 14f, h - Foot - m.At.y - 9f, 28f, 18f);
                    number.color = m.Held ? AvInk.Ink : App6Graphic.ColorFor(m.Kind);
                }
                for (int i = 0; i < MaxNumbers; i++) AvLay.Show(numbers[i], i < used);
                AvText.Set(halfLabel, AvNum.Fixed(range * .5f, range < 100f && range % 2f != 0f ? 1 : 0));
                AvText.Set(fullLabel, MfdStrings.Targets.Km(AvNum.Fixed(range, 0)));
                AvLay.Place(halfLabel.rectTransform, w * .5f - 24f, h - Foot - radius * .5f - 17f, 48f, 16f);
                AvLay.Place(fullLabel.rectTransform, w * .5f - 40f, h - Foot - radius - 17f, 80f, 14f);
                graphic.SetVerticesDirty();
            }

            // Asked from the nearest contact on, so in a crowd the nearest keeps its number and the rest are dots.
            private bool HasRoom(float x, float y)
            {
                const float size = ScopeGraphic.MarkSize * 2f + 2f;
                if (TargetScope.Covers(0f, 0f, x, y, size)) return false;
                foreach (ScopeMark m in graphic.Marks)
                    if (m.Numbered && TargetScope.Covers(m.At.x, m.At.y, x, y, size)) return false;
                return true;
            }

            private void Click(PointerEventData e)
            {
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(graphic.rectTransform, e.position, e.pressEventCamera, out Vector2 at)) return;
                int best = -1;
                float near = 22f * 22f;
                for (int i = 0; i < graphic.Marks.Count; i++)
                {
                    float d = (graphic.Own + graphic.Marks[i].At - at).sqrMagnitude;
                    if (d < near) { near = d; best = i; }
                }
                if (best >= 0) onPick(best);
            }

            public override float Measure(float width) => Height;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                w = s.W; h = s.H;
                Draw();
            }

            public override void Restyle()
            {
                halfLabel.color = fullLabel.color = AvInk.Dim;
                Draw();
            }
        }
    }
}
