# Boscali Summer Domain Glossary

Shared vocabulary for the concepts players, designers, and engineers use when talking about Boscali Summer.

## Platform & Composition

### Core Kernel
The minimal foundation that starts the game add-on, orders and toggles **Extensions**, runs shared time-sliced work, isolates runtime failures, records events onto the **Diagnostic Timeline**, and unwinds registrations cleanly when an **Extension** stops or a mission resets.
*Avoid:* calling the user interface panels, optional visual effects, or gameplay features part of the kernel.

### Core Shell
The always-present outer framing hosted around the **Extensions**: shared cockpit display slots, help hints, settings panels, mission-start prompt, and autosave coordinator.
*Avoid:* modeling the shell as an optional **Extension** or mixing it into the **Core Kernel**'s ordering logic.

### Extension
A self-contained, independently toggleable capability pack that depends only on the core platform—never directly on another **Extension**. Ten domain extensions sit alongside always-on platform services; those that alter shared simulation outcomes are **Battlefield Modules**.
*Avoid:* "plugin", "mod", or "sub-mod" when referring to one of Boscali Summer's own extensions.

### Extension Unit
A cohesive vertical slice inside a large **Extension** that owns its own settings, activation rule, game-hook declarations, and setup logic so the extension root stays a compact declarative manifest.
*Avoid:* treating a unit as an independently registered top-level **Extension**, or splitting by horizontal technical layer instead of feature slice.

### State Port
A narrow, typed capability contract registered inside a shared state hub through which one **Extension** offers queries or actions to others across a **Seam** without exposing internals or taking a direct dependency.
*Avoid:* wide positional callback bags or direct references across **Extensions**.

### Adapter
A thin wrapper that translates an **Extension**'s internal service into a shared **State Port** contract when the service's own shape should stay independent of cross-extension contracts.
*Avoid:* leaking internal runtime shapes into shared contracts just to skip an **Adapter**.

### Seam
A deliberate boundary where two independently evolving concerns meet—such as between the **Avionics** toolkit and host services, or between two **Extensions** communicating through a **State Port**.
*Avoid:* implicit shared globals that bypass a named **Seam**.

### Diagnostic Timeline
A fixed-capacity chronological record of recent platform lifecycle events—extension loads, degradations, unloads, unit startups, **Mission Profile** changes, scene resets, **State Port** bindings and overwrites, and first-fault job alerts—kept strictly outside standalone fault counters so operators can inspect causal sequences without inflating ongoing runtime overhead.
*Avoid:* treating the timeline as an unbounded log file or coupling low-level warning counters to it.

### Avionics
The engine-independent cockpit presentation, tactical plotting, vector graphics, procedural audio, ballistics, and navigation toolkit shared across **Extensions**.
*Avoid:* conflating **Avionics** with the **Cockpit** extension, which wires avionics surfaces into the player's aircraft.

## Extensions & Gameplay Domains

### Aircraft
The **Extension** that delivers custom playable and AI-operated **Airframes**, strategic weapon systems, livery variants, **Hangar** consoles, and the optional **Vanguard** arsenal bundle.
*Avoid:* treating ground vehicles, drones, or weapons added under this domain as separate top-level **Extensions**.

### Airframe
Any playable or AI-operated aircraft, rotorcraft, VTOL, drone, or ground vehicle archetype introduced or modified by **Aircraft**—including its flight behavior, weapons, cockpit instruments, and visual variants.
*Avoid:* using "plane" when rotorcraft, drones, or ground vehicles are in scope.

### Hangar
The pre-sortie bay and console where players inspect **Airframes**, switch liveries, tune loadouts and flight options, and browse available vehicles.
*Avoid:* confusing the **Hangar** console with in-flight **Cockpit** controls.

### Vanguard
The optional advanced arsenal bundle inside **Aircraft**—strategic weapons, drones, electronic-warfare pods, and mobile air-defense platforms—that activates only when its companion content pack is present.
*Avoid:* assuming **Vanguard** assets are always available.

### Theater
The living battlefield **Extension** governing the fight for **Zones** grouped into **Strategic Sectors**, naval tasking, trenches, combat balance tuning, AI behavior adjustments, and urban sieges, anchored by the **War Spine**.
*Avoid:* using **Theater** to mean only the **War Spine**; **Theater** encompasses all six battlefield slices.

### War Spine
The strategic campaign layer within **Theater** that partitions any map into contiguous **Strategic Sectors**, tracks faction war pools, economies, resources (`Fuel`, `Munitions`, `Components`, `Nuclear`), production allocations, generals, army groups, supply convoys, and pilot sortie contracts.
*Avoid:* conflating the **War Spine** with **Command**, which is the player-facing map and order interface.

### Strategic Sector
A contiguous cluster of **Zones** grouped dynamically by `WarSectorPartitioner` (8-14 sectors on standard maps) with a unified archetype bonus, derived cash/manpower/resource yields, physical plant sites, supply links, and RTS Army Group orders (`Garrison`, `Attack`, `Reserve`).
*Avoid:* confusing a **Strategic Sector** with a single raw **Zone** or an individual airbase building.

### Zone
A discrete territory or base node (`Airbase`, `Factory`, `Port`, `Town`, `OpsSite`) inside a **Strategic Sector** with faction ownership, garrison strength, fortification state, and road supply links.
*Avoid:* confusing a **Zone** with a map grid square or an individual airbase building.

### Support (OPS)
The off-map and theater-level operational support **Extension** covering four capability families—Fires, Space, Cyber, and Special Operations—funded by operational points and optional **Wing** authorizations across a **State Port** to the **War Spine**.
*Avoid:* coupling **Support** to **Wing** or **Theater**; **Support** honours earned authorizations only when **Wing** is active and publishes its operational face independently.

### Command
The client-side strategic map and tactical interface **Extension** through which a player observes the **Theater**, reviews logistics, tracks **Objectives**, and submits orders.
*Avoid:* putting authoritative battlefield simulation state inside **Command**.

### Wing
The **Extension** governing AI wingmen, squadrons, ace hunts, pilot progression, earned operational authorizations, and direct player takeover of friendly **Airframes**, ships, or ground units.
*Avoid:* treating **Support** authorizations as owned by **Support**; **Wing** grants them and **Support** merely honours them.

### World
The environment **Extension** providing custom maps, ocean behavior, cloud layers, dynamic weather, and offshore structures.
*Avoid:* placing tactical combat rules or unit control inside **World**.

### Cockpit
The client-side piloting experience **Extension** adding autopilot assists, head-up overlays, **Avionics** sensor scope feeds, radial menus, and extra camera views.
*Avoid:* placing **Airframe**-specific flight physics inside **Cockpit** instead of **Aircraft**.

### Mission
The scenario and game-mode **Extension** governing structured missions, private-military-company campaigns, seasonal events, and special encounter modes.
*Avoid:* confusing **Mission** with **Mission Profile**, which controls which **Extensions** are active for a session.

### Radio
The client-only audio communications and ambient chatter **Extension** that voices AI calls and cockpit radio traffic without affecting battlefield simulation.
*Avoid:* tying **Mission** state or combat outcomes to **Radio**.

### Multiplayer
The session coordination **Extension** managing shared communications channels, peer synchronization, version compatibility checks, and session-level controls across connected players.
*Avoid:* making **Multiplayer** responsible for another **Extension**'s domain rules or wire validation.

## Session Configuration

### Mission Profile
The active per-session ruleset deciding which **Extensions** are enabled for the current mission or server, including compatibility translation for legacy setting identifiers and remote host overrides.
*Avoid:* treating a **Mission Profile** as a static global install preference.

### Battlefield Module
Any **Extension** flagged as altering shared simulation or combat outcomes, whose enabled state must agree across host and connected clients in **Multiplayer** sessions.
*Avoid:* mixing **Battlefield Modules** with purely local client **Extensions** when presenting session rules.
