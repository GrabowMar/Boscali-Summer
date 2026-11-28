using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation
{
    internal enum FeedImageKind : byte { None, Optical, Sar }

    internal struct FeedBracketView
    {
        public int Id;
        public float U, V;
        public ProbableClass Class;
        public bool Marked, Selected;
        public string Label;
    }

    internal struct FeedBriefView
    {
        public bool Has, Marked, FixedPoint, Moving;
        public int Id;
        public byte Percent;
        public ProbableClass Class;
        public string Title, Grid;

        public float Left;

        public float X, Z;
    }

    internal struct FeedStrikeView
    {
        public bool Has, Held, OnPicture;
        public float Eta, Radius, U, V;
    }

    internal struct FeedBirdView
    {
        public string State;
        public AvState Tone;
    }

    internal sealed class SpaceFeedView
    {
        public const int MaxBrackets = 16;

        public bool Ground, ThreatActive;
        public string Threat = "";
        public FeedImageKind ImageKind;
        public Texture Image;
        public float ImageAspect = 1.6f;
        public string Refusal = "";
        public readonly List<FeedBracketView> Brackets = new List<FeedBracketView>(MaxBrackets);
        public BirdKind Source;
        public DownlinkMode Mode;

        public float Zoom = 1f;

        public bool HasLook;
        public float LookU, LookV, LookKm;

        public string LookNote = "";

        public int Link = 1, Packets, PacketsTotal = SpaceFeedRules.ResolvePackets;

        public readonly string[] Telemetry = { "", "", "", "", "" };
        public FeedStrikeView Strike;

        public Texture PostTexture;
        public string Status = "";
        public AvState StatusTone = AvState.Inert;

        public string NoContacts = "";
        public AvState NoContactsTone = AvState.Inert;
        public int SelectedId;
        public bool CanConfirm, CanSend, ConfirmFull, ZoomEnabled = true;
        public int SendCount;
        public string ConfirmHelp = "", SendHelp = "";

        public readonly FeedBirdView[] Birds = new FeedBirdView[3];
        public string ConstellationMeta = "";
        public string Words = "";
        public AvState WordsTone = AvState.Inert;

        public float ImageAge = -1f;
        public bool ImageStale;
        public FeedBriefView Brief;

        public bool Posted;
    }

    internal interface ISpaceFeedActions
    {
        void SelectEntry(int id);
        void Confirm();
        void Send();
        void SetSource(BirdKind source);

        void CycleZoom();

        void SetZoom(float zoom);

        void Pan(float dx, float dz);
        void ResetLook();
        void SetMode(DownlinkMode mode);

        void SendToTasked();
    }
}
