---
name: boscali-summer
description: Use when changing, debugging, testing or reviewing any code of Boscali Summer - finding the code behind something players see, choosing where new behaviour belongs, adding a setting, patch, tick, message, port or test, or splitting and renaming code.
---

# Changing Boscali Summer

## Steps

1. **Find the owner.** `./bs find "<what the player sees, or what the code does>"`, then `./bs context <symbol>` on the best hit. It prints members, readers, wiring, tests, the guides to read and who else holds the name. Done when you can say which type owns the behaviour, on which side it runs (host, every client, the local player) and who reads it.
2. **Choose the seam** in the table below. Extending what is there beats adding beside it: `./bs trace`, `./bs patches` and `./bs refs` show what is there.
3. **Change it.** Anything new starts with `./bs scaffold <kind> <Name> --in <Extension>` (`--write` creates the files). Its "Then" list is the wiring: one edit per item, none optional.
4. **Check it.** `./bs check` until it ends with `all passed`. It names every wiring step left open and every game member no file has used before.
5. **Report** what you changed, what only the running game can show, and each first use you could not confirm.

## Which seam

| The behaviour | Belongs in | Scaffold |
|---|---|---|
| follows from numbers alone | a type in `Domain/` without game types, called by the runtime class | `domain-test` |
| happens every frame or every few seconds | `ctx.AddRunner`, `ctx.EveryFrame` or `ctx.Every` in a unit's `Install`, with the `NetRole` of the side that owns it | `runner` |
| follows something the game does | an event or hub that already reports it, else a Harmony patch on the method | `patch` |
| is a choice of the host or the player | a setting | `setting` |
| belongs to one extension and is wanted by another | a member of a port both know, else a new port | `port-member`, `port` |
| has to reach another machine | a network message; read the multiplayer skill | `net-msg`, `aircraft-net` |
| is drawn on the map, a cockpit page or the HUD | a map layer, page or HUD element; read the UI skill | `map-layer`, `mfd-page` |
| is a capability players switch off by itself | an extension unit; read the extensions skill | `unit`, `extension` |

A private game member is reached through an accessor in `src/Core/Game/GameRefs*.cs`; look for it first with `./bs gamerefs <type>`.

## What trips people up

- **A unit can be removed and installed again in one session**, whenever the mission profile changes. What goes through `ctx` is undone for you, in reverse order. A static field or an event subscription is not: pair it with `ctx.BindState(bind, unbind)`.
- **`ResetForScene` runs on every scene load, before every mission and once right after `Install`.** Keep what must survive that out of it, and clear in it what belongs to one mission.
- **A dedicated server has no screen.** Units with `ClientOnly => true` are left out there; other units guard drawing and sound with `Application.isBatchMode`.
- **A patch that fails to bind does not stop the mod.** The extension loads as DEGRADED and the feature is silently missing, so the log is the proof, not the start.
- **A document can name a type that is gone.** Trust `./bs find` over every text, this one included, and correct the text.

## Moving and renaming

`./bs rename <symbol> <new>` edits every reference the compiler resolves. `./bs split <type or file> --to New.cs=MemberA,First..Last` moves members or whole types and proves that nothing else changed. Try both with `--dry-run` first. `./bs context` warns when `nomodkit` holds a name or a path, or when an unmerged branch edits the file: leave those where they are, or say what has to change on the other side.

## Debugging

Read `BepInEx/LogOutput.log` of the install, or the log the player attached:

| In the log | Means |
|---|---|
| `Patch not applied (game changed?)` | the target is gone or has another signature; the feature behind it is off |
| `patch class(es) applied nothing` | the class has no target: its setting is off, or `Prepare` found no method |
| `patch body failed (first occurrence)` | the patch threw. It is reported once, then at 10, 100, 1000: one line can stand for thousands of failures |
| `Module loaded DEGRADED` | some patches of that extension failed, see the errors above it |
| `[Diagnostics] warnings sites=` | the summary at the end of a mission, with the most frequent site |

A warning key such as `[TrenchNet.Send]` is a string in the code: `./bs find` or `rg` finds it. `[Debug] VerboseLogging` in the config adds timings per tick job and feature events on that machine.

Offline, reproduce logic in a suite: `./bs tests <path>` says which suites compile a file, `./bs test <Suite>` runs one.

## With the game or nomodkit at hand

`nomod` runs in the maintainer's workspace, one folder above the checkout.

| To | Run |
|---|---|
| build the mod with its assets | `nomod build` (`--public` for a release) |
| check every patch target against the game | `nomod verify` |
| look up a game class | `nomod code context "<task or symbol>"` |
| try a scenario in a sandbox | `nomod sim check <scenario>`, then `nomod sim run <scenario> --inst <sandbox>` |
| pack changed assets | `nomod asset pack` |

`--inst main` and `--confirm` touch the maintainer's own install: they are the maintainer's to run.

## Working on `bs` itself

`scripts/bslib` holds the commands (Python standard library only), `scripts/engine` the C# half that asks the compiler. Rules live in [rules.py](scripts/bslib/rules.py), scaffolds in [scaffold.py](scripts/bslib/scaffold.py), the guide lint in [docs.py](scripts/bslib/docs.py). When a rule would have caught your mistake, add it there with its reason and let `./bs check --self-test` prove that it bites.
