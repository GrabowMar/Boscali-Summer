# Boscali Summer Domain Glossary

Shared vocabulary for the concepts players, designers, and engineers use when talking about Boscali Summer.

## Platform & Composition

### Core Kernel
The minimal foundation that starts the mod, orders and toggles extensions, runs shared time-sliced work, isolates runtime failures, and unwinds registrations cleanly when an extension stops or a mission resets.
*Avoid:* calling the UI panels, optional visual effects, or gameplay features part of the kernel.

### Core Shell
The always-present outer framing hosted around the extensions: shared cockpit display slots, help hints, settings panels, mission-start prompt, and autosave coordinator.
*Avoid:* modeling the shell as an optional extension or mixing it into the kernel's graph logic.

### Extension
A self-contained, independently toggleable capability pack that depends only on the core platform—never directly on another extension. There are ten domain extensions alongside always-on platform services.
*Avoid:* "plugin", "mod", or "sub-mod" when referring to one of Boscali Summer's own modules.

### Extension Unit
A cohesive vertical slice inside a large extension that owns its own settings, activation rule, game-hook declarations, and setup logic so the extension root stays a small declarative manifest.
*Avoid:* treating a unit as an independently registered top-level extension, or splitting by horizontal technical layer instead of feature slice.

### State Port
A narrow, typed capability contract registered inside a shared state hub through which one extension offers queries or actions to others without exposing internals or taking a direct dependency.
*Avoid:* wide positional callback bags or direct references across extensions.

### Adapter
A thin wrapper that translates an extension's internal service into a shared state port contract when the service's own shape should stay independent of cross-extension contracts.
*Avoid:* leaking internal runtime types into shared contracts just to skip an adapter.

### Seam
A deliberate boundary where two independently evolving concerns meet—such as between the core library and game-engine services, or between two extensions communicating through a state port.
*Avoid:* implicit shared globals that bypass a named seam.

### Avionics
The engine-independent cockpit presentation, tactical plotting, vector graphics, procedural audio, ballistics, and navigation toolkit shared across extensions.
*Avoid:* conflating avionics with the Cockpit extension, which wires avionics surfaces into the player's aircraft.

## Extensions & Gameplay Domains

### Airframe
Any playable or AI-operated aircraft, rotorcraft, VTOL, drone, or ground vehicle archetype introduced or modified by Boscali Summer—including its flight behavior, weapons, cockpit instruments, and visual variants.
*Avoid:* using "plane" when rotorcraft, drones, or ground vehicles are in scope.

### Hangar
The pre-sortie bay and console where players inspect airframes, switch liveries, tune loadouts and flight options, and browse available vehicles.
*Avoid:* confusing the hangar console with in-flight cockpit controls.

### Vanguard
The optional advanced arsenal bundle—strategic weapons, drones, electronic-warfare pods, and mobile air-defense platforms—that activates only when its companion content pack is present.
*Avoid:* assuming Vanguard assets are always available.

### Theater
The living battlefield simulation governing territory control, naval tasking, trenches, combat balance tuning, AI behavior adjustments, and urban sieges.
*Avoid:* using "Theater" to mean only the War Spine; Theater encompasses all six battlefield slices.

### War Spine
The strategic campaign layer within Theater that tracks faction war pools, economies, production allocations, focus choices, generals, brigades, air doctrines, and battle contracts.
*Avoid:* conflating the War Spine with Command, which is the player-facing map and order interface.

### Front
A contested line or operational axis connecting neighboring zones along which ground forces hold, push, fall back, and launch coordinated assaults.
*Avoid:* equating a front with a single zone or a single tactical sector.

### Zone
A discrete strategic territory or base node on the theater map with faction ownership, garrison strength, fortification state, and supply links.
*Avoid:* confusing a strategic zone with a grid sector or an individual airbase building.

### OPS (Support)
The off-map and theater-level operational support extension covering four capability families—Fires, Space, Cyber, and Special Operations—funded by operational points and optional wing authorizations.
*Avoid:* coupling Support to Wing; Support honours earned authorizations only when Wing is active.

### Command
The client-side strategic map and tactical interface through which a player observes the theater, reviews logistics, tracks fronts, and submits orders.
*Avoid:* putting authoritative battlefield simulation state inside Command.

### Wing
The extension governing AI wingmen, squadrons, ace hunts, pilot progression, earned operational authorizations, and direct player takeover of friendly aircraft, ships, or ground units.
*Avoid:* treating Support authorizations as owned by Support; Wing grants them and Support merely honours them.

### World
The environment extension providing custom maps, ocean behavior, cloud layers, dynamic weather, and offshore structures.
*Avoid:* placing tactical combat rules or unit control inside World.

### Cockpit
The client-side piloting experience extension adding autopilot assists, head-up overlays, sensor scope feeds, radial menus, and extra camera views.
*Avoid:* placing airframe-specific flight physics inside Cockpit instead of Airframe.

### Mission
The scenario and game-mode extension governing structured missions, private-military-company campaigns, seasonal events, and special encounter modes.
*Avoid:* confusing Mission with Mission Profile, which controls which extensions are active for a session.

### Radio
The client-only audio communications and ambient chatter extension that voices AI calls and cockpit radio traffic without affecting battlefield simulation.
*Avoid:* tying mission state or combat outcomes to Radio.

### Multiplayer
The session coordination extension managing shared communications channels, peer synchronization, version compatibility checks, and session-level controls across connected players.
*Avoid:* making Multiplayer responsible for another extension's domain rules or wire validation.

## Session Configuration

### Mission Profile
The active per-session ruleset deciding which extensions are enabled for the current mission or server, including compatibility translation for legacy setting identifiers and remote host overrides.
*Avoid:* treating a mission profile as a static global install preference.

### Battlefield Module
Any extension flagged as altering shared simulation or combat outcomes, whose enabled state must agree across host and connected clients in multiplayer sessions.
*Avoid:* mixing battlefield modules with purely local client modules when presenting session rules.
