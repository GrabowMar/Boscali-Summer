using System;
using System.Collections;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.Networking;
using BoscaliSummer.Features.Support.Configuration;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal enum SupportPool : byte
    {
        Strike = 0,
        Cyber = 1
    }

    internal interface ISupportHost
    {
        SupportSettings Settings { get; }
        ManualLogSource Logger { get; }
        VanillaSupportCatalog Vanilla { get; }
        int SceneGeneration { get; }
        int OpenSpaceWindow(FactionHQ owner, GlobalPosition point, float radius, BirdKind source,
            float minimumSpeed, float maximumSpeed);

        int OpenOpticalWindow(FactionHQ owner, GlobalPosition point, float baseRadius, out SupportResult refusal);

        bool TryReserve(FactionHQ owner, SupportPool pool);
        void Release(FactionHQ owner, SupportPool pool);
        void Run(IEnumerator routine);

        void ReportContacts(int requestId, int contacts);

        void ReportTti(int requestId, float seconds);

        void TrackCruiseStrike(int requestId, ulong requesterId, FactionHQ owner, GlobalPosition target, Missile first);

        void AddCruiseMissile(ulong requesterId, int requestId, Missile missile);

        bool StartCyberPerk(FactionHQ owner, SupportActionId package, GlobalPosition target, float power, float durationBonus = 1f);

        SupportResult StartSofRecon(FactionHQ owner, GlobalPosition target, float power);

        SupportResult StartSofSabotage(FactionHQ owner, GlobalPosition target, float power, out bool succeeded);

        FrontSides Facts(FactionHQ owner);

        int BirdsCovering(FactionHQ owner, GlobalPosition at);

        SupportResult StartOverwatch(FactionHQ owner, GlobalPosition at, float radius, int units, float seconds, out int followed);

        SupportResult StartSiphon(FactionHQ owner, float power, out int taken);

        SupportResult StartDirectAction(Player pilot, GlobalPosition at, float power);
    }

    internal readonly struct SupportContext
    {
        public readonly Player Player;
        public readonly FactionHQ Owner;
        public readonly GlobalPosition Target;
        public readonly int RequestId;
        public readonly ISupportHost Host;
        public readonly SpaceActionTransaction SpaceTask;

        public readonly TaskedLaunchJob Tasked;

        public readonly float Power;

        public readonly bool MarkSnapped, MarkSar;

        public SupportContext(Player player, GlobalPosition target, int requestId, ISupportHost host,
            SpaceActionTransaction spaceTask = null, TaskedLaunchJob tasked = null, float power = 1f, bool markSnapped = false, bool markSar = false)
        {
            MarkSnapped = markSnapped; MarkSar = markSar;
            Power = FrontRules.Sane(power);
            Player = player;
            Owner = player == null ? null : player.HQ;
            Target = target;
            RequestId = requestId;
            Host = host;
            SpaceTask = spaceTask;
            Tasked = tasked;
        }

        public SupportSettings Settings => Host.Settings;
        public ManualLogSource Logger => Host.Logger;
    }

    internal interface ISupportAction
    {
        SupportResult Execute(in SupportContext context);
    }

    internal static class SupportNaming
    {
        public const string Prefix = "BoscaliSummer:Support:";

        public static string Unique(string kind, in SupportContext context) =>
            Prefix + kind + ":" + Core.Contracts.PlayerIdentity.Of(context.Player) + ":" +
            context.RequestId;
    }

    internal sealed class SupportActionDefinition
    {
        public readonly SupportActionId Id;
        public readonly string Name;
        public readonly string Description;
        public readonly ISupportAction Action;
        public readonly SpaceBirdRequirement RequiredBird;
        public readonly BirdTask? SpaceTask;
        public readonly float TaskSeconds;
        public readonly bool RequiresPhysicalLaunch;

        private readonly ConfigEntry<bool> enabled;
        private readonly Func<bool> available;

        public SupportActionDefinition(
            SupportActionId id, string name, string description,
            ConfigEntry<bool> enabled, ISupportAction action,
            SpaceBirdRequirement requiredBird = SpaceBirdRequirement.None, BirdTask? spaceTask = null,
            float taskSeconds = 0f, bool requiresPhysicalLaunch = false, Func<bool> available = null)
        {
            this.available = available;
            Id = id;
            Name = name;
            Description = description;
            this.enabled = enabled;
            Action = action;
            RequiredBird = requiredBird;
            SpaceTask = spaceTask;
            TaskSeconds = taskSeconds;
            RequiresPhysicalLaunch = requiresPhysicalLaunch;
        }

        public bool Enabled => enabled == null || enabled.Value;

        public bool Present => available == null || available();
    }
}
