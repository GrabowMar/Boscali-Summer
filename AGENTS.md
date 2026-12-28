# Boscali Summer

A mod for the flight game *Nuclear Option* 0.35: aircraft, vehicles and weapons, a ground war led by AI generals, a wing of AI pilots, weather, radio and new cockpit displays. It is one BepInEx 5 plugin for Unity 6.3 (`netstandard2.1`, C# 12) with HarmonyX patches and Mirage networking. [README.md](README.md) is written for players, [CHANGELOG.md](CHANGELOG.md) is newest first, [GLOSSARY.md](GLOSSARY.md) fixes the words we use.

## Ask `bs` first, open files second

`./bs` (`bs` in a Windows shell) answers from an index that follows your edits. References and type errors come from the C# compiler, with or without the game installed.

| You want to | Run |
|---|---|
| find the code for something you can describe | `./bs find "late joiner gets the trenches"` |
| know a symbol, file or area before you change it | `./bs context <symbol, path or area>` |
| read one type or member of a long file | `./bs outline <path>`, `./bs show <Type.Member>` |
| see who calls, reads or implements something | `./bs callers <Type.Member>`, `./bs refs <symbol>` |
| follow a port or event from one extension to the others | `./bs trace <hub, port or event>` |
| see which patches already touch a game type | `./bs patches <type>` |
| start a setting, port, message, patch, page, map layer, unit, extension or test | `./bs scaffold <kind> <Name> --in <Extension>` |
| rename something, or move members to another file | `./bs rename`, `./bs split` |
| know whether the work is done | `./bs check` |

`./bs --help` lists the rest. On a machine that cannot build yet, run `./bs doctor --setup` once.

## Where things are

- `src/Features/<Extension>/` holds what players get. Every extension can be switched off by itself and never names another one. Its shape is described in [src/Features/AGENTS.md](src/Features/AGENTS.md).
- `src/Core/` holds what extensions share: the kernel that loads them, ports between them, networking, access to private game members, UI kit, AI, effects. The map is in [src/Core/AGENTS.md](src/Core/AGENTS.md).
- **Read the `AGENTS.md` nearest to a file before you edit it.** It names the types that matter in that area and the rules no check can see.
- `tests/BoscaliSummer.Tests` runs the pure logic without the game, `tests/AvionicsLib` compiles the game-free part of Core by itself ([README](tests/AvionicsLib/README.md)).
- `assets/*.bsa` are packed art and sounds in Git LFS. Tests that need a pack say so and are skipped while it is only a pointer.
- `../nomodkit`, a separate checkout, holds the asset sources, the in-game test hooks and further tests of this mod.

## Rules that no check can see

- **The host decides.** What changes the battlefield runs on the host, behind `GameAccess.IsServer()`. A client sends a request and shows what the host reports. Players join at any time: whatever clients show needs a replay for late joiners.
- **Some names belong to others.** Section and key names are in players' config files, message layouts are on both ends of a connection, and `nomodkit` calls members by name, private ones too. `./bs context` warns about the last kind when that checkout is present; [the multiplayer skill](.agents/skills/boscali-multiplayer-and-simhooks/SKILL.md) lists them.
- **An empty port is normal.** The extension behind it may be off. Code that reads a port works without it.
- **Take game members from code that already uses them** (`./bs uses <game type>`). The type check cannot judge a member that no file has used before, so it lists it as a first use: confirm each one or say that you could not.
- **Players read what you write on screen.** Texts are in `MfdStrings`, in plain words, without names from the code.
- **Comments and guides are part of the change.** A type starts with one sentence that says what it does in words someone would search for. If the change makes a line in a guide untrue, correct it in the same commit; put a trap you fell into where the next one will look.

The rules that a check does enforce, each with its reason: `./bs rules`.

## Done means

1. `./bs check` ends with `all passed`. It covers rules, guides, types and the suites your edit can affect. `./bs check --full` runs all of them, `./bs check --self-test` tests `bs` itself after a change to it.
2. New logic without game types is in `Domain/` and has a suite (`./bs scaffold domain-test <Name> --in <Extension>`); suites are found by name.
3. Your report names what only the running game can show, and what you did not check.

With the game installed, also build the plugin, with no warnings: `dotnet build BoscaliSummer.sln -c Release -nologo --no-restore -p:GameDir="<install>"`. In the maintainer's Windows workspace dot-source `..\..\activate.ps1` first: it puts the .NET 8 SDK and `nomod` on the path.

## Skills

Read the one that fits the task; none is loaded by itself.

| Read | When |
|---|---|
| [boscali-summer](.agents/skills/boscali-summer/SKILL.md) | you make any change: how to pick the right seam, recipes for each kind of change, debugging |
| [boscali-extensions-and-synergies](.agents/skills/boscali-extensions-and-synergies/SKILL.md) | you create or split an extension or unit, or one extension needs something from another |
| [boscali-multiplayer-and-simhooks](.agents/skills/boscali-multiplayer-and-simhooks/SKILL.md) | you touch a network message, host authority, late joining, a config key or a name `nomodkit` uses |
| [avionics-ui](.agents/skills/avionics-ui/SKILL.md) | you add or change a cockpit page, HUD element, map layer or sound |
| [boscali-airframes](.agents/skills/boscali-airframes/SKILL.md) | you add or change an aircraft, vehicle, drone, weapon or livery |

## Agent skills

Settings for the engineering skills of [mattpocock/skills](https://github.com/mattpocock/skills).

### Issue tracker

GitHub issues of this repository, through `gh`. See [.agents/issue-tracker.md](.agents/issue-tracker.md).

### Triage labels

The five default roles. See [.agents/issue-tracker.md](.agents/issue-tracker.md#triage-labels).

### Domain docs

One context: [GLOSSARY.md](GLOSSARY.md). Decisions stand as a reason next to the rule they led to, in `./bs rules` and the area guides; the older decision records are in `nomodkit` under `mods/boscalisummer/docs/adr`.

### Coding standards

`./bs rules` is the standard, `./bs review` applies it to the edited files. What needs judgement is under "Rules that no check can see" here and in the area guides.
