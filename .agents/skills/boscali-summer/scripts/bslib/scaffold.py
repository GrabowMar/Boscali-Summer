"""Starting points for new code. Each template compiles as it stands, and each comes with the wiring it still needs."""

from __future__ import annotations

import re
from dataclasses import dataclass
from string import Template

from .domain import Facts
from .kit import Result
from .repo import NAMESPACE_SEGMENT, TESTS, BsError


@dataclass(frozen=True)
class Kind:
    files: tuple[tuple[str, str], ...]  # (path, content), both templates; no path means the text is for an existing file
    steps: tuple[str, ...]
    extension: bool = True  # lives in an extension, so --in is needed


UNIT = """using System;

namespace $Ns.Runtime;

/// <summary>TODO(scaffold): one sentence on what this unit adds, in the words a player or a mission maker would use.</summary>
internal sealed class ${Name}Unit : ExtensionUnit
{
    public override string UnitId => "$id";

    public override Type[] PatchTypes => Array.Empty<Type>();

    public override void Install(ModuleContext ctx)
    {
    }
}
"""

EXTENSION_MODULE = """using $Ns.Runtime;

namespace $Ns;

internal sealed class ${Name}Module : BoscaliExtension
{
    public override string Id => "$id";
    public override string DisplayName => "$Name";
    public override string Summary => "TODO(scaffold): four to six words";
    public override string Description => "TODO(scaffold): one sentence for the mission prompt.";
    public override bool AffectsBattlefield => false;

    protected override ExtensionUnit[] CreateUnits() => new ExtensionUnit[]
    {
        new ${Name}Unit(),
    };
}
"""

EXTENSION_GUIDE = """# $Name

TODO(scaffold): one sentence that says what this extension gives the player.

## Where to change what

| To change | Start at |
| --- | --- |
| TODO(scaffold) | `${Name}Unit` |

## Rules that no check can see

- TODO(scaffold): only what the code cannot show, with the reason. Delete this section if there is nothing.
"""

PORT = """namespace BoscaliSummer.Core.State;

/// <summary>TODO(scaffold): what one extension offers here to all others.</summary>
internal interface I${Name}Port
{
    int Count { get; }
}
"""

PORT_HUB = """namespace BoscaliSummer.Core.State;

/// <summary>TODO(scaffold): the same in one sentence, and which extension provides it. Every reader works without a provider.</summary>
internal static class ${Name}State
{
    internal static readonly StateSlot<I${Name}Port> Slot = new StateSlot<I${Name}Port>("$Name");

    internal static bool Available => Slot.Available;

    internal static int Count { get { I${Name}Port p = Slot.Current; return p != null ? p.Count : 0; } }

    internal static void ResetForScene() { }

    internal static void ClearBindings() => Slot.Unbind();
}
"""

PORT_MEMBER = """// 1. src/Core/State/<Hub>Ports.cs, in the interface:
    int $Name { get; }

// 2. src/Core/State/<Hub>State.cs, beside the other readers. The value without a provider is what every reader must live with:
    public static int $Name { get { I<Hub>Port p = Slot.Current; return p != null ? p.$Name : 0; } }

// 3. In the class that provides the port:
    public int $Name => 0;
"""

STATE_HUB = """using System;

namespace BoscaliSummer.Core.State;

/// <summary>TODO(scaffold): which event or value extensions share here, who raises it and when.</summary>
internal static class ${Name}State
{
    internal static event Action Changed;

    internal static void NotifyChanged() => Changed?.Invoke();

    internal static void ResetForScene() { }

    internal static void ClearBindings() => Changed = null;
}
"""

SETTING = """// 1. The property in the settings class of the unit it belongs to:
    public ConfigEntry<float> $Name { get; }

// 2. In its constructor. Pick the binder by who decides:
//    HostNumber, HostToggle, HostChoice  the host decides for everybody; the value is synced, no protocol change needed
//    ClientToggle, ClientLevel, ClientChoice  each player decides, shown in SETTINGS
//    Entry  config file only
//    The first number is the row's id in its table: unique there, never reused. The key is what players have in their config file: never rename it.
        $Name = s.HostNumber(9, "$Name", 60f, 15f, 180f, 15f,
            "What the config file says about it.",
            MfdStrings.Settings.$Name,
            "What the settings page says about it.",
            v => v.ToString("0", CultureInfo.InvariantCulture) + "s",
            tableSection: "SAME TABLE AS ITS NEIGHBOURS");

// 3. src/Core/Ui/MfdStrings.cs, class Settings:
        public const string $Name = "$NAME";
"""

PATCH = """using System;
using HarmonyLib;

namespace $Ns.Patches;

/// <summary>TODO(scaffold): what the game does here, and what this changes about it.</summary>
[HarmonyPatch(typeof(GroundVehicle), "TODO(scaffold)")]
internal static class ${Name}Patch
{
    private static void Postfix(GroundVehicle __instance)
    {
        try
        {
            if (__instance == null || __instance.disabled) return;
        }
        catch (Exception error)
        {
            PatchGuard.Report(nameof(${Name}Patch), error);
        }
    }
}
"""

RUNNER = """namespace $Ns.Runtime;

/// <summary>TODO(scaffold): what this keeps up to date.</summary>
internal sealed class $Name : ITickRunner, ISceneService
{
    private float elapsed;

    public void Tick(float dt)
    {
        elapsed += dt;
    }

    public void ResetForScene()
    {
        elapsed = 0f;
    }
}
"""

NET_MESSAGE = """using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;

namespace $Ns.Runtime;

[NetworkMessage]
internal struct ${Name}Request
{
    public byte Protocol;
    public byte Action;
}

[NetworkMessage]
internal struct ${Name}State
{
    public byte Protocol;
    public byte Value;
}

/// <summary>TODO(scaffold): what clients ask the host for here, and what the host tells them.</summary>
internal static class ${Name}Net
{
    // Raise it with every change to the fields above: peers with another number drop the message instead of misreading it.
    internal const byte ProtocolVersion = 1;

    private static byte value;

    internal static void Register(ModuleContext ctx)
    {
        ctx.AddNetMessage<${Name}Request>(WriteRequest, ReadRequest,
            onServer: NetChannels.HostCommandHandler<${Name}Request>(ctx, 0.25f, OnRequest));
        ctx.AddNetMessage<${Name}State>(WriteState, ReadState,
            onClient: NetChannels.ServerBroadcastHandler<${Name}State>("$Name", OnState));
        // The handler runs once the joining player's scene is loaded; without it a late joiner never learns the value.
        ctx.BindPeerAuth(SendTo);
        ctx.BindState(() => value = 0);
    }

    private static void OnRequest(Player player, ${Name}Request message)
    {
        if (message.Protocol != ProtocolVersion) return;
        value = message.Action;
        if (NetHub.Live != null) NetHub.Live.Broadcast(Current());
    }

    private static void OnState(${Name}State message)
    {
        if (message.Protocol == ProtocolVersion) value = message.Value;
    }

    private static void SendTo(INetworkPlayer player)
    {
        if (GameAccess.IsServer() && player != null && !player.IsHost && NetHub.Live != null) NetHub.Live.SendTo(player, Current());
    }

    private static ${Name}State Current() => new ${Name}State { Protocol = ProtocolVersion, Value = value };

    private static void WriteRequest(NetworkWriter w, ${Name}Request m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Action);
    }

    private static ${Name}Request ReadRequest(NetworkReader r) => new ${Name}Request { Protocol = r.ReadByte(), Action = r.ReadByte() };

    private static void WriteState(NetworkWriter w, ${Name}State m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Value);
    }

    private static ${Name}State ReadState(NetworkReader r) => new ${Name}State { Protocol = r.ReadByte(), Value = r.ReadByte() };
}
"""

AIRCRAFT_NET = """using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using UnityEngine;

namespace $Ns.Runtime;

[NetworkMessage]
internal struct ${Name}Intent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct ${Name}State
{
    public byte Protocol;
    public uint Aircraft;
    public byte Value;
}

/// <summary>TODO(scaffold): which system of the aircraft its pilot controls here and everybody sees.</summary>
internal static class ${Name}Net
{
    internal const byte ProtocolVersion = 1;
    internal const byte SetAction = 0;

    /// <summary>One component per aircraft that has the system; it adds itself in OnEnable and leaves in OnDisable.</summary>
    internal static readonly List<MonoBehaviour> Active = new List<MonoBehaviour>();

    private static readonly AircraftSystemNet<MonoBehaviour, ${Name}Intent, ${Name}State> Channel =
        new AircraftSystemNet<MonoBehaviour, ${Name}Intent, ${Name}State>(
            "$id",
            ProtocolVersion,
            Active,
            component => component.GetComponent<Aircraft>(),
            aircraft => aircraft != null && !aircraft.disabled,
            (action, value) => action == SetAction && value <= 1 ? 0.25f : -1f,
            (protocol, action, value) => new ${Name}Intent { Protocol = protocol, Action = action, Value = value },
            UnpackIntent,
            BuildState,
            UnpackStateHeader,
            ApplyServerIntent,
            ApplyClientState);

    internal static void Register(ModuleContext ctx)
    {
        ctx.AddNetMessage<${Name}Intent>(WriteIntent, ReadIntent, onServer: Channel.ReceiveIntent);
        ctx.AddNetMessage<${Name}State>(WriteState, ReadState, onClient: Channel.ReceiveState);
        Channel.BindLifecycle(ctx);
    }

    /// <summary>From the pilot's cockpit: asks the host, or applies at once when this is the host.</summary>
    internal static void Request(Aircraft aircraft, byte value) => Channel.SendIntent(aircraft, SetAction, value);

    private static void ApplyServerIntent(Aircraft aircraft, byte action, byte value)
    {
        Channel.Broadcast(aircraft);
    }

    private static void ApplyClientState(Aircraft aircraft, ${Name}State message)
    {
    }

    private static bool BuildState(Aircraft aircraft, out ${Name}State state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        state = new ${Name}State { Protocol = ProtocolVersion, Aircraft = aircraft.persistentID.Id };
        return true;
    }

    private static void UnpackIntent(${Name}Intent message, out byte protocol, out byte action, out byte value)
    {
        protocol = message.Protocol;
        action = message.Action;
        value = message.Value;
    }

    private static void UnpackStateHeader(${Name}State message, out byte protocol, out uint aircraftId)
    {
        protocol = message.Protocol;
        aircraftId = message.Aircraft;
    }

    private static void WriteIntent(NetworkWriter w, ${Name}Intent m) => AircraftSystemNet.WriteByteIntent(w, m.Protocol, m.Action, m.Value);

    private static ${Name}Intent ReadIntent(NetworkReader r) =>
        AircraftSystemNet.ReadByteIntent(
            r,
            ProtocolVersion,
            p => new ${Name}Intent { Protocol = p },
            (p, a, v) => new ${Name}Intent { Protocol = p, Action = a, Value = v });

    private static void WriteState(NetworkWriter w, ${Name}State m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.Aircraft);
        w.WriteByte(m.Value);
    }

    private static ${Name}State ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new ${Name}State { Protocol = protocol };
        return new ${Name}State { Protocol = protocol, Aircraft = r.ReadPackedUInt32(), Value = r.ReadByte() };
    }
}
"""

MAP_LAYER = """using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace $Ns.Presentation;

/// <summary>TODO(scaffold): what this draws on the tactical map.</summary>
internal sealed class $Name : TacticalMapLayerBase, ISceneService
{
    protected override string LayerObjectName => "Boscali $Name";
    protected override int VectorCapacity => 512;
    // Drawn again when this number changes or the map moves, not every frame: raise it with the data.
    protected override int DataRevision => 0;

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx)
    {
        viewport.DrawWorldRing(buffer, 0f, 0f, 5000f, 1.5f * inverseScalePx, new Rgba(1f, 0.78f, 0.35f, 0.86f), 32);
    }
}
"""

MFD_PAGE = """using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace $Ns.Presentation;

/// <summary>TODO(scaffold): what the player reads or does on this page.</summary>
internal sealed class $Name : MfdPage
{
    public $Name()
        : base(MfdSlots.Rad, "$NAME", "Boscali.$Name", false, MfdMount.Wrap, (AvIcon.Radio, "MAIN"))
    {
        Rail = new MfdRailInfo("$NAME", AvIcon.Radio, MfdRailGroup.System, 2);
    }

    protected override void Compose(AvConsole console)
    {
        AvFlow page = console.Page(0);
        var card = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "STATUS"));
        var row = card.Flow.Add(new AvRow(card.Flow.Content, OnSelect));
        AvTip.Set(row.Rect, "TODO(scaffold): what a click on this row does.");
        console.Footer.Set("READY");
    }

    private void OnSelect()
    {
    }
}
"""

DOMAIN_TEST = """using $Ns.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class ${Name}Tests
{
    public static void Run()
    {
        TestRunner.BeginSuite("$Name");
        TestRunner.Run("TODO(scaffold): what must hold, as a sentence", () =>
        {
            TestRunner.AssertEqual(2, 1 + 1, "replace with the rule under test");
        });
    }
}
"""

_IN_UNIT = "In Install(ModuleContext ctx) of the unit it belongs to (bs modules $Ext): "
KINDS: dict[str, Kind] = {
    "unit": Kind((("src/Features/$Ext/Runtime/${Name}Unit.cs", UNIT),), (
        "src/Features/$Ext/${Ext}Module.cs, CreateUnits(): add `new ${Name}Unit(),` after every unit it depends on",
        "Needs another unit's service? Give the unit `public override string[] DependsOnUnits => new[] { \"<id>\" };`",
        "Draws or plays only for the local player? Give it `public override bool ClientOnly => true;`",
    )),
    "extension": Kind((("src/Features/$Name/${Name}Module.cs", EXTENSION_MODULE), ("src/Features/$Name/Runtime/${Name}Unit.cs", UNIT), ("src/Features/$Name/AGENTS.md", EXTENSION_GUIDE)), (
        "src/FeatureRegistry.cs, Compose(): add `new Features.$Name.${Name}Module(),`",
        "Does it change the battlefield? `AffectsBattlefield => true`, and its id goes into BattlefieldModules in src/Core/Game/MissionProfile.cs; into VanillaPlus there too if ordinary missions run it",
        "llms.txt at the root: add its line under Extensions",
    ), extension=False),
    "port": Kind((("src/Core/State/${Name}Ports.cs", PORT), ("src/Core/State/${Name}State.cs", PORT_HUB)), (
        "src/Core/State/CoreStateRegistry.cs: add `StateHub.Register(nameof(${Name}State), ${Name}State.ResetForScene, ${Name}State.ClearBindings);`",
        "The provider implements I${Name}Port. In Install of its unit: `ctx.BindPort(${Name}State.Slot, provider);`",
        "Readers in other extensions use ${Name}State only, and are written for the case that nothing is bound",
    ), extension=False),
    "port-member": Kind((("", PORT_MEMBER),), (
        "Find the hub, its interface and its provider: bs trace <Hub>State",
        "Implement the member in every provider and test fake: bs check names those left out",
    ), extension=False),
    "state-hub": Kind((("src/Core/State/${Name}State.cs", STATE_HUB),), (
        "src/Core/State/CoreStateRegistry.cs: add `StateHub.Register(nameof(${Name}State), ${Name}State.ResetForScene, ${Name}State.ClearBindings);`",
        "Subscribe through `ctx.BindState(() => ${Name}State.Changed += OnChanged, () => ${Name}State.Changed -= OnChanged);`",
        "One extension answers questions for the others? That is a port: bs scaffold port $Name",
    ), extension=False),
    "setting": Kind((("", SETTING),), (
        "Find the class and the neighbouring rows: bs config <section>",
        "nomodkit keeps a snapshot of every key: a new one is added there too",
    ), extension=False),
    "patch": Kind((("src/Features/$Ext/Patches/${Name}Patch.cs", PATCH),), (
        "Is the method patched already? bs patches <method>. Two patches on one method need a declared order",
        "Private target: `private static MethodBase TargetMethod() => GameRefs.<Group>.<Member>;` with `private static bool Prepare() => TargetMethod() != null;`, and the accessor in src/Core/Game",
        "List it in PatchTypes of the unit it belongs to: `typeof(${Name}Patch),`",
    )),
    "runner": Kind((("src/Features/$Ext/Runtime/$Name.cs", RUNNER),), (
        _IN_UNIT + '`ctx.AddRunner(new $Name(), TickMask.Frame, NetRole.Server, subsystem: "$id", resetOrder: 50);`',
        "NetRole.Any runs on clients too; subsystem is the switch missions can turn off, null for none",
    )),
    "net-msg": Kind((("src/Features/$Ext/Runtime/${Name}Net.cs", NET_MESSAGE),), (
        _IN_UNIT + "`${Name}Net.Register(ctx);`",
        "Keep the literal ctx.AddNetMessage<...> calls: nomodkit's wire test reads them",
    )),
    "aircraft-net": Kind((("src/Features/$Ext/Runtime/${Name}Net.cs", AIRCRAFT_NET),), (
        _IN_UNIT + "`${Name}Net.Register(ctx);`",
        "Replace MonoBehaviour by the component that holds the system, and fill BuildState, ApplyServerIntent and ApplyClientState",
    )),
    "map-layer": Kind((("src/Features/$Ext/Presentation/$Name.cs", MAP_LAYER),), (
        _IN_UNIT + "`if (!Application.isBatchMode) ctx.AddSceneService<$Name>(75);`",
    )),
    "mfd-page": Kind((("src/Features/$Ext/Presentation/$Name.cs", MFD_PAGE),), (
        _IN_UNIT + "`if (!Application.isBatchMode) ctx.AddMfdPage(new $Name());`",
        "Give it its own slot in MfdSlots and move the texts to MfdStrings",
    )),
    "domain-test": Kind(((f"{TESTS}/Suites/${{Name}}Tests.cs", DOMAIN_TEST),), (
        "The runner finds the suite by itself, and the test project compiles every file under src/Features/*/Domain",
        "Run it: bs test $Name",
    )),
}


def scaffold(facts: Facts, kind: str, name: str, extension: str | None = None, write: bool = False) -> Result:
    plan = KINDS[kind]
    name = _stem(kind, name)
    if not re.fullmatch(r"[A-Z][A-Za-z0-9]*", name):
        raise BsError(f"'{name}' is not a PascalCase name")
    if plan.extension:
        extension = next((e for e in facts.repo.extensions if extension and e.lower() == extension.lower()), None)
        if not extension:
            raise BsError(f"say where it belongs: --in {'|'.join(facts.repo.extensions)}")
    owner = extension if plan.extension else name
    words = {
        "Name": name, "NAME": " ".join(re.findall(r"[A-Z]+(?![a-z])|[A-Z]?[a-z0-9]+", name)).upper(), "Ext": owner,
        "Ns": "BoscaliSummer.Features." + NAMESPACE_SEGMENT.get(owner, owner), "id": re.sub(r"(?<=[a-z0-9])(?=[A-Z])", "-", name).lower(),
    }

    def fill(text: str) -> str:
        return Template(text).safe_substitute(words)

    files = [(fill(path), fill(content)) for path, content in plan.files]
    steps = [fill(step) for step in plan.steps]
    if write:
        for path, _ in files:
            if path and (facts.repo.root / path).exists():
                raise BsError(f"{path} exists already")
        for path, content in files:
            if path:
                target = facts.repo.root / path
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(content.encode("utf-8"))  # not write_text: that would write CRLF on Windows
    lines = []
    for path, content in files:
        if write and path:
            lines.append(f"wrote {path}")
        else:
            lines += [f"// ---- {path} ----" if path else "// ---- lines for files that exist ----", content.rstrip("\n"), ""]
    lines += ["Then:", *(f"  {n}. {step}" for n, step in enumerate(steps, 1)), f"  {len(steps) + 1}. bs check: names every step left open, and every TODO(scaffold)"]
    return Result(lines, {"files": [{"path": p, "content": c} for p, c in files], "steps": steps})


def _stem(kind: str, name: str) -> str:
    """Drops an ending the template adds itself, so 'FooUnit' and 'Foo' give the same unit."""
    if kind in ("port", "port-member") and re.match(r"I[A-Z][a-z]", name):
        name = name[1:]
    ending = {"unit": "Unit", "extension": "Module", "port": "Port", "state-hub": "State", "patch": "Patch", "net-msg": "Net", "aircraft-net": "Net", "domain-test": "Tests"}.get(kind)
    return name.removesuffix(ending) if ending and name != ending else name
