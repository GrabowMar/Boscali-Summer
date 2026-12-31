# Cockpit displays: one standard for every aircraft

Every screen the mod draws in a cockpit follows this page. The numbers live in `src/Core/Ui/Pure/GlassTokens.cs`; `CockpitGlassTests` (run by the suite `AircraftUiBootTests`) holds
every page of every aircraft against them, and `tools/pages.py` in nomodkit-modelling makes pictures of the pages without Unity.

## The glass

- **Unit**: 1.4 millimetres on the glass seen from 0.85 m. The game looks into its cockpits through a wide lens, so at 1080 lines that is only about
  one pixel. A screen farther away is laid out with fewer, larger units: a letter covers the same angle in every seat. Origin top left, y down.
- **Letters**: height of the capitals in units, in brackets millimetres at 0.85 m. Names and units 4.0 (5.6), words 4.8 (6.7), titles and small values 6.2 (8.7),
  values 9 (12.6), the one main value 13 (18). Nothing below 4.0.
  Words in Rajdhani SemiBold, numbers in JetBrains Mono Bold so that they do not jump. Capitals only; the fonts have ASCII, `°` and `×`, no arrows.
- **Lines**: scale 0.35, normal 0.55, frame and horizon 0.9, pointer 1.5.
- **Frame** (`GlassFrame`), the same on every page: margin 3; header 10.5 with page name, aircraft, mission time; alert line 8; the page; tabs 9 if the
  screen has more than one page. Fields are 2.4 apart with 3 of padding. Below 205 x 140 units (29 x 20 cm at 0.85 m) a page shows its compact layout,
  below 105 wide figures only. Sizes in centimetres hold for 0.85 m.
  Distance counts from the eye **in the game**, after the code has moved seat, eye or screen, not from the model's `CamPoint`. The least is 60 x 60 units (8.5 cm), and 75 wide for `STO`.

## Colours: one meaning each (`GlassInk`)

| Colour | Means |
|---|---|
| white `Data` | a value of the aircraft |
| grey `Label`, dark grey `Off` | name, unit, scale; empty, off or gone |
| green `Normal` | safe, ready, locked, where the aircraft really goes |
| amber `Caution` | moving, low, look soon. In the alert line an outlined box |
| red `Warning` | act now. In the alert line a filled box |
| cyan `Info` | what the pilot selected or commands |
| `Accent` | the aircraft's own colour: header, tab, outline, the filled part of a gauge. Never a state |

A state is never told by colour alone: the word says it too. Every number is a real value. What is not known shows `--`; what does not exist is left out.
Speed, height and climb follow the player's units.

## Pages

| Code | Page | |
|---|---|---|
| - | the game's own map and target page | on `Tacscreen` or its like, in every aircraft with more than one screen; the kit covers it during the boot and then leaves it alone |
| `FLT` | flight: horizon, path, speed, height, heading, load | every aircraft |
| `ENG` | engines and fuel, left to right, how long it lasts | every aircraft |
| `STO` | stores by station, countermeasures | every aircraft |
| `SYS` | the outline with damage where it is, the aircraft's own systems | every aircraft |
| 3 or 4 letters | special pages of an aircraft, drawn into the same frame with the same parts (`GlassParts`) | as it needs |

The pilot looks at a display and taps the page key (`[Displays] PageKey`, Backslash); the tab lights up.

## Life of a display

- **Boot**, 4.45 s, the same everywhere: a line of light opens (0.4), the mark of the pilot's side (0.95), the outline line by line: top view on the first
  screen, side on the second, front on the third (1.1), the self-test with the aircraft's real systems (1.55), then the pages (0.45). One clock per cockpit,
  each screen 0.09 s after the one before, the last no later than half a second. It plays on a cold start, waits for the pilot to look, and plays when power comes back. It covers screens only,
  never the controls or the HUD. An aircraft that appears in the air has its pages at once, and so has a player with reduced motion.
  One that always appears in the air sets `BootInAir` on its spec: the boot plays once when the player takes the seat, 4 s, the first screen with `FLT` readable after 1.5 s.
- **Power loss**: the picture falls into a line and a point in 0.45 s; then dark glass. **A hit on the cockpit**: the picture blinks for 0.4 s. **Cockpit below
  35 %**: the last of three or more screens is lost. A lost part is an alert and a cross on `SYS`.
- **Day and night**: brightness 100 % to 50 % with the sun.
- **Cost**: letters and still parts 12 times a second, three screens a frame at most, only horizon and boot each frame, nothing for a screen behind the viewer, no garbage, nothing at all while the player is not in that cockpit.

## An aircraft's part

1. `Domain/<Id>Glass.cs`: one `CockpitGlassSpec` with the accent colour, the outline (`tools/outline.py` prints it from the model), six to eight self-test lines
   `"NAME|WHAT IS CHECKED"` naming real systems, the screens (`node, width cm, height cm, distance cm, pages...`; without pages = the game's own page) and,
   if needed, `() => new GlassPage[] { new MyPage() }`. Entered in `CockpitGlassCatalog`.
2. While the prefab is built: `CockpitGlass.Install(aircraft, cockpitPart, nodes, "<json key>")`, after the screens have their place.
3. A script on the aircraft that implements `ICockpitGlassFeed`: `Feed(GlassData d)` runs 12 times a second. `d.Row("WINGS", "FOLDED", GlassLevel.Caution)`,
   `d.Row("COOLING", 64f, "%", bar: .64f)`, `d.Alert(GlassLevel.Warning, "WINGS FOLDED")`, `d.Page<MyPage>().Value = ...`. Constant strings only.
   A page that needs trouble and long values for its test overrides `Sample(int state)`. `CockpitGlass.Cut` is for displays that lose their current while the
   ignition is on.
   Pages show for the player who flies the aircraft and looks out of its cockpit view. Somebody who walks through it sees dark glass until the aircraft sets
   `CockpitGlass.Watched`; screens are laid out for the pilot's eye or, with `Chair`, for their own distance, and only those behind the viewer stop drawing.
   `Battery = true` on the spec is for a single instrument with a battery of its own (Palaglider, Boscalloon): it ignores the ignition and gives no engine or gear alerts.
   In the spec `"A|B"` takes the mesh B where the model has no A; `Chair = true` lays a screen out for a chair of its own at the given distance (second pilot,
   crew with their back to the pilot); `Clear = 0.2f` leaves the upper fifth dark under captions of the game.
   `CockpitGlass.Show(node, code)` puts a page in front of the pilot when something begins there (a deck in use) and returns the one it replaced.
4. A special page derives from `GlassPage`: `Code`, `Title`, `Draw(g, d, area)`, `Sample()` with values for the pictures. `DrawLive` is for lines that must follow
   every frame, without text. `Kr37Glass.cs` and `Kr37AvionicsDisplay` are the pattern.

The kit itself brings missile, fuel, over-g, engine, gear and lost-part alerts, all standard pages, boot, brightness and damage. Do not draw them again.
