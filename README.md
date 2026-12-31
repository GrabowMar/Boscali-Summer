# Boscali Summer

**Download both: [BoscaliSummer.dll](https://github.com/GrabowMar/Boscali-Summer/releases/download/v0.2.20/BoscaliSummer.dll) and [BoscaliSummer.bsa](https://github.com/GrabowMar/Boscali-Summer/releases/download/v0.2.20/BoscaliSummer.bsa)** · [0.2.20 notes](https://github.com/GrabowMar/Boscali-Summer/releases/tag/v0.2.20) · [Changelog](CHANGELOG.md)

Lead your wing through a storm, haul cargo across the desert, or take the general’s seat. Boscali Summer adds twelve aircraft, seven maps, and a war that fights itself to *Nuclear Option*.

**0.2.20** is for **Nuclear Option 0.35** ("Cold Front"); expect rough edges.

![Two FS-20 Vortex jets break through storm clouds at dusk.](media/readme/cover.webp)

[Install](#install) · [First flight](#first-flight) · [Aircraft](#aircraft) · [Maps](#maps) · [Wing and command](#wing-and-command) · [OPS](#ops) · [Misc and controls](#misc-and-controls) · [Help](#help)

## Install

Tested on **Windows** with **Nuclear Option 0.35** and **BepInEx 5.4.23.x**.

1. Extract [BepInEx 5 for Windows x64](https://github.com/BepInEx/BepInEx/releases) beside `NuclearOption.exe`. Launch the game once, then close it.
2. Create the `BoscaliSummer` folder and place the [DLL](https://github.com/GrabowMar/Boscali-Summer/releases/download/v0.2.20/BoscaliSummer.dll) and the [asset pack](https://github.com/GrabowMar/Boscali-Summer/releases/download/v0.2.20/BoscaliSummer.bsa) here.

   ```text
   Nuclear Option/BepInEx/plugins/BoscaliSummer/BoscaliSummer.dll
   Nuclear Option/BepInEx/plugins/BoscaliSummer/BoscaliSummer.bsa
   ```

3. Disable standalone Wing Command if installed, then launch the game. The two files include Wing Command and all assets; without `BoscaliSummer.bsa` the aircraft, maps and sounds are missing. No Blueprinter needed.

**Updating?** Close the game, back up `BepInEx/config`, and replace both files. Move any old `assets` or `Maps` folders out of the Boscali Summer plugin folder.

**Multiplayer is experimental.** Everyone in the lobby needs the same build.

## First flight

Choose **Boscali Summer** in the mission picker. Start with **Free Flight** over the volcano on **Marisol Islands**.

| Mode | What you’ll do |
| --- | --- |
| **WarBox** | Fly sorties as towns change hands and factories replace losses. |
| **Fuzzball** | Arcade dogfights, six a side: first to 75 kills or the most after 20 minutes. Lose your plane and you are flying another two seconds later; after the winner the next round starts by itself. |

If prompted, choose **Enable Available Systems** for the full experience or **Battlefield Off / Immersion Only** to keep the original battlefield.

**A story campaign is in development.**

## Aircraft

![XF-72 Nightjar, KR-37 Rosomakha, VS-4 Skylark, and SV-78 Shearwater in flight.](media/readme/aircraft.webp)

- **XF-72 Nightjar** — High-altitude interceptor with a cockpit taxi camera.
- **KR-37 Rosomakha** — Two seats, short takeoffs, vertical landings.
- **VS-4 Skylark** — Four lift fans let you hover in place.
- **SV-78 Shearwater** — Lift off as a tiltrotor, then fold the rotors for jet cruise.
- **KY-44 Groza** — Eight engines for hauling freight, or for serving as a flying carrier, destroyer or radar ship.
- **CB-43 Petrel** — Heavy crescent-wing bomber, airlifter and tanker in one: two bomb bays and a 15 m hold with a ramp.
- **CH-56 Condor** — Heavy skycrane that carries mission pods.
- **UH-14 Heron** — Light utility helicopter with eight seats and a machine gun in each door.
- **HX-42 Lingfeng** — Forward-swept stealth fighter with a sealed cockpit.
- **QV-7 Lancehead** — Uncrewed interceptor that stands on its tail: it rises on four propellers and tips over into level flight.
- **RH-68 Sparrowhawk** — Light compound helicopter for fast raids: one rotor, two pusher propellers, twelve small missiles in the nose.
- **KM-24 Kaiman** — Armoured helicopter that lands eight soldiers and covers them with its own guns.
- **FS-76 Black Kite** — Faceted stealth fighter with internal bays.
- **JF-45 Lanner** — Twin-engine militia fighter-bomber for short strips, with a brake chute and a hidden missile bay.
- **KR-41 Koshchei-II** — Single-engine stealth fighter for air combat, with its missiles in a belly bay and two side bays. Model contributed by GryphusOne.
- **SF-92 Dagger** — Space fighter for the airless maps: methane engines, steering jets, missile bays in both shoulders.
- **FF-12 Lance** — Space frigate, 110 m long, with a coilgun through its hull, two turrets, two lasers and 24 launch cells.
- **FS-83 Starling** — Light fighter that carries two or four armed drones on its back and wing tips, lets them go in flight and takes them home.
- **VX-77 Stargazer** — Two-seat gunship that lifts off on tilting engine pods and carries a belly railgun.
- **TR-59 Thunderhead** — Uncrewed tilt-rotor gunship with four tail pushers, a chin gun and eighteen launch cells in each flank.
- **Palaglider** — Paramotor trike in the camouflage of your side. Jump off, fly a wingsuit, and walk away.
- **Boscalloon** — Hot-air balloon under the giant mark of your side. Every hole shot into it lets hot air out.

![The eight-engine Groza and a staged display of Vanguard equipment.](media/readme/vanguard.webp)

Vanguard adds escort drones, cargo gliders, and the Skywell airborne service platform. The **DLV-2 Sokolnik** truck launches the drones from a sealed box, and you fly them from the first moment. At sea, the **Fathom** submarine dives by herself and fires ballistic missiles from under water, the **Citadel** arsenal ship carries 288 missiles in one low hull, and the small **Caret** carrier catapults drones and hunts ships with Orca torpedoes, her own and those of the three **Comma** drone boats in her stern.

On the aircraft screen, drag to turn the aircraft and click a weapon station along the bottom to arm it. To use the game’s own menu instead, switch off **New aircraft screen** under **SET > THIS PILOT > PANELS > HANGAR**, or click **Classic** in the top right corner to see it just once.

![A flash over the ridge and a rising cloud of dust and ash.](media/readme/sa-74n.webp)

## Maps

The four land maps support **Free Flight** and **WarBox**. The fifth, **Clause Nine**, is one old freighter at anchor, and all of her is open: start her engine, cook, fish, sleep through to nightfall, and fly from her deck. **Kairun Sound** is open sea in a monsoon, for **Free Flight**. Two more are unfinished and carry **[WIP]** in the menu: **Kaizen** and **Hollin**.

![Marisol’s volcanic harbor, Hvitsund’s Polaris Station, Ashkara’s Helios Array, and the coast of Tassara.](media/readme/maps.webp)

![Unfinished: Kaizen’s avenue to the space elevator, and the river that leaves Hollin’s mountain.](media/readme/maps-wip.webp)

| Map | Mission to try |
| --- | --- |
| **Marisol Islands** | **WarBox** across the channel between the islands. |
| **Hvitsund** | **WarBox** on the Arctic coast around Polaris Station. |
| **Ashkara** | **WarBox** for the desert island and its Helios Array. |
| **Tassara** | **Fuzzball** dogfights over the desert. |
| **Clause Nine** | None: **Free Flight** puts you on her deck, on foot. The engine room is 17 metres down. |
| **Kairun Sound** | **Free Flight** from the weather station out through the squall line, and back to its 1,200 m strip. |
| **Kaizen [WIP]** | **Fuzzball** round a space elevator, or **WarBox** for the floating city's only airport. |
| **Hollin [WIP]** | **WarBox**: Boscali holds the mountain, Primeva comes up from the river. Or follow the river inside by helicopter in **Free Flight**. |

## Wing and command

Use the left sidebar on the full map.

- **Missions → Jobs** — Pick a sortie and leave command to the AI.
- **Wing** — Solo pilots and hosts can call up to three AI wingmen. If you eject, take over a surviving wingman’s aircraft.
- **Theater → Take Command** — Lead the war effort. Assign factories in **Faction → Production** and check resource deposits in **Logistics**.

![Three wingmen in Finger Four with 80 metres of spacing.](media/readme/wing.webp)

![The Theater page beside the relief map: towns to hold and take, battle groups, zones of control and the reach of known SAM sites.](media/readme/theater.webp)

## OPS

Open **OPS** in the map sidebar to check available support and build a forward operating base (FOB).

1. Choose **FOB → Place FOB**. Right-click level ground in friendly territory at least 2.5 km from airfields.
2. Track trucks on the **FOB** tab. For wing training perks, build an **Aid Station** and then a **Flight School** under **Skill**.
3. Flying earns you picks. Spend them in **Pilot → Authorizations** to unlock higher tiers of **Space**, **Cyber**, and **SOF**. **Fires** needs no authorization.
4. In flight, select an enemy vehicle, building or ship and tap <kbd>U</kbd> to see which mission your FOB can send there. Tap again for the next one, or hold to send it. Your kills earn Operation Points for more missions.

Each branch has a rule of its own. **Fires** hits the enemies your side has found, so scout first. Every hack from the **Cyber** data center raises a trace, and a full trace shows the enemy your FOB. An **SOF** team stays out for 4 minutes after its job and takes the next call near it at once. **Space** works inside the satellite's footprint, so move the satellite to where you need it.

## Misc and controls

![The HUD shows fuel, throttle, and time to the next waypoint.](media/readme/hud.webp)

| In flight | Default keys and menus |
| --- | --- |
| Cockpit menu | Tap <kbd>C</kbd>, or hold it, point, and release. |
| Quick map | Tap <kbd>V</kbd> to open or close it, or hold to peek. Click selects, drag moves, scroll zooms, <kbd>N</kbd> turns north-up on or off, <kbd>Esc</kbd> closes. |
| Autopilot | **Wing → Route → Draw**. Right-click to add waypoints, then choose **My autopilot → NAV**. |
| Autoland | <kbd>C</kbd> → **Flight → Autoland** on supported aircraft. |
| OPS call | Select an enemy vehicle, building or ship, tap <kbd>U</kbd> to choose a mission, and hold it to send. |
| Target presets | Save up to 12 filter profiles in **Targets → Filter**. Assign favorites to <kbd>F6</kbd>, <kbd>F9</kbd>, and <kbd>F10</kbd>. |
| Weather | As host, press <kbd>Ctrl</kbd> + <kbd>O</kbd> and try **Supercell day**. |
| Reduced flashes | **Settings → This Pilot → Visuals → Reduced Flashes** |
| Language | **Settings → This Pilot → Panels → Language**: English, Deutsch, Français, Polski, Português (Brasil), Русский, 简体中文. Restart the game after changing it. |
| Solo battle saves | **Settings → This Pilot → Saves** |

**Radio** — Choose a station under **Broadcast** and adjust chatter under **Military**. For your own soundtrack, select **Music → Open folder**, add MP3, OGG, or WAV files, then **Rescan**.

![A supercell and a storm at sunset.](media/readme/weather.webp)

**Misc** — Press <kbd>F7</kbd> for **Spooktober**. Face Kaiju with friends, or press <kbd>Ctrl</kbd>+<kbd>K</kbd> while it is out and drive it yourself, or take on Fallen Ace, Hell’s Army, and Gigafly solo. Hosts can also spawn units with **ARES** when the mission allows it.

![Kaiju, Fallen Ace, Hell’s Army, and Gigafly in four separate encounters.](media/readme/anomalies.webp)

## Help

- **Your language is missing, or a word is wrong?** Press **Save a template to translate** below the language list, translate `BepInEx/config/BoscaliSummer/lang/template.json` and save it there under its language code, for example `es.json`. A file named like a shipped language (`de.json`) only needs the lines you want to change.
- **Missing missions?** Check the DLL path and look for `Boscali Summer` in `BepInEx/LogOutput.log`.
- **Missing a feature?** Check the mission rules. To reset saved choices, close the game and set `AskAtStart = true` and `RememberedMissions = {}` under `[Mission]` in `BepInEx/config/com.marci.boscalisummer.cfg`.
- **Found a bug?** [Report it](https://github.com/GrabowMar/Boscali-Summer/issues) with your versions, mission, other mods, and steps to reproduce it. Copy `LogOutput.log` before restarting and remove personal information.
- **Uninstalling?** Close the game and remove `BepInEx/plugins/BoscaliSummer`. Your saves, settings, and music stay in `BepInEx/config`.

## Credits and licence

Boscali Summer is an unofficial *Nuclear Option* mod by GrabowMar, built with [BepInEx](https://github.com/BepInEx/BepInEx). Thanks to nikkorap for [Blueprinter](https://github.com/nikkorap/NOBlueprinter-Releases), used in earlier releases.

The KR-41 Koshchei-II model was contributed by GryphusOne.

AI tools assist with code, debugging, design, documentation, and some artwork. [Screenshot details](media/readme/provenance.json)

Boscali Summer’s own code and assets are licensed under [CC BY-NC 4.0](LICENSE). Reuse, change, and share them in any **non-commercial** project, as long as you **give credit**. Please put the credit where people will see it: on your mod page and in a file you ship.

Credit line to copy:

> Uses *code / assets* from [Boscali Summer](https://github.com/GrabowMar/Boscali-Summer) by GrabowMar, licensed under [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/): *what you used*. Changes: *what you changed, or “none”*.

Videos and streams of the mod are welcome, monetised or not. For any other commercial use, [ask first](https://github.com/GrabowMar/Boscali-Summer/issues).

The licence does not cover *Nuclear Option* itself or anything that belongs to Shockfront Studios; [their terms](https://store.steampowered.com/eula/2168680_eula_0) apply. See [NOTICE](NOTICE) for details.

Earlier versions keep the licence they were released under: GPL v3 for 0.2.6 through 0.2.10, and MIT for later versions before this change. Bundled third-party content retains its [original licences and credits](THIRD-PARTY-NOTICES.txt).

<sub>This project is not affiliated with, sponsored by, or endorsed by Shockfront Studios Pty Ltd. Original Nuclear Option assets, vehicle designs, audio, and code © 2026 Shockfront Studios Pty Ltd. All rights reserved. Nuclear Option and Shockfront Studios are trademarks or registered trademarks of Shockfront Studios Pty Ltd. All other trademarks and original mod content belong to their respective owners.</sub>
