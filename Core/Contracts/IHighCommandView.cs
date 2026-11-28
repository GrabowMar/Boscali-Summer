using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IHighCommandView
    {
        bool Available { get; }

        string Status { get; }

        float AgeSeconds { get; }

        IReadOnlyList<CommanderView> Commanders { get; }

        IReadOnlyList<CommanderLogLine> Log { get; }

        bool TryPickStrikePost(FactionHQ attacker, float nearX, float nearZ, float maxMetres,
                               Predicate<int> skip, out CommandPostTarget target);
    }

    internal sealed class CommanderView
    {
        public int Id { get; }

        public int Tier { get; }

        public int ParentId { get; }

        public bool IsFriendly { get; }

        public bool Alert { get; }
        public string Name { get; }

        public string Rank { get; }
        public string Role { get; }

        public string Site { get; }

        public string Bonus { get; }
        public string Bio { get; }
        public int PortraitSeed { get; }

        public Sprite Portrait { get; }

        public float IntelAge { get; }

        public float X { get; }
        public float Z { get; }

        public int Bounty { get; }

        public bool BountyClaimed { get; }

        public CommanderView(int id, int tier, bool isFriendly, bool alert, string name, string rank, string role, string site,
            string bonus, string bio, int portraitSeed, Sprite portrait, float intelAge, float x, float z, int bounty, bool bountyClaimed, int parentId = -1)
        {
            Id = id; Tier = tier; IsFriendly = isFriendly; Alert = alert; Name = name ?? ""; Rank = rank ?? ""; Role = role ?? "";
            Site = site ?? ""; Bonus = bonus ?? ""; Bio = bio ?? ""; PortraitSeed = portraitSeed; Portrait = portrait;
            IntelAge = intelAge; X = x; Z = z; Bounty = bounty; BountyClaimed = bountyClaimed; ParentId = parentId;
        }
    }

    internal readonly struct CommandPostTarget
    {
        public readonly int Id;

        public readonly Unit Post;

        public readonly float X, Y, Z;
        public readonly string Rank, Name, Role, Site;

        public readonly int Bounty;

        public CommandPostTarget(int id, Unit post, float x, float y, float z, string rank, string name, string role, string site, int bounty)
        { Id = id; Post = post; X = x; Y = y; Z = z; Rank = rank; Name = name; Role = role; Site = site; Bounty = bounty; }
    }
}
