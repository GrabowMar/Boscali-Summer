using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Command.Domain
{
    internal enum StrItemKind : byte { None = 0, Effort = 1, Proposal = 2, Front = 3, Sortie = 4, Post = 5 }

    internal readonly struct StrItemId : IEquatable<StrItemId>
    {
        public readonly StrItemKind Kind;
        public readonly int Key;
        public StrItemId(StrItemKind kind, int key) { Kind = kind; Key = key; }
        public bool IsNone => Kind == StrItemKind.None;
        public static StrItemId None => default;
        public bool Equals(StrItemId other) => Kind == other.Kind && Key == other.Key;
        public override bool Equals(object obj) => obj is StrItemId o && Equals(o);
        public override int GetHashCode() => ((int)Kind << 24) ^ Key;
        public static bool operator ==(StrItemId a, StrItemId b) => a.Equals(b);
        public static bool operator !=(StrItemId a, StrItemId b) => !a.Equals(b);
    }

    [Flags] internal enum StrLayers : byte { None = 0, Fronts = 1, Operation = 2, Sorties = 4, All = 7 }

    internal struct StrUiState
    {
        public StrItemId Selected, Hover;
        public bool ShowFronts, ShowOperation, ShowSorties;
        public float ReplanArmedUntil;
        public string Notice;
        public float NoticeUntil;
    }

    internal enum StrActionKind : byte { Pick, Replan, Posture, Accept, BuyConvoy, Donate }

    internal enum StrWhy : byte
    {
        None, NoBoard, Stale, Pending, Locked, Gone, NoOperation, SamePosture,
        NotOffered, BoardFull, NoFunds, Cooldown, Forbidden,
    }

    internal readonly struct StrAct
    {
        public readonly StrWhy Why;
        public readonly string Text;
        public readonly bool Sent;
        public StrAct(StrWhy why, string text, bool sent = false) { Why = why; Text = text ?? ""; Sent = sent; }
        public bool Allowed => Why == StrWhy.None;
    }

    internal interface IStrVerbs
    {
        bool Pick(int proposalId, int revision);
        bool Cancel(int operationId, int revision);
        bool Posture(TheaterWarPosture posture);
        void Accept(int contractId);
        bool BuyConvoy(int index);
        bool Donate(float amount);
    }

    internal interface IStrHub
    {
        StrViewModel Current { get; }
        int Revision { get; }
        StrUiState Ui { get; }
        void Select(StrItemId id, bool focusMap);
        void Hover(StrItemId id);
        void Unhover(StrItemId id);
        void ClearSelection();
        StrAct Run(StrActionKind kind, StrItemId id, int arg = 0);
        void SetLayer(StrLayers layer, bool on);
    }

    internal struct StrPostIn
    {
        public int Id, Bounty;
        public string Name, Rank, Role, Site, Trait;
        public float IntelAge, X, Z;
        public bool BountyCapped;
    }

    internal struct StrOfficerIn
    {
        public int Id, ParentId, Tier;
        public bool Own, Alert, Confirmed;
        public string Name, Rank, Role, Site, Trait;
        public float IntelAge, X, Z;
        public Sprite Portrait;
    }

    internal struct StrConvoyIn
    {
        public string Name, Composition;
        public float Cost, Cooldown;
    }

    internal struct StrFeeds
    {
        public int Stamp;
        public bool IsHost;
        public ulong LocalId;
        public string FactionCode;
        public bool HasOwn;
        public float OwnX, OwnZ;

        public bool WarAvailable;
        public TheaterViewState WarState;
        public TheaterWarSnapshot War;
        public float WarAgeSeconds, WarSincePublished, WaitSeconds;
        public bool WarCanCommand, WarPending;
        public TheaterCommandResult WarLast;

        public bool SortiesAvailable, SortiesFresh, SortieActionPending;
        public IReadOnlyList<SecondaryObjectiveView> Sorties;
        public int SortieActiveLimit;

        public bool PostsAvailable;
        public float PostsAgeSeconds;
        public StrPostIn[] Posts;
        public int PostCount;

        public bool StaffPresent;
        public string StaffStatus;
        public StrOfficerIn[] Officers;
        public int OfficerCount;
        public string PickerPrompt;
        public int KnownAirDefence;

        public TheaterCensus Census;
        public float CensusAgeSeconds;

        public bool SupplyKnown;
        public bool DonationForbidden;
        public float Allocation;
        public float DonateCooldown;
        public StrConvoyIn[] Convoys;
        public int ConvoyCount;
    }
}
