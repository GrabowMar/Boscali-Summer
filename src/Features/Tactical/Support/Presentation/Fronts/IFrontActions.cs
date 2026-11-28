using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal interface IFrontActions
    {
        void SetDirective(Front front, FrontDirective directive);

        bool Queue(Front front, ProgrammeId id, byte kind, bool hasPoint = false, float u = 0f, float v = 0f);
        bool QueueAsat(int trackId) => false;

        void Donate(Front front, ushort row, int amount);

        bool MoveTruck(int truck, float x, float z);
        void SelectFront(Front front);

        void SelectNode(int nodeId);
        void Hop(int nodeId);
        void Burn(int nodeId);
        void Drop(int nodeId);

        void DropAll();

        void Purge();

        void SelectTeam(int slot);
        void SelectTarget(int targetId);
        void TeamOrder(int slot, int verb);
        void TeamMission(int slot, int missionKind, int targetId);

        void Sweep();

        void Touch();

        void RelocateBird(int birdKind, float u, float v);
        bool Retime(int birdKind, bool advance) => false;
        bool BookPass(int birdKind, Vector2 world) => false;
        bool CancelPass(int birdKind) => false;
        bool SendOrbitalTarget(int contactId) => false;

        ISpaceFeedActions Orbit { get; }
    }

    internal readonly struct ColumnTab
    {
        public readonly string Label;
        public readonly AvIcon Icon;
        public readonly RectTransform Panel, ArtTarget;
        public ColumnTab(string label, AvIcon icon, RectTransform panel, RectTransform artTarget = null)
        {
            Label = label; Icon = icon; Panel = panel; ArtTarget = artTarget != null ? artTarget : panel;
        }
    }

    internal interface IFrontRoom
    {
        void Build(RectTransform hero, float w, float h, RectTransform column, float cw, float ch);

        IReadOnlyList<ColumnTab> Column { get; }

        int TakeTab();
        void Paint(FrontRoomView v);

        bool Tick(UnityEngine.Vector2 mouse);

        BoscaliSummer.Core.Ui.CursorShape Cursor(UnityEngine.Vector2 mouse);

        bool CancelMode();

        void EndPicks();
    }
}
