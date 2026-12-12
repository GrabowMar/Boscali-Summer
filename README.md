# Boscali Summer

**[Download 0.2.17.5](https://github.com/GrabowMar/Boscali-Summer/releases/tag/v0.2.17.5)** · [Install](#install) · [First flight](#first-flight) · [Aircraft](#aircraft-and-vanguard) · [Maps](#maps) · [Cockpit](#cockpit-and-command) · [Wing](#wing) · [Weather](#weather) · [Anomalies](#anomalies) · [Help](#troubleshooting)

Boscali Summer is a campaign and sandbox overhaul for *Nuclear Option*. Fly the dawn patrol for a cash-strapped freight company, lead a four-ship through a thunderstorm, or take the general’s seat and set priorities across the front.

![Boscali Summer for Nuclear Option. Two FS-20 Vortex jets emerging from a break in the storm clouds at dusk.](media/readme/cover.webp)

**[0.2.17.5 — Consolidation and Reorganization 3/4 update](CHANGELOG.md)** adds factory assignments, resource filters on the map, and a redesigned hangar. [Read the release notes](https://github.com/GrabowMar/Boscali-Summer/releases/tag/v0.2.17.5).

## Install

Tested on Windows with **Nuclear Option 0.34.6** and **BepInEx 5.4.23.x**. Back up your saves and configuration before updating.

1. Install [BepInEx 5 for Windows x64](https://github.com/BepInEx/BepInEx/releases) in the folder containing `NuclearOption.exe`. Launch the game once, then close it.
2. Download **`BoscaliSummer.dll`** from [Releases](https://github.com/GrabowMar/Boscali-Summer/releases). Create the `BoscaliSummer` folder and put the file here.

   ```text
   Nuclear Option/BepInEx/plugins/BoscaliSummer/BoscaliSummer.dll
   ```

3. If you have the standalone Wing Command plugin, disable it. Start the game and look for **Boscali Summer** in the mission picker.

The release DLL includes Wing Command, maps, aircraft, and audio. Boscali Summer runs without Blueprinter.

**To update**, close the game and replace the old DLL. Move any leftover `assets` or `Maps` folders from an older Boscali Summer installation out of the plugin folder. Keep your settings and saves in `BepInEx/config`.

**Multiplayer is experimental.** Everyone in the lobby needs the same build. The host sets the shared rules. Each pilot can customize their own displays and effects.

## First flight

Open **Boscali Summer** in the mission picker and choose a starting point.

| Pick | What to expect |
| --- | --- |
| **Campaign / Prologue: [The Tassara Job](#the-tassara-job)** | A story mission with a briefing, radio choices, and a change of aircraft. |
| **Free Flight** | Explore one of the four new maps at your own pace. |
| **WarBox** | A front that moves while you fly. Convoys bring supplies and factories replace losses between sorties. |
| **Fuzzball** | Both teams get the same aircraft. First to 75 kills wins, or the higher score after 20 minutes. |
| **Heavyweight** | Deliver cargo, then swap sides and fly the same routes as the interceptors. Only unloaded cargo scores. |

### The Tassara Job

Meridian Freight & Aviation Services has three Crickets, a leased helicopter, and a client who pays late. You’re **Ronin**, flying a CI-22 over the Tifa oil wells at first light. Three checkpoints are on the schedule. The unlogged cargo flight behind the ridge isn’t.

![The Tassara Job title card and the opening flight in Ronin’s CI-22 Cricket, with Tifa Tower on the radio.](media/readme/campaign.webp)

Choose **Peacemaker** or **Profiteer** when the radio offers a reply. Keep the captions on, as some lines are text only. The prologue sets its own rules.

When another mission opens the **Systems** prompt, choose **Enable Available Systems** for the full experience or **Battlefield Off / Immersion Only** to keep the mission’s original battlefield. You can also choose individual features.

## Aircraft and Vanguard

![The XF-72 Nightjar above the coast, KR-37 Rosomakha over clouds, VS-4 Skylark with four lift fans, and SV-78 Shearwater in jet cruise.](media/readme/aircraft.webp)

The **XF-72 Nightjar** is a high-altitude interceptor. The two-seat **KR-37 Rosomakha** pairs forward-swept wings with short takeoffs and vertical landings. The **VS-4 Skylark** hovers on four fans. The **SV-78 Shearwater** folds its rotors for jet cruise.

![The eight-engine KY-44 Groza over the coast and a staged display of Vanguard equipment over the water.](media/readme/vanguard.webp)

The **KY-44 Groza** can haul freight or serve as a flying carrier. The **Vanguard** module adds experimental equipment including escort drones, cargo gliders, and the Skywell airborne service platform. The right-hand frame shows a staged selection from the module.

### SA-74N explosion

From across the bay, the flash gives way to a rolling column of dust. As the cloud rises, ash falls and the daylight fades. For gentler effects, turn on **Reduced Flashes** under **Settings → This Pilot → Visuals**.

![Two stages of the SA-74N explosion, from the fireball above the ridge to a mushroom cloud towering over the coastline.](media/readme/sa-74n.webp)

## Maps

All four maps offer **Free Flight** and **WarBox**. Each also has a mission that makes use of its terrain.

![Marisol Islands’ harbor beneath a volcano, Polaris Station on Hvitsund, the Helios Array on Ashkara, and the coast of Tassara at sunset.](media/readme/maps.webp)

| Map | Try this mission |
| --- | --- |
| **Marisol Islands** | In **Naval War**, two fleets converge in the channel between islands. |
| **Hvitsund** | In **Slippery Slope**, defenders rely on the ice runway at Breen as an invasion approaches by sea. |
| **Ashkara** | Win **King of the Hill** by holding the Helios Array for eight uninterrupted minutes. |
| **Tassara** | Fly the desert cargo routes in **Heavyweight**, or start the campaign here. |

## Cockpit and command

The new **head-up display (HUD)** puts fuel and throttle on either side of the flight path. A waypoint cue shows the distance and time remaining as you bank. Configure the board, visor, flight aids, and controls under **Settings → This Pilot → HUD**.

![An FS-20 banking over the clouds with the waypoint 14 km ahead, fuel and throttle arcs, and a route displayed in the lower left.](media/readme/hud.webp)

| Default control | Action |
| --- | --- |
| <kbd>C</kbd> | Tap to keep the interaction menu open, or hold, point, and release to choose an action. |
| <kbd>V</kbd> | Hold for the translucent quick map. Scroll to zoom and press <kbd>N</kbd> to toggle north-up. |
| <kbd>Ctrl</kbd> + <kbd>O</kbd> | Open the weather console. The host can change the sky. |
| <kbd>F7</kbd> | Open **Misc** directly, including the Spooktober incident files. |

### Wing

In solo play or as host, open **Wing** on the full map and call up to three AI wingmen. Choose **Formation** to change the shape, spacing, and vertical separation. If you eject, you can continue the sortie in a surviving wingman’s aircraft.

![The Wing display with three airborne wingmen in Finger Four, the spacing control set to 80 metres, and the formation plotted beside the map.](media/readme/wing.webp)

### Map and MFD pages

Use the map’s left sidebar to switch multifunction display (MFD) pages. Fold the console for a wider view. The bottom bar switches between **Tactical map**, **Logistics**, and **Ops**.

![The Theater MFD shows front status, pilot tasks, and offensives alongside the relief map and event log.](media/readme/theater.webp)

- **Theater** shows which fronts need supplies. Leave command to the AI general or choose **Take Seat** to set priorities yourself.
- **Missions** lists jobs for pilots. Pick one to see where your flight can help.
- **Ops** lets you establish a base, develop its facilities, and check which support services are available.
- **Pilot** tracks your career and authorizations. Manage single-player battle saves under **Settings → This Pilot → Saves**.

## Weather

![Three fighters framed by a dark supercell, then the sunlit tops of a multicell storm at dusk.](media/readme/weather.webp)

Try **Supercell day** for a dark cloud ceiling or **Evening storms with anvils** for the light in the cover shot. The **Weather** page shows local conditions and the cloud profile. In this build, weather stays in place until the host changes it. You can fly out of a downpour and back into it.

## Anomalies

Open **Misc → Spooktober** to read the incident files. **Kaiju** supports multiplayer. **Fallen Ace**, **Hell’s Army**, and **Gigafly** are solo encounters. Each frame shows a separate encounter.

![Four Spooktober encounters in one panel. Kaiju rises from the fog, Fallen Ace glows blue, Hell’s Army emerges from a fiery rift, and Gigafly flies through rain.](media/readme/anomalies.webp)

## Troubleshooting

| Symptom | Check |
| --- | --- |
| No Boscali Summer missions | Look for `Boscali Summer` in `BepInEx/LogOutput.log`. Check the install path, BepInEx version, and that you downloaded the complete release DLL. |
| A page or feature is missing | Check the mission’s rules and your saved choices. To reset remembered choices, close the game and set `AskAtStart = true` and `RememberedMissions = {}` under `[Mission]` in `BepInEx/config/com.marci.boscalisummer.cfg`. |
| A lobby disconnects | Check that the host and every client installed the same release. For a development build, use the same files on every machine. |

[Report a bug](https://github.com/GrabowMar/Boscali-Summer/issues) with the mission, game and mod versions, other installed mods, and the steps to reproduce it. Say whether you were flying solo, hosting, or joining. Copy `BepInEx/LogOutput.log` **before restarting** and remove personal information before attaching it.

To uninstall, close the game and remove `BepInEx/plugins/BoscaliSummer`. Your configuration, music, and saves stay in `BepInEx/config`.

## Credits and licence

Boscali Summer is an unofficial community mod by GrabowMar for *Nuclear Option* by Shockfront Studios. Built with [BepInEx](https://github.com/BepInEx/BepInEx). Thanks to nikkorap for [Blueprinter](https://github.com/nikkorap/NOBlueprinter-Releases), used by earlier releases.

AI tools assist with code, debugging, design, documentation, and some artwork. The gallery uses in-game captures from scripted single-player sessions, including the campaign’s opening cinematic. The frames are grouped, captioned, and compressed for this page. [Capture details](media/readme/provenance.json)

The mod’s own code uses the [MIT licence](LICENSE). Versions 0.2.6 through 0.2.10 were released under GPL v3. Bundled third-party content retains its [original licences and credits](THIRD-PARTY-NOTICES.txt).

<sub>This project is not affiliated with, sponsored by, or endorsed by Shockfront Studios Pty Ltd. Original Nuclear Option assets, vehicle designs, audio, and code © 2026 Shockfront Studios Pty Ltd. All rights reserved. Nuclear Option and Shockfront Studios are trademarks or registered trademarks of Shockfront Studios Pty Ltd. All other trademarks and original mod content belong to their respective owners.</sub>
