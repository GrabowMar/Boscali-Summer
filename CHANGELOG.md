# Changelog

## 0.2.21 — Dynamic Strategic Sectors, Round-2 Aircraft Packs & Showcase Refresh

- **Dynamic Strategic Sectors (STR):** the strategic war map now organizes the fight into 10–20 sectors anchored on land airfields and spawned Fortresses, with a contested hex grid, cleaner threat shading, hover radar coverage, SAM rings off by default, clearer icons across zoom levels, compact unit cards and context cards, and smoother zooming and orbiting.
- **Round-2 aircraft models and crunched asset packs:** 28 aircraft packs and the shared map pack are rebuilt with updated round-2 models and crunched textures for compact streamed loading.
- **Updated README showcase:** refreshed `README.md` with the nine aircraft catalogue cards, new naval, void invasion, weather and strategic map visuals, and `0.2.21` download links.
- **New licence:** Boscali Summer's own code and assets are now under [CC BY-NC 4.0](LICENSE) instead of MIT. Reuse them for non-commercial projects, with visible credit; the [notice](NOTICE) has a line to copy. Earlier versions keep the licence they came with.

### OPS

- **New Space mission: pod drop.** An OD-14 Redoubt troop pod falls from orbit on the point you mark, in the satellite's footprint, and unloads two combat UGVs, four scouts and three infantry nests. It needs OVERWATCH and a launch complex and costs 90 OP. Without open, level ground at the mark it takes the nearest within 800 m.
- **Fixed:** players who joined a server saw a falling OD-14 hang in the sky. They now see the whole fall, also when they join in the middle of it.

### Settings and maps

- **Quieter by default:** new installs start with DLSS off and radio traffic on **Minimal**. Settings you already have stay as they are.
- **Fixed on Hollin:** the caves belong to the land above them again. Rock, light and water of an older, higher mountain stood in the open air.
- **Fuzzball** is on Tassara and Kaizen only.
- **Varunda** is marked [WIP].
- **Two files now:** the mod is `BoscaliSummer.dll` and `BoscaliSummer.bsa`. Put both in the same folder; without the second one the aircraft, maps and sounds are missing.
- **Smaller maps:** the relief texture of the eight largest maps is half as wide, which saves about 200 MB.
- **Fixed:** most of the mod's aircraft were missing until a restart once you had played Fuzzball or Heavyweight, and those modes could not load the mod's own maps.

### The void invasion

- **New bodies for its two units:** the Null Strider is now a three-legged walker and the Rift Shard a living arrowhead. Both are made of dark rocks that hang together on violet sinew round a beating heart.
- **They come apart as you shoot them:** hits tear rocks off, and the rocks bounce and roll where they fall.
- **They open up to attack:** the heart lies bare then, and hits on it count double.
- **They go out with a bang:** the sinews pull everything in, the heart bursts and the rocks fly. Stay clear, or let it catch the next one.
- **The void is remade in the same stuff:** islands of broken rock tied with sinew, rings of stones to fly through, slate haze over a violet deep, and light that comes from the black hole. The rocks and pylons outside match.
- **Anchors have a heart you can hit:** it hangs glowing in a claw of rock, and shots at it now count. Before, they flew straight through.
- **Pulses are fair:** a rock covers you only when it stands between you and the pulse, and the height the warning gives is the one on your altimeter, in your units. Before, it was 384 m too low.
- **Smoother in and out:** the sky changes gradually, the way out ends in its flash instead of a hard cut, and no pulse warning follows you home.
- **Fixed:** Rift Shards could fly out of the void for good, leftovers of an invasion could survive into the next mission, clouds were painted over the void's rocks, and anchor names on the map lay under their markers.

### Fathom submarine

- **Fires on the move:** when you have the helm, a missile leaves as soon as its hatch is open, at any speed and also on the way up or down. Before, she had to be all but stopped, and nothing said so.
- **Surface and submerge:** new in the unit menu, and on the key for the landing gear. She stays up until you send her down or leave her.
- **More on the HUD:** her depth stands under the speed, and a line says when a hatch is opening, when you fire without a target, and why she comes up by herself.
- **Outside view goes down with her:** once she is under, the camera follows her below the waves instead of showing empty sea.
- **Darker deep water:** on the mod's own maps the sea under you falls away into near black, thick with drifting silt, and shafts of sunlight hang in it. The sea floor fades into the same dark.

### New ship

- **Caret class drone carrier** — a small fast ship on four slender pods, for the mission editor and ARES. The first stretch of her catapult is a lift: it sinks to the bay, a feeder car sets a folded **Q-4D Hammerhead** from the turntable on it, and it comes up ready to fire. Six are aboard, armed for the aircraft, ship or vehicle they are sent after. When they have nothing left to do they fly home, and an arm at the stern catches them and sends them back below. She fires twelve **Orca** torpedoes from drums behind her flank doors; three **Comma** drone boats carry six more. They are boats of their own: they run at 37 knots to within four kilometres of an enemy ship, fire, and come home for more. She lets a single one down with the hoist in her stern bay, kneels and rolls all three down her ramps when the target needs it, and lifts each one back aboard. A gun, eight missile cells and a pop-up box of **Glaive** swarms protect her. Helicopters can land and rearm on the ring aft.

### Radio chatter

- **New script:** every radio line is rewritten. Each wingman now talks like one particular person, and Skywatch, tower, soldiers and command sound less like a manual.
- **Much less of it:** routine calls about taxiing, forming up, finished tasks and the like are gone, and the rest leave longer pauses.
- **Voice recordings temporarily removed:** built-in spoken chatter clips have been cleared for re-recording; lines air with subtitles and radio effects, and custom voice packs still work.
- **Nobody reads numbers any more:** the voices that pieced bearings and runways together word by word are gone. Every line is one whole recording, and the numbers stay in the subtitle.
- **One radio sound for every voice:** chatter and mission dialogue run through the same radio, with a tighter band, levelled voices, grit and signal flutter that differ by channel. Pilots in a dying aircraft break up as they talk.
### New ship

- **Citadel class arsenal ship** — a new ship for the mission editor and ARES: 288 launch cells in a low hull, 96 for air defence and 192 for cruise missiles. A railgun, four close-in guns and two short range launchers cover her, and helicopters can land aft. She turns slowly, so give her escorts.

### Hangar

- **Walk around your aircraft:** press **Walk around** in the hangar to step out on foot and look at it from close by. **Esc** takes you back.
- **X-ray:** see through the skin to the engines, fuel, crew, weapons, sensors and defences. Click a system to see it alone.
- **Armour:** each part is coloured by how many hits it takes from a gun you choose. Point at a part in either view to see what a hit does to it and what lies behind it.

### Enemy heat

- **Heat now matters all the time.** It has five levels, shown on the HUD as **HEAT1** to **HEAT5**. Kills raise it. So does being seen by enemy radar or crews, slowly and up to a limit. Bigger aircraft heat up faster. Stay out of sight and it cools.
- **The hotter you are, the more they want you.** From heat 2, enemy pilots, gunners, SAMs and ships pick you over other targets. From heat 4, enemy command also calls out your position now and then.
- **Ace wings come in two steps:** a pair at heat 4 and a full wing at heat 5. Heat no longer drops to zero when they launch, and surviving a hunt takes most of it away.
- **Switches for the host**, in **Settings**: **Enemy heat** turns all of it off, **Enemy ace hunts** only the wings.

### ARES

- **Undo takes back more:** Undo and **Ctrl+Z** now also take back moves and deletes, one step at a time, not only placements.
- **Time stop is safe:** stopped aircraft keep their pilots and fly on at the speed they had. Parked, taxiing and landing aircraft carry on with what they were doing, and units placed while time stands still wait too.
- **Fixed:** you can leave a unit you took over, with **Backspace** as the screen says. The keys stayed dead after the editor had been open.
- **Copies are true copies:** a copied unit keeps its skill and an aircraft its loadout. A copy of a parked aircraft stands on the ground instead of appearing in the air.
- **Naval group** is now a destroyer leading two frigates.
- **Ignite forest fire, Teleport me and Launch ICBM** show when they are armed, and a second press cancels them.
- Placing units from very high up finds the ground again.
### Handling and loadouts

- **Your aircraft no longer hurts itself:** its own parts, doors and stores do not strike each other any more, on every aircraft of the mod. The XF-72 Nightjar used to shed its wings at the start with a heavy load.
- **FS-9B Lawin, FS-83 Starling and KR-77 Krechet:** no longer break up in a hardened shelter. Their noses started inside its closed door.
- **HC-90 Albatross:** is shown in the sky on the aircraft screen and starts in the air, like the KY-44 Groza.
- **VS-4 Skylark:** the blue rings around its rotors are gone.
- **Guns and lasers wait while your own aircraft is in the way:** a turret or a gun pod holds its fire until the line is clear, instead of shooting its own wing or nose. A wide burst no longer strays into the aircraft that fires it.
- **SC-70 Hailstorm:** fires from its barrel again. Its shells used to start inside the aircraft and blow it up.
- **TU-23 Viper:** its rounds hit like any other 20 mm. They pierced next to nothing and burst like a small bomb, which could destroy the aircraft that fired them.
- **HGV-20 Hawc:** falls clear and runs ahead before it climbs. It used to climb straight back into the aircraft that dropped it.
- **A-19 Brawler:** its centre station no longer offers the SC-70 Hailstorm and the RG-12 Lance; from there they could only shoot into its own cockpit.
- **More Vanguard weapons to choose from:** every hardpoint now offers each Vanguard weapon that fits it, on every aircraft. Closed bays take only those that drop out. One that would touch the store beside it cannot be picked. AI pilots choose as before.
- **RH-68 Sparrowhawk:** no longer tips onto its nose with a full load of missiles, or onto its back in a climb without them, and stays still in the hover.
- **HX-42 Lingfeng:** keeps its wings when you cut the throttle at high speed; its wingtip airbrakes pulled 58 times too hard. They also turn it less violently.
- **UC-48 Bustard:** answers a pull on the stick in cruise.
- **CH-56 Condor:** the guns, lasers and rockets on its stub wings fire again; its own front legs and rotor arms used to stand in their way.
- **KM-24 Kaiman:** its rotor blades no longer strike its own tail and intakes in hard manoeuvres. The nose answers the stick a little sooner and stops where you let go.
- **UH-14 Heron:** full collective no longer runs the rotor down and drops it into a dive, and the skids no longer break while it stands or lifts off.
- **QV-7 Lancehead:** holds its height in turns instead of sinking all the way to the ground, and stops rolling when you let go of the stick.
- **FS-76 Black Kite:** no longer drags its tail on the runway, shakes after a fast roll or breaks its nose wheel in a firm landing. It smokes and burns when its engines are hit, and costs less to draw from far away. Close to the ground with the wheels down its nose stops at about 10 degrees.
- **FS-76 Black Kite and VS-4 Skylark:** stop rolling sooner when you let go of the stick.
- **VX-77 Stargazer:** keeps flying when it starts in the air; its engine pods used to stay upright.
- **Tighter turns on the ground:** the FS-76 Black Kite, FS-9B Lawin, JF-45 Lanner, KR-41 Koshchei-II and UC-48 Bustard need a fifth less room to turn while taxiing.

### Clause Nine, all of her

- **The whole ship is open.** Down the stair past the hangar are the tween deck with machine, engine and avionics shops, the engine room on three levels, the control room, the shaft tunnel and the steering gear, and aft of them **The Counter**, the crew's bar with a stage and a cinema. Forward are the bosun's store, the chain locker and the mooring deck. The house has its galley, cabins, snug, wash room, wireless cabin and the owners' flat.
- **Machinery that works.** Start generators, pumps and the main engine in the order she wants, or open the breaker and stand in the dark. The screens aboard and the read-out beside each machine show what runs, how fast and how hot. Heave in the anchor chain, turn the rudder, and work the lathe, the drill, the welder, the robot arm and the engine on its test stand.
- **At home aboard.** 119 seats to sit on, beds to sleep in until nightfall or morning, curry to cook, tomatoes, fish and sausages, a shower, a washer, darts, table tennis, a hoop, an arcade machine, a film, a telescope, a guitar, drums and a synth, things to read all over the ship, and a cat.
- **Something to look at.** Five kilometres to the west lies the beach where she was rebuilt, with half-broken ships, a light, buoys and fishing boats.
- **Fixed on foot:** a door waits until you are out of its way, steps sound like the floor you are on (steel, wood or lino), the map no longer shuts by itself after a flight or a night's sleep, and the tow robot drives round what stands on deck.
- **Only the rooms you can see are drawn**, and there is no sea in those below the waterline.

### Languages

- **Panels, map and settings in seven languages:** English, German, French, Polish, Brazilian Portuguese, Russian and Simplified Chinese, under **Settings → This Pilot → Panels → Language**. The translations are first drafts and have not been checked by native speakers. The HUD, cockpit screens, radio chatter and credits stay English.
- **Your own language or corrections:** save a template from the same page, translate it, and put it in `BepInEx/config/BoscaliSummer/lang`.
- **Calmer wording:** panel labels, buttons and settings use normal sentence case instead of capitals.
- **Hover help everywhere:** every button, tile, list row and switch on the panels now explains itself when you point at it, in all seven languages. A switch at the bottom of the sidebar turns it on and off.

### Pilots

- **Meridian has its own pilot:** a worn olive suit mended with tan canvas, a rust-red scarf, an old life vest and an older helmet with a hand-painted white band, with the Dagger and company patches. Seen in the cockpit, from outside and on foot.
- **Pick your pilot:** the **Pilot model** setting puts you in the BDF, PALA or Meridian suit, or leaves it to your side. It changes at once, and only you see it.

### Cockpit menu (C)

- **Nothing happens until you click:** resting on an entry or letting go of the menu key no longer opens or runs it. With the mouse you click. With a gamepad or HOTAS you aim and press the menu button, and anything else bound to that button stays off while the menu is open.
- **The game's own controls are in it:** **Switch view** and **Open map** under VIEW, **Select weapon** under PAYLOAD, **Clear targets** under TARGETS and **Next countermeasure** under SYSTEMS.
- **The engine switch moved** from SYSTEMS to FLIGHT, beside gear, flight assist and eject.

### Controller

- Holding a direction on the pad or hat now steps at a steady pace instead of racing through the panel.
- Dropdowns answer to the controller. Before, opening one froze it.
- The focus no longer lands on pages that are turned away, and after turning a page it moves to the nearest control instead of the first one.
- The first press only shows where the focus is; it no longer clicks something you could not see.
- X no longer clicks twice, D-pad right no longer also moves by weapon keys, Start no longer triggers the Y action, and in flight the left stick steers only the aircraft.

### New kaiju

- **A new beast:** the old kaiju is gone. The new one is a burnt four-legged giant, 120 m tall and 270 m long, with a molten core behind its ribs.
- **Drive it yourself:** summon it from **Misc → Spooktober** and press **Take control**, or **Ctrl+K**. Joined players may drive it too, and it fights for the driver's side. WASD walks, Shift gallops, and it claws, bites, throws, leaps, burrows, roars, fires a heat lance and launches barrages from its back. You see the same HUD as in a ground unit, with its heat, core and attacks.
- **Moves like a heavy animal:** its feet stay planted and follow the slope, and it walks, ambles and gallops with its weight.
- **Heat:** attacks heat it up. Cold, it is slow with a hard shell. Molten, it hits hardest but its ribs open. At full heat it has to stop and vent, and water cools it.
- **Eleven places to hit:** broken plates take a leg, the jaws or the back launchers away. Hit the core through the open ribs to kill it.
- Everyone in a session needs the same version of the mod: the kaiju's messages changed.
### Steering ships, vehicles and AI planes

- **Fixed:** enemies and friends are marked in the view again while you steer a ship or ground unit. The game drew those marks only for aircraft.
- **Fixed:** the event log in the corner stays the mod's own while you steer a unit, instead of the game's old box.
- **Fixed:** the cockpit screen of an AI plane you take over works. It was black before.

### Ground and naval units on the aircraft screen

- **Ground and Naval pages:** buy a vehicle or ship with your own money and take control as soon as it arrives, or take over a friendly one already on the map. Vehicles come from the airfield's vehicle depot, very long ones arrive on open ground nearby, and ships on the nearest open water. A unit you cannot have says why.
- **Units you leave go back to their own AI:** what you deployed is stowed again, a radar you switched off comes back on, and a ship no longer keeps your throttle setting. A vehicle that was on hold before you took it stays on hold.
- **Vehicles you sent somewhere rejoin the war** after two minutes there, or four if they got stuck on the way. Use HOLD to keep one in place.
- **Deep water warning** while you drive, before the vehicle floods.
- **Clearer outside view among trees:** the camera rises and cuts away more leaves.

### Cargo page

- **Cargo has its own page on the aircraft screen:** aircraft that can fit a cargo hold get a **Cargo** button on the left. It shows the hold from above with every load in its place, and a list you can search and filter. A load that does not go in now says why: weight, floor space, stock or no vehicle depot.
- **Take out a single load** instead of emptying the hold: pick it and press **Remove**, or right-click it.
- **Choose what drops first:** the number on each load is its place in the drop order, and **Drop sooner** and **Drop later** change it.

### Less scrolling on the aircraft screen

- **Weapons fit on far fewer screens:** smaller cards in one list, sorted by what they are for. The card on top keeps the figures, and the description now shows when you hold the pointer on a weapon.
- **Fewer clicks between stations:** the weapon filter stays on when the next station has such weapons too, every station starts at the top of its list, and **Empty station** always stands beside the search. Clicking a loaded cargo hold opens its cargo page.
- **Aircraft and cargo lists are more compact** too, so more of them shows at once.

### Tuning and airbrake

- **Five tuning points:** every aircraft now has 5 points instead of 8. Saved setups that cost more keep their first parts up to 5 points, and the ready-made kits are smaller to match.
- **Real names for tuning parts:** for example **Single-crystal turbine blades**, **High-rate aileron actuators** and **High-output generator**. What they do and cost is unchanged.
- **The separate speedbrake is on by default, for existing players too:** hold both controller triggers, a key or a HOTAS button to open the airbrake at any throttle, so you can brake into a turn with the engine still pushing. Until one of these is available, the airbrake still opens at zero throttle as in the base game. Set the key under **SET > THIS PILOT > HUD > KEYS**.

### Sound

- **Ten more aircraft have engine sounds of their own:** FS-9, FS-76, JF-45, VX-77, UH-14, QV-7, UC-48, KM-24, RH-68 and the drones. Until now they sounded like the base game aircraft they are built on.
- **Vanguard weapons have their own sounds:** launches, motors in flight, the Lance and Hailstorm guns, the Sunspear laser, the Torch, Tempest and Tecton, the Veil decoy and the Skyweb net.
- **Aircraft sound alive around you:** in the cockpit you hear the electronics and pumps come on, hydraulics working with the stick, or the gearbox in a helicopter. Taxiing brings the wheels, the joints in the concrete and squealing brakes; outside, the auxiliary power unit runs until the engines take over. Gear, touchdowns and weapon bay doors are new too, with separate sets for fighters, heavy aircraft and helicopters. This covers every mod aircraft with engine sounds of its own.
- The RH-68's nose cells are no longer silent when they fire.

### New map: Kairun Sound

- **Kairun Sound** — 102 km of open ocean on the day the monsoon turns. A squall line stands across the middle: broken cloud and huge seas west of it, cloudburst and lightning east of it. A weather station with a 1,200 m strip, two lighthouses, rows of sea stacks and a drowned crater where the sea breaks white. **Free Flight** only for now.

### Weather and sea

- **Tornadoes:** the strongest storms can put one down. It grows out of the cloud, tears up dust on land or spray at sea, wanders for ten minutes or so and thins out to a rope. Every player sees the same one. It shakes the cockpit and bends the trees near it, but it does not push your aircraft.
- **Rain on the canopy at speed:** the glass no longer fills with dark ridges in heavy rain. Drops still run back, and you can see out between them.
- **Sea foam** is torn and full of holes instead of flat white patches.
- **Lightning:** a bolt with fewer branches than the one before no longer shows the old bolt again.
- **Maps bring their own weather:** a map can name a weather story and a seed, so its storm stands in the same place every time you load it. If you fixed the weather seed in the settings, yours still wins. **AUTO** on the weather page returns to the map's own story.
- **Storm seas:** in a gale the waves are higher, longer and steeper, crests break and leave trails of torn foam, spray streams off them down the wind, and big seas turn to surf where the water gets shallow. The waves now run 4 km out instead of 1 km, and a near crest hides what lies behind it.
- **Better water in every weather:** small waves no longer cross in a regular grid, and the sea no longer mirrors dark bars along the horizon.
- **Storms you can see into:** cloud bases, showers and rain at midday are dark grey instead of almost black. Under a rain deck only ragged fragments hang down, so you can see the land when you fly well below it.
- **High clouds like drawn-out hair:** cirrus has fine strands that thin out toward their ends, instead of flat shapes with hard edges.
- **Fog banks in drifts:** a fog bank has soft, torn rims and gaps to look through, and fades in and out evenly.
- **Wet ground:** soaked land is clearly darker, puddles no longer stand in rows, and wet slopes no longer show bright triangles in the sun.
- **Upside-down effects:** lights, spray, sea foam, smoke and wet ground were drawn upside down while the wet ground was on. They are the right way up again, and the sea and clouds no longer vanish with them.
- **Clouds with DLSS:** the clouds no longer smear themselves or shiver under DLSS, and DLSS is told how they move when you fly past them.
- **Cloud settings are back** on the visuals page of **SET**: quality, half resolution, temporal blending, near and far detail. **Auto** follows the visual quality slider; anything else you pick stays after a restart.
- **Rain on the canopy reacts to how you fly:** drops sit still on parked glass, break loose large to small in the take-off run and streak back until the glass is nearly clean. Hard turns, braking and flying inverted push the water the way the G pulls.
- **Rocket launch trails:** the smoke of a satellite launch or an SA-74N fades in about half a minute instead of hanging for four. It has no gap or ball where the stages part, and clouds in front now cover it.
- **Rain over the sea:** heavy rain no longer lays a flat grey sheet over the water with a dark circle around you. Mist on hills stays as it was.

### Removed

- **Santa anomaly:** the sleigh chase and the North Pole battle are gone from the <kbd>F7</kbd> page. The other four anomalies are unchanged.
- **The Tassara Job:** the story mission is gone from the mission menu. It will be remade from scratch for the new maps and story. The Tassara map stays, and so do your own scenario files.

### AI pilots

- **Flares are paced:** AI pilots above Novice, and your wingmen, answer a heat seeker with a short burst, then single flares, then everything just before impact, and keep some of the load for the last seconds. They no longer drop flares when no missile is in the air.

### Radio

- **Static on the three broadcast stations:** Boscali Republic Radio, PALA State Radio and Base Broadcast lost their songs, adverts and news and play static until a better line-up is ready. Songs in the station's own music folder still play there.

### Weather

- **New clouds:** cumulus are crowds of round turrets with crisp sunlit heads and grey shaded sides. Thunderheads carry ragged anvils with pouches hanging underneath. Cloud base and top follow the climate, the hour and the place.
- **Local storms:** single storms and showers now build up under otherwise fair skies, with their own rain, wind and lightning. A switch in the weather window turns them off.
- **Weather window (<kbd>Ctrl+O</kbd>):** every sky card shows a picture of its sky. New are the profile along the wind, a wind rose and a list of the nearest storms.
- **Rain and wet ground:** rain falls in visible streaks around the aircraft, the ground darkens as it soaks, puddles form on level ground, and drops splash near the camera. **WET GROUND** is on by default and replaces the old terrain rain option.
- **Sound:** new recordings of rain, rain on the canopy, wind and open sea, each a half-minute loop.
- **Performance:** fewer rain particles where the new streaks fill the air, fewer cloud lighting samples, and no ground work on dry terrain far below.

### The war is about towns now, not front lines

- **Objectives instead of fronts:** each side has towns to hold and towns it can take next. An order belongs to its town and stays there, whatever changes hands around it; before, every captured town joined or split fronts and sent battle groups across the map.
- **Zones of control, new look:** the ground is cut into hexagons round the towns, or round the airbases when no war is on. Yours are solid blue, the enemy's are hollow and red. A tile is big where the grip on it is firm and small where the two sides meet, and a town being taken goes over tile by tile. No front line is drawn or worked out any more, and the zones are only worked out again when a town changes hands or is being taken.
- **Threat map:** over the zones the map shows where the enemy is known to be strong, amber to red with rings round it. Moving contacts fade from two to ten minutes after they were last seen.
- **SAM cover:** a new map layer outlines the reach of the known SAM sites, solid for radar SAMs and dashed for heat-seekers.
- **An AI general that plays the odds:** it picks a town, gathers its groups in front of it, attacks when the odds are good, calls in a reserve and breaks off when they turn. It leaves a town alone for a while after a failed attack, rests worn groups in a safe town, and keeps running every town and group you gave no order for while you hold the seat.
- **STR:** pick a town in the list or on the map to attack it, defend it, withdraw, leave it alone or make it the main effort. Every town says in a few words what happens there or what its attack is waiting for, and an attack order shows the road, the odds and the time before you give it. Battle groups you send stay with the attack until you call it off, and artillery, air defence and trucks among them follow behind the tanks. Towns that share a name say which part of the map they lie in. Drawing your own front lines is gone, and so are the front line layer and the settings for the size and refresh time of the old map grid.

### Switching units

- **Satellite view between units:** switching to another unit now tilts up over the one you leave, steps up to a satellite picture of the map, glides across and steps down onto the new one, with height, scale, north and a bracket on the target. Units close together get one short camera move instead.
- The satellite sees through clouds and rain, and the switch no longer makes the game move the whole world every frame.
- Your aircraft holds itself while you switch to another aircraft, and losing the old unit on the way no longer cancels the switch.
- The small map no longer flashes white when the display comes back.

### Ground vehicles

- **Fixed:** watching a missile while you drive a vehicle no longer freezes the picture for good when it hits. The view goes back to your vehicle.
- **Fixed:** a vehicle you drive moves smoothly. It used to judder on screen, and tugged at its brakes five times a second when you let go of the throttle, reversed or drove at part throttle.
- **Take the crew's seat:** a ground vehicle you control now has an inside. The view key goes from the outside view to the seat, then to the sight. Drivers look out through their windscreen, commanders through the hatches of a turret that turns under them, the pilot of the Zubr over its instruments, and whoever steers a robot sits at a console. Screens show speed, heading, weapon, range, hull, threats and where the turret points; the wheel, sticks and gear lever move with your controls. Roll the wheel in to go on into the sight and out to come back to the seat. The game's own tanks, carriers, trucks and light trucks have one too.
- **Light on the machine:** one inside per class of vehicle, shared by all of that class, with a cab of its own only for trucks and cars. It is loaded when you first look, drawn only while you sit in it and gone when you leave; no other vehicle ever has one.
- **Three militia vehicles** for the mission editor and ARES. **TK-79 Sirocco**: a plated pickup with a 14.5 mm machine gun on its bed, fast and thin-skinned. **BV-72 Jackal**: a low tracked fighting vehicle whose 30 mm gun reaches 72 degrees up and whose two-cell missile box rises out of the turret roof. **KR-375 Barge**: a six-wheeled truck with twin 23 mm guns and two anti-aircraft missiles; it fires on the move, and once it stops it drops its sides, stands on its legs and can shoot below the horizon too.
- **AT-86 Bulwark,** an armoured train of five cars, 85 m long, also for the mission editor and ARES. It needs no railway: its track rises out of the ground ahead of it and sinks away behind it, and it steers like a train, in wide curves. In front a 57 mm gun with anti-aircraft missiles, then a 155 mm railgun that turns all round, the locomotive with a radar on a mast and a laser, a silo of 24 launch cells under two doors, and at the tail a 30 mm gun with more missiles. Every car can be shot out by itself and falls silent, and so can the mast with the radar; the train is lost with its first car or its locomotive.
- **QP-4 Karakurt and MW-9 Zubr stand on the real ground:** their feet no longer sink into rubble or hover beside a kerb. The Karakurt walks anew: one leg after the other when slow, a trot, a sprint, legs drawn in over a crest. Other players now see both of them walk properly too.
- **EX-3 Rys rebuilt:** a new body of cut armour plates with paint to match, and a new cab with a clear view and four displays. It walks, runs and lands on its feet without sliding, no longer takes off by itself over bumps or up a slope, stays upright in every leap and after a hard landing, and turns in the air to where you look. A parked one no longer jumps on its own. Its gun and missiles move with its body, and other players see its legs move too. Hold **Space** after a leap and the jets take over near the top. A quick tap of any of its keys now always counts.
- **Kolos:** warning receivers and anti-radiation missiles now find its radar, and its two rear 30 mm guns rest facing astern.
- **All seven older vehicles have new models and paint.** LDC-8 Roj and the shelters of both command posts are built from scratch. RK-6 Lasica has a layered turret, hoods and lamps; MW-9 Zubr a new body, weapon pods and feet; QP-4 Karakurt layered armour, a new turret and a new rocket box; the Kolos skirts, a new bridge and slimmer gun mounts; DLV-2 Sokolnik a new cab and launch box.

### New missile: AGM-166 Kraken

- **One missile, eight hits:** about 2 km from its target the Kraken throws off its side panels and releases eight small guided darts. Three go for your target, the others for enemy vehicles, ships and buildings close by. If your target is alone, all eight go for it.
- **Fly it like the heavy air-to-ground missile:** lock a ground target and fire from at least 1.5 km. The HUD tells you when it splits. Most aircraft that carry the game's heavy missile, anti-radiation missile or 500 kg bomb can take it, and AI pilots use it too.
- Everyone in a session needs the same version of the mod.

### Cockpit displays

- **One standard for all cockpit displays:** flight, engine, stores and systems pages in the same frame with the same colours, larger letters, one alert line, and the
  same boot in every aircraft: power, the mark of your side, the aircraft's outline, a self-test of its real systems. The KR-37, HX-42, Skylark, Nightjar, Groza and RH-68
  have it; the others follow with their new cockpits.
- **The Groza wakes up around you:** it always starts in the air, so its displays now boot once when you take the seat, in four seconds; the flight display reads after 1.5 s.
- **Displays have pages:** look at one and tap **Backslash** (**SET > DISPLAYS**) to turn its page.
- **Groza:** all seventeen screens are live, those at the desks behind the pilots too; the made-up signal bars gave way to a defence page with the missiles on their way in.
- **KR-37 Rosomakha:** launch cells with hinged, numbered lids, louvres that close, smooth wing roots, a real tail between the nozzles, sturdier gear and intakes, and two new
  skins, BDF and PALA, with the marks of the two sides. The factory paint is gone; whoever wore it flies in BDF.

- **CB-43 Petrel, a new aircraft under the old name:** a 72 m heavy with a fixed crescent wing and four engines in the wing roots, for three trades. **Bomber:** three bays with two racks each, so every bay carries twice what it did. **Airlifter:** a 15 m hold with a ramp takes up to 62 t of vehicles, pallets or paratroops while the forward bays stay armed. **Tanker:** its Skywell hands out 40 t of fuel instead of 8 t. It has a new flight deck for two with an overhead panel and three crew stations behind, room for 150 t of its own fuel, and one livery for each side. It needs the largest hangar and more runway than before. Wing sweep and afterburners are gone; water injection helps at full throttle.

### New experimental weapon: XPB-7 Cathode

- **A particle-beam pod:** a hand-built accelerator on a pylon that throws electrons at the target. Hold the trigger: for most of a second it eats a channel through the air, then the burst goes down it. Let go early and nothing happens. After a shot it charges again for about four seconds, longer when shot after shot has drained the aircraft's capacitor. A Stormcell pod helps there.
- **Armour hardly helps against it.** The beam goes through several parts in a row and knocks out electronics for a few seconds, and it burns missiles out of the air. It bends up to ten degrees towards your target, so you point the aircraft roughly.
- **Climb for reach:** thick air stops it at about 2.5 km near the sea. At 5 km up it reaches 3.5 km, at 10 km up more than 5 km. The weapon sight shows the reach you have now.
- **The catch:** every burst blinds your own radar for a moment.
- It goes where jammer, flare, laser and anti-radar pods go. AI pilots do not pick it. Everyone in a session needs the same version of the mod.

### CH-56 Condor, the same crane finished

- **Outside:** the design stays, every part of it is remodelled: open girder with tanks and lines, bolted arms, forged legs with twin wheels, rotor heads with swashplate and dampers, separators and exhausts on the engines, two hoists and a hook under the belly. Two skins, **BDF** in greys and **PALA** in desert colours, both with the marks of their side; the older ones are gone.
- **Three stations:** a new flight deck for two and, one step down behind it, the loadmaster's cab: seat facing aft over the load, winch lever, hook and twistlock panel, hover stick, and a **LOAD** page with the container, its locks, the line, the load and its sway. Needles, compass, attitude ball and caution lamps show what the aircraft really does.
- **Six containers** with frames, corner castings, skids and doors of their own; each now looks like a part of the aircraft.
- **Kneeling:** every leg has a jack that follows it, and the wheels stay on the ground all the way down.
- The ventral gun turns 130° to either side instead of 160°, so that its barrel stays clear of the container's skids.

  same boot in every aircraft: power, the mark of your side, the aircraft's outline, a self-test of its real systems. The KR-37, HX-42, Skylark, Nightjar, Groza, RH-68 and
  CH-56 have it; the others follow with their new cockpits.

- **HX-42 Lingfeng rebuilt:** new skin, nozzles, intakes, landing gear, wheel wells and bays, and no more see-through gaps. The main legs now fold inward into the wing roots: the inner doors open
  for the wheel and shut again behind it. Like every aircraft it has two skins, BDF and PALA; the four old ones are gone.

- **New cockpits:** the **KR-37 Rosomakha** and **CH-56 Condor** have new flight decks, and in the Condor you see your pilot's arms and legs. The **HX-42 Lingfeng** has a sealed capsule with small, sharp screens and a new surround view.

### New spacecraft

- **SF-92 Dagger** — a space fighter, the first of two aircraft for maps without air, which now offer nothing else. The throttle sets the speed and the ship follows its nose; the auto hover key switches to drift, where nothing stops it but its own engines. Six interceptors or two torpedoes ride in bays in its shoulders, with a gun beside them. It takes off and lands on its legs: put them out and hold the brake to be let down.
- **FF-12 Lance** — a 110 m space frigate you fly from a cupola on its back. A coilgun runs through half its length and hits whatever the bow points at, two turrets shoot for themselves, two lasers burn what you pick, and 24 cells in its flanks hold torpedoes and interceptors. It needs half a minute for half a circle, starts in flight and never lands.

### New aircraft

- **KR-41 Koshchei-II** — a single-engine stealth fighter for air combat, rank 3. Up to four long-range missiles ride in the belly bay and four short-range ones behind doors under the cockpit, with a 27 mm gun in the port shoulder. Inside it carries nothing against the ground. Four pylons take more, but every loaded pair, and every open bay, makes it easier to see on radar. An air brake opens on its back when you shut the throttle. BDF and PALA aircraft each wear their own paint. The model was contributed by GryphusOne. Players only for now: AI pilots and factions do not use it.

- **FS-83 Starling** — a light fighter of the Valen Federation that breaks into three or five aircraft. Pick its SD-83 drones in the loadout: two on top, two on edge at the wing tips, or both. Joined, the whole formation is one aircraft: the drones' engines follow your throttle, reheat and all, their flaps follow your stick, and one pull of the trigger fires a missile from every aircraft that has one. With the wheels down their wings stand folded, so you can taxi; with the wheels up they swing out and lock. Hold **B** for half a second and all of them break off in the same instant, and fight beside you as your wing. Hold it again in steady flight above 1,000 m between 400 and 750 km/h, and two come home to the wing tips; hold it once more to wave them off. Small lights over the cockpit's one wide display show which drones are aboard, and blink while one closes in. Drones aboard are weight: the fighter pulls 9 g alone, 6 g with one pair and 5 g with two. Its own bay holds four missiles or bombs.

- **JF-45 Lanner** — a twin-engine militia fighter-bomber for short, rough strips. Two missiles ride in a closed belly bay, six pylons and two tip rails take the rest, and a 27 mm gun sits in the port shoulder. Foreplanes and a brake chute shorten the landing: brake with the throttle shut. Clean it is hard to see on radar; every loaded pair of pylons makes it much easier. Its main display shows flight, engines, systems or stores beside the map. BDF aircraft wear temperate camouflage, PALA aircraft desert camouflage. Players only for now: AI pilots and factions do not use it.

### New aircraft

- **KM-24 Kaiman** — a heavy assault helicopter in BDF and PALA colours, for players only for now. The gunner sits low in the nose behind a four-barrel 12.7 mm gun, the pilot above and behind, and eight soldiers ride in the bay and jump from split doors on both sides. Four pylons and four wingtip rails take rockets, missiles and tanks; the stub wings carry a quarter of the weight at speed. The tail rotor holds the nose straight: shoot it off and she spins.

### XF-72 Nightjar

- **Two skins:** BDF in light greys, PALA in charcoal with a red band. The hexagons are still those of its camouflage, tile for tile, now also on the flanks and the belly.
- **Rebuilt outside:** cast undercarriage legs with torque links and spoked wheels, smooth pressure windows, exhausts with real lips, petals and heat colours, rocket chambers in the Apogee pack.
- **Lamps:** the lights on the nose leg shine, and two red beacons blink on spine and belly; they go dark with the camouflage on.
- **Cockpit:** no more daylight through the roof and round the windows.

### Boscalloon

- **New: a hot-air balloon.** It starts from helicopter pads on land. Open the throttle and the envelope fills in twelve seconds. A third of throttle stays level, more climbs, less sinks;
  the stick drives a fan on the basket, roll or yaw turns it, the brake opens the vent. Unarmed, players only.
- **Two liveries:** the mark of the BDF or of PALA as tall as a house on front and back, BOSCALLOON round the belly, and that side's own pilot in the basket.
- **The cloth takes real damage:** every round leaves a hole where it goes in and one where it comes out, a blast tears the side it went off on, and big tears run on to the
  next tape. Hot air escapes through all of them, faster near the crown, so the burner works harder until it can no longer keep up. You see the sky through the holes.
- **Flight computer** on the basket's rim: height, climb, heat in the crown, gas, and square metres of cloth lost.

### Palaglider

- **Two liveries:** BDF in green splinter camouflage, PALA in stepped desert bands, on wing, harness, helmet, wingsuit and small canopy, each with its mark, its number
  and its own pilot, whose hands close round brakes and throttle.
- **The pilot sits in the harness** instead of in front of it, and the orange arms no longer run through the sleeves.
- **Flight computer** on the thigh: height, climb, air speed, petrol and the minutes it lasts, with the boot of the other cockpits.
- **Lights:** red, green and a flashing strobe on the hoop, a red light on the helmet. They answer to the lights key.

### New aircraft

- **QV-7 Lancehead** — an uncrewed interceptor that needs no runway. It waits upright on four fold-out legs, rises on four propellers, tips over above 35 m and flies on at up to 900 km/h; the auto-hover key switches between the two. Two missiles or a pack of glide bombs ride in the belly bay, which opens in level flight only. Players only for now, from large hangars and open pads.

### Aircraft

- **RH-68 Sparrowhawk, a new design:** the tiltrotor gives way to a light compound helicopter for fast raids. One five-blade rotor, two pusher propellers that drive it to
  400 km/h and hold the rotor's torque, a V-tail, two crew side by side under glass. Twelve small missiles in the nose, four in tubes on the pods, two pylons, a 30 mm chin gun.
  Paint for the BDF and the PALA. It needs the new `rh68` packs; with the old ones it stays out of the hangar and says so in the log.

### Aircraft

- **VS-4 Skylark:** its four fans are real machines now: metal lip, sound liner, motor, nine stators and seven twisted blades, on a tilt drive with bearings and cables. New landing gear
  with sliding legs, a toothed nozzle, round tyres, a proper seat top, and a cleaner cockpit with only the switches that do something. Two liveries, **BDF** and **PALA**.

### Aircraft

- **TR-59 Thunderhead** — an uncrewed tilt-rotor gunship. It rises on two proprotors whose pods take the outer wings along when they tilt, and cruises on four small pushers on its X-tail. A 30 mm chin gun, four missiles under a lid in the nose, eighteen guided rounds behind a door in each flank and one bomb pylon a wing. Two skins, BDF and PALA. Players only for now: AI pilots and factions do not use it.

### New aircraft

- **UH-14 Heron** — a light utility helicopter in the old tradition: skids, one engine, a long slim tail and big sliding doors. It seats eight troops, has a machine gun in each door and carries rocket pods, missiles or tanks on outriggers. The doors shut by themselves for the dash, and without its tail rotor it spins. Players only for now: AI pilots and factions do not use it.

### KY-44 Groza

- **Two skins:** BDF and PALA, picked in the hangar; without a pick your side decides.
- **Lift fans:** with the gear down sixteen fans turn in the wing between doors that swing up and louvres that open below; in flight they close to one smooth sheet.
- **Bow thrusters that pop out:** the blister on the flank is gone, in level flight the bow is smooth. Pull up or push down and on either side two doors fold back, four
  thrusters swing out and turn: flames down lift the nose, flames up press it down. Level off and they fold away. How the ship flies has not changed.
- **Lighter to draw:** the stern bay, the fighter cells and the structure behind the skin are drawn only while a door is open, somebody is aboard or the hull is torn.

### Core framework & extension lifecycle

- **Declarative `BoscaliExtension` & unified LIFO `ModuleContext`:** migrated all 10 feature modules (`Aircraft`, `Cockpit`, `Command`, `Mission`, `Multiplayer`, `Radio`, `Support`, `Theater`, `Wing`, `World`) and `CoreEffectsModules` onto `BoscaliExtension` with paired `BindState`, `BindPeerAuth`, `BindPeerDisconnect`, `AddRunner`, `EveryFrame`, `Every`, `AddNetMessage`, `AddHostCommand`, and `AddServerBroadcast` primitives backed by a single fault-isolated LIFO teardown stack.
- **Central `CoreLoop` scheduler & `UiScheduler` retirement:** consolidated 70+ Core, FX, UI, and feature `MonoBehaviour` tick loops (`MfdPageHost`, `HudLineWidget`, `ThreatPictureService`, `BattleAutosave`, `Core/Effects` services, and feature directors/managers) onto one zero-allocation root `CoreLoop` supporting `NetRole` (`Any`/`Server`/`Client`) and reactive `MissionProfile` subsystem gating, deleted `UiScheduler.cs`, and unified `MiscTabRegistry`, `RadialPageRegistry`, and `HangarPageRegistry` onto `ExtensionRegistry<T>`.
- **Drift-free `StateHub` (`CoreStateRegistry`) & teardown/lifetime bug fixes:** paired per-scene `ResetForScene` and teardown `ClearBindings` across all 26 `Core.State` hubs, fixed `UnityEngine.Object` `??=` lifetime bugs (`UNT0029`) in `MissionPrompt.Soundscape`, cleared `ParticleFx` & `PosterSound` caches on `FxBus.Shutdown()`, destroyed `DontDestroyOnLoad("BoscaliMapTemplates")` & cloned `GroundTemplates` prefabs on teardown, and eliminated the rogue `DontDestroyOnLoad("OccupiedMarkingDriver")` `MonoBehaviour`.

### AvionicsLib, shared airframe/audio/network kits & tactical map layers

- **Standalone `AvionicsLib` (`tests/AvionicsLib`, 131 zero-game-dependency files):** decoupled 131 `src/Core/{Math,Util,Ui,Ai}` files (including `RoadGraphPathfinder`, `Chatter/*`, `Strategic/*`, `ScopeBus`, `AvAudioSynth`, and `Bytes`) behind `AvionicsBootstrap` while keeping single-DLL `BSAPACK1` distribution; added `SpringDamper`/`AvEase`, `BallisticComputer` (`TrySolveStaticPoint`, vacuum + quadratic drag + shooter velocity inheritance + CPA), `AvHit.HierarchyRevision`-gated UI hit-testing (eliminating 10 Hz `GetComponentsInChildren` rescans), and lock-safe `MapPicker`/`BezelRegistry`.
- **`TacticalMapLayerBase` v2 across 8 tactical map layers:** added `TheaterVectorHost` surface-matrix projection and `DrawWorldRing` to `TacticalMapLayerBase` and unified `OpsMapLayer`, `UrbanSiegeMapLayer`, `TrenchMapOverlay`, `OrderMapOverlay`, `LogisticsMapOverlay` (retiring `MapInkOverlay.cs` and `AircraftTrailGraphic.cs`), `HellPortalMapLayer` (fixing negative-Z coordinate hash truncation), `CommsMapLayer`, and `Sa74MapLayer`—removing ~1,000+ lines of duplicate map-layer boilerplate.
- **`AudioKit`, `AvAudioSynth`, `FactionSideMap` & `AirframeKit` v2 (`-3,900+` net LOC across extensions):**
  - Added `AudioKit` (`Route`, `InferAudioType`, `LoadClipFromFileAsync`, and `StreamBytes`-first `UnpackCachedAsset`, eliminating 4–6 MB main-thread BSA byte-array reads on disk-cache hits in `MissionPrompt.Soundscape`, `ScenarioHost`, and `GigaflyAtmosphere`) and `AvAudioSynth` procedural mono synthesis/2D-3D `AudioSource` setup across 20+ audio systems.
  - Added `FactionSideMap` (eliminating 5 duplicate faction-side resolvers and fixing 3rd/4th-faction neutral-side mapping in `TerritoryControlView`), `CustomFactionKit` (`Mission`), and `GameAccess.TryGetLiveLocalAircraft`/`IsLive`.
  - Expanded `AirframeKit` v2 (`AirframePrefabBank`, `AirframeInternalCollisionFilter`, `HangarSupplyHelper` fixing mid-session hangar unlisting, and 19 shared `AirframeHookRegistry` Harmony dispatchers), `AirframeLiveryKit` (`AirframeInternals.cs`), `AircraftCockpitUiKit`, and `XvsDomeBootDriver`, retiring 66+ duplicate `[HarmonyPatch]` classes and ~3,000 lines of duplicated airframe/cockpit boilerplate.
- **Declarative networking, `ScheduleJoinReplay` & `AircraftSystemNet`:** added coroutine-free `NetHub.ScheduleJoinReplay` (replacing 5 late-join `WaitForSecondsRealtime` coroutines across `FireNet`, `WarNet`, `OpsNet`, `TrenchNet`, and `LandingZoneNet`), tripwire-safe `NetChannels.HostCommandHandler` & `ServerBroadcastHandler` wrappers, `NetHub.IsCurrentServerPeer` guards (`FireNet`, `FieldRepair`, `TrenchNet`, `SquadNet`), `PeerDisconnected` throttle eviction across all net services, and `AircraftSystemNet<TActive, TIntent, TState>` unifying 8 per-aircraft `*Net.cs` channels.

### Unity 6.3 (`6000.3.28f1`) fast paths, zero string shaders & `NonAlloc` physics

- **Zero-alloc GPU/texture/LOH & BSA fast paths:** eliminated `ComMapOverlay.ClearTexture`'s 16 MB LOH allocation via `GetRawTextureData<uint>()` in-place clear, switched `MeshReadback` to direct `NativeArray<byte>` GPU upload, `AvTextures.DecodeAlphaMask` to `NativeArray<Color32>` LUT decoding, `AssetStore` to native `BSC3` DXT5 mip-chain upload, and `BsaIndex` to persistent stream pooling with zero-alloc binary-search `WithPrefix` (replacing every external `AssetStore.Names` scan, guarded by `ArchitectureGuardTests` Invariant 14).
- **100% integer `ShaderIds` (82 shared IDs), `Physics.*NonAlloc` & zero-boxing `GameRefs`:** eliminated all 554 string-literal shader property calls across all 1,318 `src/**/*.cs` files (guarded by `ArchitectureGuardTests` Invariant 13), converted every multi-hit `Physics.RaycastAll`/`OverlapSphere`/`OverlapBox` call in the codebase to `Physics.*NonAlloc` (guarded by Invariant 14), pruned 100+ dead `GameRefs` entries, and replaced remaining boxing `FieldInfo.GetValue`/`SetValue`/`MethodInfo.Invoke` sites with startup-validated `Reflect.FieldRef<TTarget, TField>` and compiled open/expression delegates.
- **Offline guardrails, filterable test runner & LLM agent shortcuts:** expanded `ArchitectureGuardTests` to 16 full-repo invariants (17 checks, including Roslyn C# 12 AST validation across all `src/**/*.cs`, Mirage 16-bit wire-ID uniqueness, Core `Math.*` shadow & Unity `Object` `?.` checks, `nomodkit` repo-cleanliness parity, and live doc-link validation), added `--filter`/`--quiet`/`--list` and failure recaps to `BoscaliSummer.Tests`, and added `llms.txt`, 12 hierarchical `src/**/AGENTS.md` guides, 4 `.agents/skills/*` skills, and the 16-subcommand stdlib `bs.py` CLI.

### OPS: every branch plays its own way

- **Fires, the guns need eyes:** barrages and guided rounds go for enemies your side has found. One you see is hit where it stands, one that has slipped away is shelled where it was last seen, with a wider spread, and with nothing found the salvo covers the area. The aim marker tells you which it will be before you fire. A guided round takes a lased target first.
- **Cyber, the trace:** every BLACKOUT and AD NET DOWN raises a trace that fades while the line is quiet. The hack that fills it still goes through, but then the enemy sees your FOB and the data center is off the air for 90 s. In return both rest far less between hacks: 40 s instead of 65 and 70, and 30 s in their second mode. The panel shows the trace and what the next hack adds.
- **Special forces, the team stays in:** when its mission is over, the team hides where it stands for 4 minutes and takes the next call near it at once, without a helicopter. SABOTAGE now sets a charge with a 12 s fuse: find the team in time and it never goes off.
- **Space:** in LOCK mode GMTI TRACK takes the satellite's camera along with the convoy until you look elsewhere. A FOB under a falling rod is warned in time, and the aim ring shows how far the blast really reaches.
- **In the air:** the HUD tells you when you fly through a jam or a hack, yours or theirs, what it does and how long it lasts, and when a gap in the enemy's air defence opens within 8 km.
- **AI commanders:** they found their FOB behind a town, well back from the fighting but within its guns' reach of the town they attack, and move it when the attack goes on somewhere else. They scout before they shell, save up for their big missions instead of scanning over and over, and risk a full trace only in the middle of an attack.
- **Fixed:** STARFALL was locked for good with wing progression off. A smoke shell shot down on its way still laid its screen, and a screen worked on aircraft high above it. Joined players saw neither the flash of a satellite being shot down nor the second blast of a burning truck. Shell and rod trails jumped when the camera flew far. The optics forgot their expanded size. Range rings on the map left out your authorizations, and two missions on one target wrote over each other there. One mission filled the radio with the same line six times. With time sped up, FOB trucks overshot their pads and OPS points came in no faster. FOB trucks now come up a lane of their own, straight behind their pad, instead of turning in beside it. Special forces helicopters, and other AI ones, first turned back when they set off away from the middle of the map, and some fell to the ground doing it.

## 0.3.0.1 — Nuclear Option 0.35 third test pre-release

**Requires Nuclear Option 0.35 "Cold Front" (Unity 6).** The biggest update so far: the Groza is rebuilt from the inside out, and there are a new gunship, a missile submarine, a drone truck, two unfinished maps to try, a remade Fuzzball, autosave, a wider V map and many fixes to aircraft, airfields, the war and multiplayer. Much of it has only had light testing, so expect rough edges.

### New aircraft, ship and truck

- **VX-77 Stargazer** — a two-seat tilt-pod gunship with vertical take-off and landing, about 225 m/s, a 30 mm chin gun, weapon bays and a belly railgun that drops once the wheels are up. Players only for now: AI pilots and factions do not use it.
- **Fathom class submarine** — a new ship for the mission editor and ARES. She dives by herself where the sea is deep enough, cannot be seen there, and fires ten Piledriver ballistic missiles from under water once a mission has escalated far enough for strategic strikes. Hit her and she has to come up.
- **DLV-2 Sokolnik** — a six-axle truck with one sealed launch box. It holds one **Hammerhead**, one **Manta**, two **Sakers** or four **Remoras**. Take control of the truck, stop on open ground and pick **LAUNCH** in the unit menu. You start in the dark: the box rises, the seal opens and you leave on rails, then you fly the drone. **LOAD** changes the drone; an empty box takes two minutes to refill. Call one to your FOB in **OPS**, or place it like any other ground vehicle.

### KY-44 Groza, overhauled

- **Bigger and new inside:** 279 m long. The hold, the stern air deck, the fighter bay and the gun halls are rebuilt with real frames, rails, hoists and lamps that light the rooms.
- **Command bridge:** behind the pilots eleven crew sit at their desks and two more stand at a live map table. White lamps by day, amber strips at night, red light and a horn when missiles come in or the ship is hit. Tap **V** to look from the commander's chair, deck control, the belly gun or the ramp while you keep flying; hold it for the quick map.
- **Stern air deck:** two more fighters ride in the tail. A crane carries each one over a floor hatch and lowers it through the belly. To come home, a fighter flies onto a car on rails behind the open ramp, and the car pulls it in. You can call one home from up to 25 km away.
- **Unload on the ground:** parked, she lowers the ramp to the runway and her vehicles roll down it and drive clear. In the air they still leave under parachutes.
- **AWACS Groza:** a new role with a 34 m radar on the back. Its operator also sees ships and moving vehicles on the map.
- **More weapons in the wing cells:** eight AGM-68 or AAM-36, six AShM-300 or glide bombs, four cruise missiles, ARAD-116 or bunker busters, or two ballistic or boost-glide missiles in each cell. The strike pylons take anti-ship missiles, radar decoys, gliding torpedoes and blackout bombs, the outer ones jammers and self-defence pods.
- **Landing gear** on twenty legs that come down in a wave, hull windows that shine after dusk, and a lighter far view.

### New maps (work in progress)

- **Kaizen [WIP]** — a free city on floats round a drowned volcano, with a space elevator 2,400 m high in the middle. Fly between its towers and through the arches at the elevator's foot, and land on pads high on its tower. **WarBox**: two carrier groups fight over the city's only airport. **Fuzzball**: dogfights round the elevator.
- **Hollin [WIP]** — a jungle mountain with a world of rivers and halls inside it, wide enough for helicopters. **WarBox**: Boscali holds the mountain, Primeva comes up from the river.
- Both carry **[WIP]** beside their names in the menu: you can play them, but they are unfinished and will still change a lot.
- Known so far: their missions are only lightly tested and none has been played to its end, neither map has been tried in multiplayer, AI helicopters can crash when they land at Hollin's two high camps, and Kaizen loads a few seconds longer than the other maps.

### Aircraft

- **New cockpits:** the **KR-37 Rosomakha** and **CH-56 Condor** have new flight decks, and in the Condor you see your pilot's arms and legs. The **HX-42 Lingfeng** has large, easy-to-read screens and a new surround view.
- **CH-56 Condor:** it hovers still with hands off and is simpler to steer. The power levers move the right way and the engine gauges work.
- **Jet landings:** AI pilots now usually bring the FS-76, KR-37, CB-43 and Nightjar down on their wheels instead of wrecking them.
- **Nightjar take-off:** the nose comes up at about 270 km/h instead of 570. The nose leg is stronger, and the false OVERSPEED warning is gone.
- **CB-43 Petrel:** it takes off after about 1.4 km instead of 2.2 km, holds its nose up better at landing speed and has a working air brake.
- **KR-37 Rosomakha:** the rudders open as an air brake at idle and open lift doors slow it down. The see-through slits at its control surfaces are gone, and AI pilots no longer take it from landing pads, where most of them lost their weapons on the edge.
- **SV-78 Shearwater:** radar cancellation now runs 25 seconds at a stretch instead of flickering, GHOST jams for its whole charge and the HALO team is 8 paratroopers.
- **Terrain follow** on the SV-78 and RH-68 climbs over ridges and holds its height in turns instead of flying into the ground.
- **RH-68 Sparrowhawk:** AI pilots fire its weapons, and the rotors wind down with the engine off.
- **Missile-defence lasers** on the CB-43, RH-68 and SV-78 now go after incoming heat missiles, not your own.
- **HX-42 Lingfeng:** hangars offer it again; in the first 0.3.0.1 no airfield did. Roll and yaw no longer jump at the edge of the stick dead zone.
- **FS-76 Black Kite:** stronger landing gear, and it is no longer offered on carriers.
- **Stores and damage pictures:** they now show which stations are loaded or spent and which parts are hit on several of the mod's aircraft.
- **Drones flown by link** keep their spotting, laser, flares and jamming, and the screen tells you which key brings you back.
- **Glaive:** fired with nothing marked, it now opens ahead of you instead of being lost. It also no longer bumps into your own aircraft right after launch, which could send it off course.
- **Skylark:** switching from drone to plane mode no longer throws the nose up.
- **Groza:** with the throttle closed on the ground it brakes to a stop, and AI carrier Grozas launch their small fighters.
- **Palaglider:** gunfire and blasts can bring it down now, and it no longer drops flares or chaff.

### Maps and world

- **Forests** reach about three times farther (12 km instead of 4 km at the default tree range, at most 20 km) and thin out instead of ending in a line. From high up they stay on the ground; before, they disappeared. Blasts, burn marks and fallout work on the far forest too.
- **Clouds** now hold still instead of drifting and boiling.
- **Clouds stay out of the aircraft:** flying through one no longer fills a large cabin or flight deck with fog.
- **Smoke:** the game's own smoke is back. The volumetric look that the first 0.3.0.1 put on all smoke is gone, from the game's effects and the mod's.
- **Northern lights** fade in all together; they used to start as a few lone streaks that looked like falling flares.
- **Christmas anomaly:** Santa is a normal, angry man now. The North Pole battle has eight rounds instead of five, with Santa in rounds 4 and 8, and fallen elves drop health and ammo. The free refill between rounds is smaller. If you already beat him, that stays.
- **Pilots on foot:** pilots who eject or climb out stand in a proper suit of their side, with arms that hang at their sides.
- **Airfields:** AI planes slow for taxi corners, keep their distance in the queue, stay on the paving after landing and take off in the right direction.
- **Mod maps:** planes no longer break their gear leaving shelters or on outer taxi corners, and blast fences and landing pads are clear of the taxi lanes.
- **Helicopters** no longer land on or appear inside one standing on the pad.
- AI planes no longer start from sea platforms, where they rolled off the edge.

### War, OPS and wing

- **Front lines:** a town you take stays on your side and is no longer retaken by the old owner's empty buildings.
- **Columns** no longer freeze behind a moved, stuck or lost vehicle.
- **Supply and trenches:** one cut-off factory no longer starves your whole army, and trenches keep being dug at the current front.
- **Orders:** the game now tells you when an order makes you the general, how to hand command back, and why an attack is waiting or has failed.
- **Aircraft in the war:** air assaults use only helicopters your side has in stock. Flights against air defences carry anti-radar weapons.
- **Contracts:** offers you did not accept no longer pay out, accepted ones run out, convoy jobs can be won and the card shows what you are really paid.
- **Production:** bombing factories now slows a side down, and vehicle types no longer pile up while others are never built.
- **War messages** repeat far less, say whose loss it was and are kept in the field log.
- **FOBs:** long moves take minutes instead of up to 25, and you can no longer rebuild one on enemy ground.
- **OPS:** orbital scans show air defences and radars first, and you are told when your satellite is jammed or a scan ends.
- **SOF and air assault:** you can fly their helicopters yourself without the mission taking them back.
- **Your own pilot:** each war gives you a different pilot, and you can save one and choose who flies next.
- **Direct control:** shots from a moving vehicle land where you aim, the gun ring shows where the shell will fall and the outside view starts flatter. Wheeled vehicles turn tighter at speed. Among trees the gunner sight and binoculars look past the leaves around you, and the outside view keeps your vehicle in sight. NEXT UNIT steps to the nearest vehicle you have not been in yet. A vehicle told to hold stays where you leave it, and vehicles without a radar keep their other turrets shooting.
- **TW-7 Volot:** the walking mech takes longer strides the faster it goes and breaks into a run. Before, it played the same short steps faster.
- **Vehicles and ships you sent somewhere** show a line to their destination on the map while selected. It turns yellow when one is not getting anywhere. A group sent to one spot parks side by side instead of ramming into a heap.

### Game modes

- Only **WarBox** and **Fuzzball** are offered now. The other modes are switched off until they are reworked.
- **Fuzzball** is now an arcade mode: at least six a side in twelve kinds of fighters, and a lost plane is replaced in about two seconds. If your last hit brings a plane down later, the kill is still yours.
- **Fuzzball rounds:** AI pilots stay in the fight, a scoreboard shows the clock and kill calls, and the next round starts by itself.

### Map and MFD

- **V map:** it is now wide, see-through and bigger, with the flight view slightly blurred behind it. It reaches the edges of large maps.
- **V map markers:** unit symbols are larger, and the landing zone, range mark, return field and nearest airfield show distance and bearing.
- **War map:** no more texts lying on it. The key along the top, the front tags and the standing names are gone; point at an airfield to read its name.
- **Front lines** are drawn only where the two sides meet on land. The stray bars over open water and on far beaches are gone, and a coast behind the enemy's ground no longer shows in your colour. Sea supply routes show under **Logistics** only.
- **Airfields** are plain circles on every screen that lets you pick one.
- **Plainer wording:** war, OPS and other pages use full words and much less how-to text. The command button now reads **TAKE COMMAND** or **HAND TO AI**.

### Cockpit, HUD and sound

- **MOD HUD** under **SET > HUD** switches between **GAME**, **LIGHT** and **FULL**.
- **BINGO** now says how many minutes of fuel you have at cruise and how far home is.
- **New calls:** **WINCHESTER** when your last weapon is gone, and **FLARES OUT** or **CHAFF OUT** when you run dry.
- **Landing line:** after a flight it shows touchdown speed, kills, score and funds.
- **Camera views:** **VIEWS** on the C menu's FLIGHT page offers pilot, tail, wingtip, belly, fly-by, enemy and last-weapon cameras.
- Third person no longer shouts **PULL UP** on the ground or during a normal landing.

### New players

- **Key hints** show the mod's main keys for the first ten minutes of flying. **F11** hides them.
- **HELP** page: a short list of first things to try.
- **First mission screens** are shorter, with much less text.

### Saves

- **Autosave** every 5 minutes in single-player battles, keeping the newest six per mission. You can change the interval.
- **SAVE BATTLE** is in the pause menu, and quitting or restarting with more than five minutes unsaved asks twice.
- **Loading** warns you about saves that would not load properly, before the running battle is stopped.
- **Kept after loading:** your FOBs and OPS points, accepted contracts, the general's seat and destroyed war plants.

### Multiplayer

- **Messages:** joined players now get the war, OPS, siege and kaiju warnings that only the host saw before.
- **Joined pilots** now have chaff, can jettison stores and get their FOB perks, and their guns can start fires and damage garrisoned buildings.
- **Direct control** for joined players now aims, shows its sight and reports hits, kills and incoming fire.
- **Stealth and jamming:** RAM coating, Nightjar camo, laser inhibit, smoke screens and Blackout now work for joined players.
- **Seeing each other:** tilting engines, thruster puffs, laser marks, parked vehicles and rubble now look right for joined players.
- **Fixes:** joined players are no longer kicked for dropping chaff on a dedicated server or for flying the Nightjar fast.

### Performance

- Calm seas, the map, road routes, turrets and key hints cost less, and the key hints no longer cause a short stall every 15 seconds.
- A parked view with clouds costs less, and the sky reflection is redrawn only when light or weather changes.

### Fixes

- Autoland no longer leaves your screen stuck in a grey-out.
- A donation the server refuses is no longer reported as sent.
- Primeva's KR-37, CB-43 and SV-78 wear their side's paint.
- Most FOB trucks now stop on their pads; before, many rolled past and jumped back.

### Known issues

- Many of the smaller fixes for aircraft, the war and multiplayer were only tested briefly, and no long war has been played to its end.
- **Long wars get slower:** with every system switched on, the frame rate can fall to about half after 40 minutes. The cause is not found yet.
- **Groza in multiplayer:** when a joined player flies the carrier Groza and calls its fighters home, they may not get back aboard.
- The CB-43's ejection goes through the closed roof, and so does the Nightjar's seat.
- The AI general never attacks across a sea, so sides split by water can stand still.
- Multiplayer: only the host can command wingmen. Story mission joiners cannot join a side, and joiners cannot walk the ship on Clause Nine.
- On a dedicated server, mission scripts never run.
- Everyone in a multiplayer lobby needs the same build of the mod. This one replaces the 0.3.0.1 of 23 December and the short-lived 0.4.0.0: if you have either, download it again.

## 0.3.0.1, first build of 23 December — Nuclear Option 0.35 second test pre-release

**Requires Nuclear Option 0.35 "Cold Front" (Unity 6).** This is the second test pre-release for 0.35. It is much bigger than the first one and much of it is freshly merged: expect rough edges, and it will not load on 0.34.

### New aircraft

- **CB-43 Petrel** — heavy swing-wing bomber with three internal bays.
- **CH-56 Condor** — tandem-rotor heavy skycrane that carries mission pods.
- **HX-42 Lingfeng** — forward-swept stealth fighter with a sealed cockpit.
- **RH-68 Sparrowhawk** — hybrid-electric stealth attack tiltrotor.
- **FS-76 Black Kite** — faceted stealth fighter with internal bays.
- **Palaglider** — a slow paramotor trike for sightseeing. The pilot can jump off, fly a wingsuit, open a canopy and walk away. Players only.
- Every aircraft of the mod now shares one standard for interiors, damage, lights, hit shapes and engine sound. The **Skylark** and **Nightjar** have new cockpits, the **Shearwater** a new flight deck, and the **Groza** a railgun and a laser.

### New aircraft screen

- The whole aircraft and loadout menu is remade in the style of the MFD. It opens one page at a time and leaves the aircraft in full view: drag to turn it (not inside a ship), use the wheel to zoom. Click the open page's tab again to put the page away. The weapon stations are still along the bottom, the airfield is on top and **Fly** is in the bottom right corner.
- **Aircraft:** search by name or number, filter by role, sort by price, rank, speed, payload or stealth, and star your favourites. Point at an aircraft to compare it with the one on the apron. Aircraft that stand at another airfield say which one, with a button that takes you there.
- **Weapons:** click a station to see what fits on it, sorted by purpose, with pictures, prices and weights. Point at a store to compare it with the fitted one. A line shows where the station is on the aircraft, and stores you cannot have yet say why.
- **Livery:** every livery is shown as a picture of your own aircraft, from four sides.
- **Airfield:** a map with all airfields and a close-up of each of yours. You keep your aircraft and its setup when you move.
- **Setups and tuning:** ten saved setups for each aircraft, the game's own ready-made loadouts, undo and redo, and four ready-made tuning kits. The menu opens on your last aircraft with its last setup, also after you restart the game.
- The new screen is on by default. To turn it off, switch off **New aircraft screen** under **SET > THIS PILOT > PANELS > HANGAR**. To see the game's own menu just this once, click **Classic** in the top right corner; **New menu** above its Back button returns.

### Maps and world

- **Marisol Islands**, **Ashkara**, **Tassara** and **Hvitsund** are redrawn, with clear water, views below the sea and country beyond the border. Hvitsund is bigger and has an aircraft tunnel.
- **Clause Nine** — a new map: open sea and one ship, with rooms to walk through, things to use aboard and a deck to fly from.
- **Christmas anomaly** on the <kbd>F7</kbd> page: chase the sleigh, then fight on foot at the North Pole.
- Clouds are reworked and cost less. Lights glow in cloud only for real flames. All smoke, the game's own too, uses one new volumetric look.
- **Contrails** are rewritten and cost almost no frame time. They form only in cold, high air (from about 7.5 km when it is moist, 9 km when it is dry), stay short in dry air and spread under overcast. They drift with the wind, are lit by the sun like the clouds and hide behind them. They no longer zig-zag, twist, pop or vanish when many aircraft fly at once.
- **Vapour** is rebuilt: a cloud around the aircraft near the speed of sound, twisting trails at the wingtips and sheets over the wings, now also on AI and other players' aircraft.
- Rainbows and runway spray come from rain, not from snow, and wings make no vapour in dry air.

### War, OPS and wing

- **Bigger ground war:** larger armies that drive in columns, a new AI general and clearer orders. Loading a save no longer brings in a second army.
- **AI pilots** fly by tier, from Novice to Legend, and keep formation under an air commander.
- **OPS from the cockpit:** select an enemy vehicle, building or ship and tap <kbd>U</kbd> to see which mission your FOB can send there. Tap again for the next one, or hold to send it. OPS may also offer it by radio: answer YES to arm it and YES again to send it. Your kills earn Operation Points, half as much again inside one of your side's running missions. Kills by your FOB's own vehicles pay you score and money and count for your contracts.
- **OPS missions you can plan around:** a mission shows the time to impact from the moment its truck sets off, and the HUD, map and AR marker follow it until the last round. Rounds in the air land even if the battery is lost. Fortification now decides how much of a FOB a barrage destroys, and a FOB warns its owner of an incoming barrage or guided round.
- **OPS fixes:** the war no longer drafts FOB trucks and guards for its own battles, trucks no longer stall on the way to their firing point, and founding a FOB, joining a game with finished FOBs and an open OPS page cost far less frame time.
- **SKYWELL** is reworked: the drone does all the fuelling, and the C-75 carries the kit as hold cargo.
- **ARES live editor:** as host, press <kbd>Ctrl</kbd> + <kbd>Y</kbd> for a free camera over the battle, where you can pick, move and edit units.

### Cockpit, HUD and sound

- **QoL — separate speedbrake:** enable **SEPARATE SPEEDBRAKE** under **SET > THIS PILOT > HUD > FLIGHT AIDS** to hold the real speedbrake/split surfaces with **SPEEDBRAKE KEY**, the **QoL > SpeedbrakeHotas** button, or both controller triggers while keeping the throttle wherever it is; throttle 0 no longer opens the speedbrake when enabled.
- **New pilots:** Boscali and Primeva each have their own pilot, with a closed full-face helmet and a sleek flight suit in their side's look. You see yours in the cockpit, and everyone's through the canopy and after an ejection.
- HUD warnings stay clear of the compass, and **Mission Control** is smaller, calmer and quieter.

### Fixes

- **Map:** the front line is now the border of the control zones, so the two always show the same ground.
- **HUD:** labels no longer turn into solid blocks after the start-up. The HUD and the map come back after a video in the middle of a mission; the prologue's helicopter flight started without them. In the 3D HUD, the nozzle gauge now moves in the mod's VTOL aircraft, chaff and the countermeasure pods show their own name and rounds, and the soft warning tones work. The Lingfeng's status line sits at the bottom edge, clear of the compass.
- **MFD:** money reads in the same units everywhere, long labels end cleanly, and the FAC page always updates. The map no longer warns about a missing map while it is still loading, and leaving a mission with the map open no longer upsets the next one.
- **War:** a loaded save no longer doubles the war's units. Convoys and generals that got stuck move on, and paradrops look for better ground. Escorts that lose their transport fly on instead of heading for the middle of the map. Units lost to a flood count as losses, and a mission's own formations keep their speed.
- **OPS:** a base tries again after a building could not be placed. Building one no longer freezes the game. Smoke screens, EMP and impacts show at the target instead of kilometres away. Special forces helicopters keep out of the real reach of radar SAMs.
- **Aircraft:** AI pilots take off, fly a proper approach and land in the Shearwater, Sparrowhawk and Skylark. The Black Kite's stores wait for the bay to open instead of flying through the hull. Autoland keeps its throttle and brakes. **JETTISON STORES** in the C menu now really empties the pylons, every player sees it, and the stores can be loaded again. In multiplayer only the host can use it. The Groza's guns aim at where your side last saw the target, like every other gun.
- **Aircraft parts:** in flight the game keeps wings, doors and pylons as separate objects, and several functions could not find them. The C menu works the sling hook and the bay doors again, troops board and leave through the right doors, the Shearwater opens its own for them, Skywell can fuel the Petrel, the Viper can be aimed by hand, the Groza's turrets hold their fire behind friendly aircraft, and wingtip trails start at the wingtips.
- **Nightjar:** its engines show their flames, and the weapons screen shows its own outline.
- **Kneeboard:** it shows the new weapons after every rearm, on slower computers too.
- **Drones and walking:** the Manta's pilot looks out from the nose, not from inside the weapon bay. Taking over an aircraft from the map while on foot puts you in its cockpit.
- **ARES:** Cast OPS flies its missions again, and the live editor keeps working after the map, a pause or the results screen.
- **Weather and effects:** rain stops while the game is paused, burnt patches stay on the building they belong to, and the game's **Camera auto NVG** option works again.
- **Performance:** weather, sea foam, smoke and the map's news line cost less each frame, and the map opens faster. The sky's reflection, which caused a small stutter every second, is drawn only every third second.
- Works around two crashes in the game's own engine: one while a map loads, one while a frame is drawn.
- Field repairs reach every player. Ships placed from ARES stay where you put them. The CH-56 rotor gauge reads correctly.

### Known issues

- The newest aircraft, cockpit and cloud changes have only had light testing. The FS-76's landing is untested.
- AI pilots of the Shearwater, Sparrowhawk and Skylark still lose or damage an aircraft now and then: near mountains on the way in, while taxiing or while taking off.
- Snow and wet ground show on the game's own maps only, not on the mod's.
- Some wing radio and Tassara prologue lines still play as text only.
- Multiplayer is experimental. Only the host can call and command wingmen. Everyone in the lobby needs **0.3.0.1**.

Replace `BoscaliSummer.dll` with the release download. Players joining the same multiplayer lobby should all use **0.3.0.1**.

## 0.3.0.0 — Nuclear Option 0.35 test pre-release

**Requires Nuclear Option 0.35 "Cold Front" (Unity 6).** This is a test pre-release of the 0.35 port, not the finished 0.35 update: expect rough edges, and it will not load on 0.34.

### 0.35 port

- Boscali Summer compiles and runs on Nuclear Option 0.35: updated game bindings, the new scene-based map loading, 0.35 cargo and loadout handling, and URP 17 RenderGraph passes.
- The centre of the HUD now comes from the game's physical HUD; the mod keeps the edge HUD and styles it in the game's visor green. The Vanilla+ HUD style has been removed.
- The mod's weather owns the clouds, terrain snow drives the game's own snow on the game's maps, and "Basegame Radio" hands over to the game's dynamic music.
- Custom maps load as scenes again with 8192-texel bakes and a collider stride fix. The 0.35 **Inland** map has a new 3D relief chart and heightfield.
- Vanguard's Remora, Manta and Saker drones fly as a Hammerhead-derived airframe while a player holds their link.
- Multiplayer parity fixes: client handlers bind when the client starts, parked ground vehicles keep the host's pose, and late joins spawn correctly.

### Also new since 0.2.17.5

- Vanguard 2.0 equipment, including new electronic-warfare, drone, ordnance and utility systems, plus Fenrir and Hadrian updates.
- New ground vehicles and a reworked **HUD**, **MFD** panels (lighter and more stable), **Mission Control**, politics and resource plants, and weather, sea and cloud polish.
- The **Glaive-2D** swarm dispenser replaces the earlier Glaive models; aircraft and Vanguard meshes were optimized and the atlas maps reworked.
- **Map generator:** grid-plan cities with functional trunk roads separated from decorative streets, richer ground cover, rock and farmland masks, and all four maps re-baked with zero audit findings.
- **Polish and fixes:** aircraft/Vanguard 0.35 capacitance and recharge-rate fixes, proxy-fuse handling, collision-mask fixes and Glaive mini-drone terminal steering; Encyclopedia, Weather, Str and Drone MFD performance fixes.

### Known issues

- This test build covers the 0.35 port and today's polish pass. Some 0.35 follow-up work is still open: custom-map crop fields can render near-white, some relief maps still need re-baking, and several scenarios are unverified.
- Some wing radio and Tassara prologue lines still play as text only.
- Multiplayer is experimental. Everyone in the lobby needs **0.3.0.0**.

Replace `BoscaliSummer.dll` with the release download. Players joining the same multiplayer lobby should all use **0.3.0.0**.

## 0.2.17.5 — Consolidation and Reorganization 3/4 update

Take the general’s seat to decide what your factories build, then follow the resources that supply them on the map. This update also brings a redesigned hangar, new cockpit cues, and two radio stations.

### Theater and map

- Open **Theater → Production** or **Faction → Production** to assign factories to aircraft and vehicles. The production page shows what your side holds, what it uses, and how shortages affect deliveries.
- Select a material to highlight its deposits in **Logistics** or on the flat map’s **Industry** layer. Select it again to clear the filter. Deposits stay off the Tactical and Ops views.
- The **Ops** page groups base construction, orders, and status updates. The map sidebar folds away to give you more room to follow the front.

### Hangar and flight

- Search the aircraft list, save presets, and undo or redo changes in the hangar. The message feed now sits above the selection row.
- The **KR-37 Rosomakha** has a revised cockpit and airframe. It’s available wherever the Ifrit is listed and starts clear of fighter shelter doors.
- The **XF-72 Nightjar** has revised nose gear and steering. With the virtual joystick enabled, rudder input takes priority while taxiing. The **SV-78 Shearwater** now opens its cabin doors in the hangar preview.
- The HUD shows fuel and throttle beside the flight path. A waypoint cue gives you distance and time remaining.

### Radio and weather

- Tune to **Basegame Radio** for the game’s soundtrack or **Custom Radio** for your own music.
- Weather stays where the mission places it until the host changes it. Older settings for changing weather and weather pace are ignored.
- Clouds follow camera cuts and weather changes immediately, including when the camera is stationary. Switching cloud settings no longer flashes the previous sky.

### Install or update

Close the game and put **BoscaliSummer.dll** in `Nuclear Option/BepInEx/plugins/BoscaliSummer/`, replacing the previous DLL. The download includes the assets. Move any old `assets` or `Maps` folders out of the plugin folder. Keep your saves and settings in `BepInEx/config`.

Multiplayer is experimental. Everyone in the lobby needs **0.2.17.5**. Some wing radio and Tassara prologue lines still appear as text only.

## 0.2.17.3c — SV-78 Shearwater, OPS authorizations and FOB markers

### Aircraft

- New aircraft: the SV-78 Shearwater, a stop-fold tiltrotor transport. It takes off and lands like a tiltrotor, then stops its rotors and folds them back to fly as a jet. It comes in four liveries and carries a stealth and electronic-warfare suite with PASSIVE LO, DRFM CANCEL and DRFM GHOST modes. This is an early version of the aircraft: expect rough edges.
- More work on aircraft presentation: updated KR-37, Nightjar and Skylark visuals, new MFD plates and text, and an updated satellite console on the command map.
- The Groza's role presets use the game's own loadout dropdowns.

### OPS

- Skill picks are now authorizations. Grades 1-3 of SPACE, CYBER and SOF clear tiers 1-3 of that branch, to build and to task (grade 1 is free); FIRES is never gated. Grades 4-6 are mastery: they improve cooldown, cost, duration and reach, and add one extra module slot. Authorizations with no matching mission yet (STARFALL, ORBITAL ROD, SIPHON, EMP and TIER ONE) give an interim bonus that says so. In multiplayer the host decides, so everyone plays by the same grades. Your picks and saves carry over, and the pilot panel's SKILLS tab is now called AUTHORIZATIONS.
- A base grows along three paths: COMMAND (core, FIRES and SOF), OPS (SPACE and CYBER) and a new SKILL line of three buildings (AID STATION, FLIGHT SCHOOL and TACTICS CELL) that give wing perks to your own aircraft and your wing. The FOB tab shows the paths, the cleared tiers and mastery, and the skill buildings, and a locked tier says why it is locked.
- A FOB you order is on the relief map straight away. The OPS view marks it with a flag in a square, one pip for each core step that stands, and a ring round its ground. It is gold while its trucks are still driving in or the base is moving, so a base you just ordered shows before its first truck arrives. In the OPS overview your side's other FOBs and any enemy FOB you have found are marked too, and the bottom bar counts them. Point at a marker to read the base, its state and when its trucks arrive.
- FOBs and OPS targets are placed with the right mouse button, like every other map tool. Esc cancels, and the left button keeps panning and selecting. The map banner and the OPS page now say so, and if another map tool already holds the map the OPS page tells you instead of doing nothing.
- The FOB tab says what to do next. The place button names its price (PLACE FOB 30P) or what you are short of, turns into CANCEL while you choose ground, and the footer walks a new player through it. A base whose trucks are still on the road reads "Setting up · 3 trucks inbound · first in 2:27" instead of naming a core building that has not arrived. The core and skill build rows now sit right under the FOB card; the path, authorization and synergy summaries follow them.

### War

- Trench lines are dug along the front and garrisoned for ground forces to fight from. In multiplayer everyone sees the host's trenches, and the command map draws them.

### SA-74N

- The SA-74N mushroom is rugged instead of smooth. The stem and the dust skirt billow and twist in lumps of every size, the head carries bubbles down to its smallest folds (most visibly on its underside), and pale fallout streamers hang from its rim in the minutes after the burst.
- A broken bank of dust rolls out along the ground around the foot of the stem, so the skirt melts into the land instead of standing on it with a flat edge.
- Haze reaches the plume. A distant column fades into the horizon haze and keeps a little of its own folds, the high cloud takes the sky's blue, and the whole plume sits in the dusty air of the aftermath instead of standing crisp in front of it.
- The aftermath is one lighting change instead of several: the sun dims and reddens through the firestorm, then the day goes to a cold grey dusk with warm highlights, cool shadows and a fog that thickens with the ash. The cloud is lit by the same dusk.
- Ash falls as flakes of every size around the camera, lit by the sun's forward scatter and warmed by the fire, with embers while the firestorm burns. The fall follows the camera, so it still reads from a fast cockpit.

### Visuals page

- Fewer options on **SET > VISUALS**. Gone: the cinematic **LOOK** choice (the grade keeps the Atmospheric look), **SKY DITHER**, **EDGE SMOOTHING**, **SHARPENING** and **SHARPEN STRENGTH**, **VISOR CURVE** and **REFLECTIONS** (the visor keeps its default curve and full reflections), the **CINEMATIC CLOUDS** switch, the **GROUND** group (**FOREST VARIETY**, **GROUND VEGETATION**, **TERRAIN DETAIL**) and **TRAFFIC DENSITY**, which you still set on the Radio panel's Military tab.
- The dither, sharpening and SMAA passes no longer run, and neither do the forest, ground-vegetation and terrain-detail passes. Settings saved for them are ignored.
- Volumetric clouds always draw while the weather runs, so cloud quality and detail sit together in one **CLOUDS** group. **SKY OPTICS** joins the rest of the sky, **MISSILE BOOM** and **BATTLE AUDIO** join the other sounds in one **AUDIO** group, and the groups always appear in the same order.

Replace `BoscaliSummer.dll` with the release download. Players joining the same multiplayer lobby should all use **0.2.17.3c**. Some wing radio and Tassara prologue lines still play as text only.

## 0.2.17.3b — Relief map and console bugfix

- The relief chart uses more of the aerial imagery’s color detail on all six maps. At 720p and 1080p the terrain can fill the folded viewport at native resolution.
- Known airports have runway symbols at their actual map locations. The Airbases switch controls them in flight.
- Tactical, Logistics and OPS views have their own layers. Unit silhouettes stay legible at overview zoom, and marks along the front identify the side that holds each bank.
- Ground units can claim neighboring land and lose it as forces move. Ownership respects disconnected islands, and occupied and contested ground is easier to see.
- Selecting a page on the folded sidebar keeps the map expanded. Unfold the console to open the selected page.

Replace `BoscaliSummer.dll` with the release download. Players joining the same multiplayer lobby should all use **0.2.17.3b**. Some wing radio and Tassara prologue lines still play as text only.

## 0.2.17.3 — Consolidation and Reorganization Update 3/4

> **Part three of four.** The strategic war, support operations, aircraft models and the entire UI have been rebuilt underneath — and everything still ships in a single `BoscaliSummer.dll` with no Blueprinter required. Saves and settings carry over.
> Still an alpha: expect rough edges. Multiplayer is experimental; every player needs the same mod version.

### ⚔️ Rebuilt strategic war & STR command

- **Unified continuous front line:** territory, supply lines, regiments, trenches, doctrines, morale, contracts and world events now run on one shared theater simulation.
- **General Seat & War Orders** on the rebuilt **STR** MFD and in-flight **C** radial: issue *Hold* / *Attack* / *Fall Back* postures, plan offensives with live odds and buildup ETAs, reassign regiments between fronts, and tune *Careful* / *Balanced* / *Rush* aggressiveness.
- **Supply & interdiction:** capturing factories cuts enemy supply, and interdicting convoys along feeding links stalls enemy offensive buildups.

### 🎯 Rebuilt OPS support (12 site-grounded actions)

Four support families tied directly to live map sites — destroying a site takes its capability offline:

- **FIRES** (*Artillery*): **BARRAGE**, **PRECISION**, **SMOKE/EMP**
- **SPACE** (*Satellites & Launch Pads*): **RECON PASS**, **GMTI TRACK**, **ASAT LAUNCH**
- **CYBER** (*EW Trucks & Data Centers*): **JAM RADAR**, **AD NET DOWN**, **BLACKOUT**
- **SOF** (*SOF Camps*): **SOF LASE**, **SABOTAGE**, **WATCH POST**
- Rebuilt **OPS** MFD and radial pickers with range-filtered target choices, map halos, effect previews, and doctrine/weather cost scaling.

### ✈️ Aircraft & anomaly updates

- **XF-72 Nightjar:** lighter overhauled exterior and cockpit geometry, refreshed coating, fin, deck and screen art, damage/heat mechanisms, and orbital intercept wiring.
- **VS-4 Skylark:** rebuilt cockpit tub, HOTAS, seat and canopy.
- **KY-44 Groza:** role presets, improved auto-aiming and radial target cycling, welded mesh and LOD fixes, and canopy wipers.
- **Vanguard:** realistic 3D/PBR store and blueprint models and updated icons.
- **ASAT-79 Apogee** is back as a Vanguard store on ARM1 stations, with its own two-stage model: zoom-climb above 8.5 km, faster than Mach 1, 20–75° nose-up, and fire. The booster and the clamshell shroud drop away, and at 30 km the kill vehicle destroys the hostile satellite. Fired outside that envelope it self-destructs.
- **Gigafly anomaly:** hangar toggle under **MISC > SPOOKTOBER**, AK turret, and native URP/Lit visuals.
- **SA-74N effects overhaul:** a much brighter flash that whites the screen out for half a second and glares again at the thermal peak about nine seconds in (the **Reduced Flashes** setting still tames it). The fireball burns white-hot with an orange rim through the peak, then cools. The mushroom is sized to the open record (about 68 km tall and 100 km across, with a cap 26 km thick on a flared, twisting stem), climbs on the textbook timetable (26 km at one minute, 57 km at four), and its lobes grow with the cloud while the head shades its own stem. The game's own nuclear thump and rumble now sit under the blast sound, and the game's own lens flare fires with the flash.

### 🖥️ Rebuilt UI & smoother frames

- Overhauled **STR**, **OPS**, **WMC**, Cockpit, Radio and Weather panels with isolated map/HUD canvases, pooled map overlays, dirty-gated weather/HUD views, and zero-allocation text updates.
- Repaired chatter strip font metric scaling, guarded map relief markers, and removed obsolete scope renderers and dead UI chrome.
- Audio culling, eliminated per-frame scene scans, improved cloud performance, upgraded instanced urban warzone combat, gun aim assist options, and **NoAtmoFX 1.4** & **SNV** interop.

### 📦 Single-file install & no Blueprinter

- Everything — maps, aircraft, sounds, art, and the Skylark, Vanguard and container-ship content pack — is packed into one self-contained `BoscaliSummer.dll` (about 920 MB) and read directly in place with zero extraction to disk.
- **Blueprinter is no longer required** — the mod loads its own content pack directly at startup.

### 🌐 Multiplayer & under the hood

- Versioned game-version tag (`_boscalisummer-v0.2.17.3`) so lobbies only match players on the exact same mod version.
- Host asset-pack verification, hardened war/OPS sync, host battlefield overrides, late-join snapshots, and per-sender throttling.
- Consolidated 42 legacy micro-modules into 10 standardized feature modules with centralized reflection and clean teardown.

### 📦 Install

1. Download `BoscaliSummer.dll` and put it in `Nuclear Option/BepInEx/plugins/BoscaliSummer/`, replacing the old one. All maps, aircraft, sounds, art and custom content are inside it.
2. Updating from a zip or `.bsa` test install? Delete the old `assets` or `Maps` folder if present.

Requires **BepInEx 5.4.23+**. Blueprinter is no longer needed (it can stay installed for other mods). Back up saves and settings before updating.

## 0.2.17.2 — Consolidation and Reorganization Update 2/4

> **Part two of four.** The mod's assets leave the DLL and the mod stops depending on Blueprinter. Saves and settings carry over.
> Still an alpha: expect rough edges. Multiplayer is experimental; every player needs the same mod version.

### 📦 Asset packs

- **The mod's assets left the DLL.** `BoscaliSummer.dll` shrinks from about 830 MB to about 7 MB; maps, aircraft, sounds and art ship beside it as 25 asset packs (`assets/*.bsa`, about 957 MB)
- **Blueprinter is no longer needed.** The mod loads its own content pack — Skylark, VANGUARD, HALO jumps, the container ship — so all of it is there on every install
- **Faster start.** In a development sandbox the content pack was ready in about 0.6 s; the same content took 7 to 24 s to load through Blueprinter in earlier sandbox runs. Your times will differ
- Caches that older versions extracted to disk are removed on first start

### 🌐 Multiplayer

- The game version now ends in `_boscalisummer-v<version>`, so lobbies only match players on the same Boscali Summer version; vanilla lobbies are not listed
- A host turns away a client whose asset packs differ from its own

### ⚠️ Known differences without Blueprinter

- Blueprinter's game-wide weapon-station ordering no longer comes with this mod. With Blueprinter installed for other mods it still applies

### 📦 Install

1. Delete the old single-file `BoscaliSummer.dll` (it still carries the old content pack), or the whole `Nuclear Option/BepInEx/plugins/BoscaliSummer/` folder.
2. Extract the release zip into a new folder `Nuclear Option/BepInEx/plugins/BoscaliSummer/` (a mod manager does this for you). It gives `BoscaliSummer.dll` and `assets/*.bsa`; the DLL alone is not a complete install.

Requires **BepInEx 5.4.23+**. Blueprinter can stay installed for other mods. Back up saves and settings before updating.

## 0.2.17.1 — Consolidation and Reorganization Update 1/4

> **Part one of four.** Everything finished since *Territorial Expansion*, gathered into one build, with the mod's
> source reorganized underneath. Saves and settings carry over.
> Still an alpha: expect rough edges. Multiplayer is experimental; every player needs the same mod version.

### 🎬 The Tassara Job, retold

- **A longer, story-driven mission.** You start alone on a dawn counterinsurgency patrol for Meridian, a nearly broke contractor flying CI-22 Crickets, four months into an underpaid oil-field contract. Stop militia trucks at a pump station, investigate a contact the ground radar only half sees, shadow an unlogged cargo flight until your wing scrambles to join you, then fly the Ibis over the range to hold the wreck for the armoured column and bring the first crates home. Every line is new, written as radio calls, with the same cast.
- **Voice work in progress:** 66 of the 137 new lines are recorded so far; the rest are still being recorded.
- **New intro and outro films** as inked panels: SENTRY opens, LEDGER closes.
- **Peacemaker or Profiteer** replace Paragon and Renegade as the two kinds of radio reply.
- **Luck.** In story missions three missiles that had you miss at the last moment. The fourth does not. Scripts opt in with `luck 3`.

### 📻 Radio chatter, remade

- New voice packs, and every radio channel gets its own filtered voice with key-up clicks, squelch and hiss
- A radio channels page on the radio panel
- Chatter plays over the music instead of ducking it

### 🌦️ Weather

- The weather field moves: fronts drift across the map while you fly
- Faster frames in cloud, smoother rain curtains, and real snow

### 🛰️ SPACE

- The SPACE front moves to its own tab in OPS and to an overlay on the map, with a clearer orbital picture
- Each satellite card has an **[AIM]** button that arms one right-click on the map, then hands the map back to the Command menu and wing orders

### ✈️ KY-44 Groza

- **Skywell keel pod** with an aft launch ramp, and crew seats for the Tarantula
- Engines cook off, debris burns down, and the wreck goes out loudly
- A shot-down Groza explodes on impact

### 🛩️ Skylark

- Hold **Flight Assist** (or pick *Auto Hover* on the game's wheel) to switch DRONE/PLANE, no custom menu needed
- Calmer, steadier DRONE flying: gentler yaw, clean stops, soft touchdowns and slow taxiing on the fans
- No sink when switching to PLANE; asking for DRONE at speed arms it until you slow below 180 km/h
- The HUD glass is gone for a helmet-mounted display, and the panel frames are rebuilt with rounded, bevelled edges
- Clearer battery calls (real percentage, empty battery) and a HOLD/ARM readout on the flight strip

### 💥 Building damage, rebuilt

- Hits blow a dark breach into the wall with a soot streak, flying debris, a dust jet and a hot glow
- Buildings that keep taking hits start smoking, then burn, then shed debris from the roof before they go
- A destroyed building shudders, leans and pancakes into a rolling dust cloud, with a delayed boom you hear at the speed of sound
- Ruins smoke black, then grey, then fade over twenty minutes, and stay readable from several kilometres away
- Strafing leaves lines of pock marks and concrete dust
- Buildings destroyed before you joined now show their rubble, without replaying the collapse
- Much cheaper: no more mesh carving on hits, and every effect comes from pooled particles and decals
- The host no longer knocks down a building's supports when the one above collapses

### 🗺️ Maps

- Every airstrip on the mod's maps gets a whole airbase from the base game, with lights, markings and service areas facing the right way
- Story vignettes on all four maps, with five new story pieces: a frigate, an aircraft wreck, a trench line, a relief camp and a stilt house
- Command charts and intel match the regenerated maps
- Distant scenery stays visible longer, and only foliage casts the cheap shadows

### ⚡ Faster and lighter

- Mod bundles load straight from disk, using less memory
- The texture streaming budget is tuned to fit the larger maps

### 🔧 Fixes

- The NL-98 spawns at its silo again
- Forest card trees lose the white rim around their edges

### 🧰 Under the hood

- The mod's source is reorganized by feature, and the source art and authoring tools moved out of the player repository, so the download stays small

### 📦 Install

1. Download `BoscaliSummer.dll` and put it in `Nuclear Option/BepInEx/plugins/BoscaliSummer/`, replacing the old one. The maps are inside it.
2. Updating from a zip install? The old `Maps` folder can be deleted.

Requires **BepInEx 5.4.23+**. **Blueprinter** unlocks the bundled custom content. Back up saves and settings before updating.

## 0.2.16 — Territorial Expansion

> **The complete Territorial Expansion.** Everything from parts 1/2 and 2/3, finished and polished, now a single
> `BoscaliSummer.dll` with the four maps inside.
> Still an alpha: expect rough edges. Multiplayer is experimental; every player needs the same mod version.

### 🗺️ Four finished theatres

**Marisol Islands · Ashkara · Hvitsund · Tassara**, rebaked from the ground up.

- Reshaped terrain on a 163.84 km grid, framed by a horizon backdrop
- Every plant drawn by the game's own tree renderer
- **64 new scenery kinds**: harbours, oil works, polar stations, desert and Mediterranean towns, wild nature
- GPU-instanced scenery, so dense towns stay smooth
- The battlefield grid scales with the map; game-mode arenas and routes follow each map's own mission

### ✈️ KY-44 Groza, rebuilt

A long-body flying carrier, inside and out.

- Remade flight deck, crew room, side gallery and a six-seat crew deck
- Wing bays and a drone bay; fighters recover into the moving bay
- Live pilot instruments and exterior lamps
- Flaps, plating, cooling and the reactor take damage separately, synced in multiplayer
- A tougher hull and an armoured forward body
- Heavier, steadier handling: gentler banks and rolls, and climbs that trade away speed
- Hitting the ground or ditching hard now destroys it

### 🛩️ Skylark

- Sharper 4096 skins with clean seams and flush rivets
- A reworked cockpit and its own flight mode

### 🎯 In the cockpit

- **HUD and drones:** a new airframe and camera layout, a live drone feed view and drone guns
- **Night vision:** a modern phosphor look
- **Aces:** an ace-hunt HUD and an improved squad manager
- **OPS:** rebuilt around orbital passes and mission intel

### ⚡ Faster and lighter

- The mod's art loads from asset bundles with compressed textures
- Hundreds of runtime optimisations: less reflection, fewer per-frame allocations
- A leaner player build

### 🔧 Fixes

- Aircraft spawn on the ground in every hangar and revetment on the mod's maps
- Every airfield shows its name, and game-mode objectives, bases and garrisons line up with the rebuilt maps
- The STR page opens cleanly before a nation view exists
- The `[Radio] Volume` setting keeps your value between starts
- Headings stay exact when wrapped

### 📦 Install

1. Download `BoscaliSummer.dll` and put it in `Nuclear Option/BepInEx/plugins/BoscaliSummer/`. The maps are inside it.
2. Updating from a zip install? Replace the DLL; the old `Maps` folder can be deleted.

The first start after installing or updating takes a few extra seconds while BepInEx scans the larger DLL.

Requires **BepInEx 5.4.23+**. **Blueprinter** unlocks the bundled custom content. Back up saves and settings before updating.

## 0.2.15 — Territorial Expansion 2/3

The second part of the Territorial Expansion update. Still an alpha: expect rough edges. Multiplayer remains
experimental; all players should use the same mod version.

- **New campaign start, The Tassara Job:** flown for Meridian Freight & Aviation Services under the boss LEDGER,
  with prerendered intro and outro films. Your radio replies are now yours to choose, Paragon or Renegade, and the
  firm remembers. It has objectives, scripted ambushes and a prerendered helicopter cut-in.
- **Removed:** chapter 1, Twelve Miles Out, with its recordings and films.
- **Oil rigs and sea fortresses rebuilt for damage:** each platform is now dozens of independent hit points
  (gun tubs, deck bays, legs, derrick sections, radar, pontoons) instead of sixteen large chunks. Breaks propagate
  down the platform's real support chain; sections shed debris, darken and sag, and the hulk lists and sinks over
  four minutes instead of vanishing.
- **Realistic platform explosions:** fireballs scale to the section that broke, and a total kill ends in a short
  rolling series of blasts instead of one sky-blackening storm.
- **Lived-in maps:** about eighty new scenery shapes (houses, shops, barns, warehouses, industry, stations,
  checkpoints, camps, fuel points, markets, piers, fences, wrecks, billboards and clutter) with detail and decal
  surfaces, plus rock outcrops, icebergs and ice floes. Airfields use the game's own assets, the ground takes truer,
  vanilla-toned colours, and the terrain draws in a seventh of the draw calls. Tassara gains the Grand Erg and
  airfields the AI can land on; the four maps are rebaked.
- **SA-74N aftermath:** storm lightning goes silent once the bomb lands, the whole map is scorched within a minute,
  and a map-scale firestorm sends up dense smoke, a high soot deck and embers. The blast sound is remade.
- **Boot-log noise, explained:** the README's troubleshooting section names the warnings a healthy install still shows.

**Install:** extract `BoscaliSummer-0.2.15.zip` into the Nuclear Option game folder, or install `BoscaliSummer.dll`
with your mod manager. Requires BepInEx 5.4.23+; Blueprinter enables the bundled custom content.
Back up saves and configuration before updating.

## 0.2.15 — Territorial Expansion 1/2

**Early version, still rough.** This is the first half of the Territorial Expansion update, out early so you can
fly the new maps now. Expect missing polish, visual glitches and bugs; part 2 finishes the job. Multiplayer remains
experimental; all players should use the same mod version.

- **Four new maps.** The mod now brings its own theatres next to Heartland and Ignus Archipelago:
  the **Marisol Islands** (scattered island groups), **Ashkara** (a desert island around the ruin of the Helios Array),
  **Hvitsund** (fjords, glacier ice and Polaris Station) and **Tassara** (open desert).
- **Lived-in ground:** towns, roads, rivers, bridges, airstrips and landmarks such as a castle, an oil platform and
  an abandoned concrete plant, all dressed in the game's own terrain, grass and forest.
- **Game modes everywhere:** WarBox, Naval War, King of the Hill and Slippery Slope run on the new maps, from one
  picker tab. Fuzzball and Heavyweight move to Tassara.
- **Climate per map:** each map has its own temperature, haze and snow, and the weather leans toward it.
- **SA-74N remade:** a 74-megaton burst with a double-pulse flash, a mushroom that stands for 25 minutes, fallout,
  ash and a dark, contaminated map for the rest of the mission.
- **Visor:** the TAC BOARD is now one bar (WPN, CM, SYS, INFO) with a refit HUD and a new colour scheme.
- **World and fixes:** forest fires leave glowing embers and cost less, Twelve Miles Out opens with a prerendered
  intro film, and a round of stability fixes.
- **Multiplayer:** a client whose build of the hosted map differs is turned away with a reason.

**Install:** extract `BoscaliSummer-0.2.15.zip` into the Nuclear Option game folder, or install `BoscaliSummer.dll`
with your mod manager. Requires BepInEx 5.4.23+; Blueprinter enables the bundled custom content.
Back up saves and configuration before updating.

[Source for this release](https://github.com/GrabowMar/Boscali-Summer/tree/v0.2.15-alpha), including adapted weather shader source and build helpers. Third-party licence notices are in the ZIP and embedded in the DLL.

## 0.2.14 — Helltaker Update

**Public alpha for players.** Hell's Army is single-player only. Multiplayer remains experimental;
all players should use the same mod version.

- **Hell's Army has a home.** Summon the invasion from **MISC > SPOOKTOBER**, fight its ground and air waves,
  then dive through the ground rift into Hell. Destroy three guarded rift anchors to close the invasion.
  Retreat and return without losing anchor progress.
- **Corruption and occupation:** Hell can capture airbases and spread branching volcanic corruption.
  Closing the rift restores occupied ownership and clears Hell's forces. Buildings destroyed by corruption stay destroyed.
  The larger arena sits beyond the ordinary battlefield; entering and leaving levels the aircraft for flight.
- **Spooktober dossiers:** classified case files introduce each encounter, with separate summon, banish and defeat records.
- **Three new missions:** WarBox is a combined-arms sandbox, Fuzzball is airborne team combat, and Heavyweight pits cargo
  delivery against interception. Find them in the **Boscali Summer Gamemodes** mission group.
- **VS-4 Skylark:** a new VTOL scout and precision attacker, using native aircraft controls and damage systems.
- **Consoles and command:** revised mission dashboard, map controls, relief maps and console navigation; national
  production, policies and focus choices join the command desk.
- **Visor and cockpit:** revised TAC BOARD layout, target-camera card, fuel/throttle arcs, boot sequence and damage
  reactions. AR missile lines and landing/objective beacons remain available; retired flight-path and SAM-cage
  overlays stay off. The COMBAT ALERTS switch lives in the C menu's AR OVERLAYS.
- **World and fixes:** refined sky, clouds, water, terrain and night vision; carrier wingman, satellite launch,
  airborne assault and UI fixes.
- **Player packaging:** developer tools remain excluded. Cinematic colour grading, light streaks, sky dithering and
  optional SMAA are included. Upstream AgX LUTs are excluded from player builds pending redistribution permission.
  Third-party licence notices accompany the ZIP and are embedded in the standalone DLL.

**Install:** extract `BoscaliSummer-0.2.14.zip` into the Nuclear Option game folder, or install `BoscaliSummer.dll`
with your mod manager. Requires BepInEx 5.4.23+; Blueprinter enables the bundled custom content.
Back up saves and configuration before updating.

## 0.2.13 — update

- **SET > PANELS > CONSOLE**: new options for every console: GRID, STANDING ORDERS,
  FOOTER CLOCK and HOVER HELP. The finish preview box is gone from the PANELS page.
- **Screen finishes remade** (SET > PANELS > SCREEN FINISH): one new full-display shader, smooth terms only, no smudges,
  dust, glare spot or grain. CLEAR puts nothing over the display; GLASS is coated cover glass (sky light at the top, a
  faint canopy reflection, a bright rim, a gentle bezel shadow); CRT is a phosphor tube (fine scanlines on real screen
  pixels, rounded dark corners, a slow refresh band). CRT's scan texture now actually draws. Jamming and hits break the
  picture up in grey dropouts instead of cyan and magenta blocks. Saved finishes from before show as CUSTOM: pick
  GLASS (or CLEAR / CRT) once to use the new look.
- **AR approach tunnel** (SET > COCKPIT > COCKPIT VISUALS): on final, the helmet draws green frames on the 3 degree
  glide path down to the runway ahead. They are world-locked but drawn on the helmet layer, so the instrument panel never
  hides them on a nose-high approach. Uses the AIRFIELD LIGHTS runways.
- **Blast light in the cockpit**: a nearby explosion throws an orange flash into the pit from its side, and the visor's
  auto-dimming glass snaps dark for a moment.
- **Master caution glow**: while a missile is inbound, the warning lamps wash the cockpit red, pulsing twice a second.
  It reuses the blast-flash light (one light, off the rest of the time).
- **Gliding tab rail**: the select rail under console tabs slides to the new tab instead of jumping (off under reduced motion).

- **SET > COMPAT and a Compatibility module** for players who also run NoAtmoFX or Kelly's Client Effects. Rows unlock
  when the other mod is installed:
  - **NoAtmoFX**: its volumetric clouds take the sky, and Boscali's clouds, sun shafts, lightning and thunder stand down
    while its clouds are on. Its clouds follow Boscali's weather where you fly. RAIN picks who draws rain and canopy rain.
  - **Kelly's Client Effects**: OVERLAPS picks who draws contrails, dust wake, bullet cracks, airfield lights and the
    missile boom. The other side's copy is switched off. Its core, weather and cockpit parts already step aside for Boscali.
  - **Key clashes**: NoAtmoFX's F10 cloud toggle no longer fires with TGT PRESET 3, and its F8 test blast no longer fires
    with the camera mark. They move to Ctrl+F10 and Alt+F8. Boscali's keys ignore Ctrl and Alt chords, so Kelly's Ctrl+F8
    panel no longer marks the camera.
- **Airfield lights** (SET > WORLD > WORLD FX): at night, runway and blue taxiway edges, and a threshold bar that is
  green at the end you land on and red at the far one. The end you approach also gets an approach bar with a running
  flasher and a four-box PAPI glide-path guide (two white, two red on a 3 degree path). The tower carries a
  white-white-green beacon.
- **City lights**: lit windows and sodium street lamps on every town, fading in at dusk. A destroyed building goes dark.
- **Vapour**: in humid air, a vapour cone blooms round an aircraft near Mach 1, and the wingtips trail white vapour in
  hard turns (above about 3 G).
- **Missile boom**: a supersonic missile passing close by cracks as its shock cone sweeps over you.
- **Canopy frost** (SET > COCKPIT > COCKPIT VISUALS): cloud or precipitation below freezing rimes the canopy from the
  frame inward. It melts in warmer air.
- **No more "bay intentionally left blank"**: the equipment-bay cover that filled every short MFD page (big console
  stencil, data plate, barcode) is gone. The room a page leaves now shows the console ground: matte anti-glare terminal glass (a
  generated high-resolution texture, tinted by each colour scheme) and a faint graticule that keeps below the page's content.
- **Footer help strip**: hovering a control now shows a TIP tag, the control's name and its help; idle, the status line is
  followed by the page's standing orders (SOP), one at a time, turning over every 8 s with pips showing which one. The
  strip runs on its own canvas, so the clock and hover help no longer redraw the whole console.
- **Tactical frames**: buttons, tabs, cards and gauges carry reticle corners (visible at rest, bright on hover) and a
  short slash inside each cut corner; the hover tip lights an info-tinted band with a rail and corner marks.
- **Button fixes**: a button's selected/primary rail no longer pokes out past its cut corner, and a button can no
  longer lose its whole frame when the UI effect shader is unusable (it falls back to the plain UI material).
- **MFD rail keys**: the selected key's highlight is now a slim strip inside the key (it used to run past the key's cut
  corner and look taller than the key), and it shows at half strength on hover.
- **Map clicks keep your targets** ([#34](https://github.com/GrabowMar/Boscali-Summer/issues/34)): a left click on
  empty ground on the expanded map no longer clears the selection and the target list. The CLEAR button on the
  selection deck and the C-menu's CLEAR ALL TARGETS still empty it.
- **Formation rows stay put** ([#33](https://github.com/GrabowMar/Boscali-Summer/issues/33)): the MEMBERS rows on the
  WMC Formation page no longer jump to the top of the page, under the tabs.
- **Upright wing labels on the minimap** ([#32](https://github.com/GrabowMar/Boscali-Summer/issues/32)): the
  wingman labels no longer turn with the heading-up minimap; they read level above the marker.
- **OPS fronts start empty**: every faction begins a mission with no OPS infrastructure or assets. Each front gets a
  500-fund seed (host setting `Support > FrontSeed`) and holds up to 1000.
- **Build the ladder**: SPACE builds a LAUNCH PAD at a held airbase or carrier, then launches a SATELLITE by kind; CYBER
  builds a DATA CENTER at a held land airbase, then deploys an EW TRUCK within 20 km of it; SOF builds a CAMP on own
  ground, then trains TEAMS (two per camp), and a FOB can be raised on a held building.
- **Placed by the host**: builds queue on the front window and the host finds them legal ground. Infrastructure takes
  2 minutes, assets 90 seconds, and each front builds one thing at a time.
- **Quartermaster**: a front nobody has touched for 3 minutes builds its next step on its own, and AI factions climb
  their own ladders, so the enemy grows its OPS kit through the mission as well.

## 0.2.12 — update

- **Centre combat alerts**: urgent warnings now show where the pilot is looking, not only in the TAC BOARD corner.
  - **WARNING banner** at the top centre: MISSILE, PULL UP, FIRE, ENGINE OUT (red) and LOCKED, BINGO FUEL (amber), with a
    detail line that says what to do ("2 INBOUND · ARH · 4.2KM · 6S · BEAM + CHAFF", "T9K41 BOLTSTRIKE · 18KM",
    "RTB · K92 HIGHWAY STRIP · 22KM"). A warning stays up for as long as its cause does; a caution shows for four seconds
    and then leaves it to the board's lamps. The banner never flashes faster than 3 Hz.
  - **Threat ring**: double chevrons on an ellipse round the reticle point at every missile inbound, labelled with its
    number and seconds to impact. A radar locking you gets an amber diamond. It works in the cockpit and the outside
    view, and missiles already on screen inside the ring are left to the game's own marker.
  - **Shot callouts** under the reticle: HIT, DESTROYED (with the unit's name, and a count for kills in a row),
    MISSED and DECOYED, from the shot tracker and the game's kill credit.
  - **Said once**: while the banner is on, the game's own "Missile [ARH] 4.9km" list above the map and the TAC BOARD
    ticker's MISSILE INBOUND / LOCK lines are left out (the THREAT page, lamps and SPIKE lines stay).
  - **Visual cues**: every alert and call carries an icon from the mod's icon set beside its word (missile, terrain,
    fire, engine, lock, runway; target, burst, ring, broken link). A timed alert burns a fuse along the banner's foot
    (10 s to impact or to the ground), and a red glow rises on the screen edge a missile comes from as it closes.
  - PULL UP outranks MISSILE, and a second warning up at the same time leads the detail line ("+FIRE · ..."), so no
    warning is ever off the centre. With REDUCED MOTION on (Avionics) nothing blinks, marches, pops or types on.
  - One switch, `TacBoard > CentreAlerts` (on by default; also on SET > TAC BOARD PARTS); it works with the board
    switched off too.
- **One background**: the board, the left column (event log, comms, cues), the TAC MAP (the game's grey plate is gone),
  the wing strip and the centre alerts all stand on the same soft backdrop, set by one option: SHADE, now called
  BACKGROUNDS on the SET page (0 % draws none anywhere).
- **Fewer HUD settings**: `Opacity`, `OffsetX`, `OffsetY` and `ThreatHoldSeconds` are gone (the board sits in the
  corner at full ink; the radar-warning page keeps a contact 6 s), and so are their SET rows.
- **Ace warning remade**: the ace hunt shares the top-centre lane with the banner: three fixed rows on the reticle's
  axis, one look (the HUD's own font and colours, the same brackets, chevrons and timing), so nothing ever moves over
  anything else. A hunt opens with a short card ("ENEMY ACE", the tier, portrait, callsign typed on, wing and abilities),
  then a one-line strip ("ACE HUNT · FLINT  3/3 UP") for the rest of the hunt. The ace's own aircraft gets a marker: a
  diamond with its callsign and range, or a chevron at the screen edge pointing the way (host and solo; clients have no
  position for the ace).

## 0.2.11 — stabilisation

Feature freeze: this round fixes, trims and tests what exists, and adds nothing new.

- **WMC on Nuclear Option 0.34.2** ([#30](https://github.com/GrabowMar/Boscali-Summer/issues/30)): 0.34.3 renamed the map
  icon's colour method, and on 0.34.2 the missing name stopped the whole Wing module from loading. The patch now takes
  whichever method the running game has.
- **NOMM no longer loses the mod**: the radio library and event pictures live in `BepInEx/config/BoscaliSummer` (moved
  over once from `plugins` on first start), so the mod never creates anything inside `BepInEx/plugins`. A `Music` /
  `Events` folder re-created there while the game ran became a second "BoscaliSummer" entry for NOMM, which then
  deleted the real install. The release zip no longer ships a `Music` folder.
- **Interaction menu key**: rebind it (and the chaff key) under CONTROLS on the mission prompt or SET > THIS PILOT >
  COCKPIT > KEYS: click, press a key, Esc keeps, Backspace clears. A note warns when the key is also one of the game's
  own controls (for example a camera switch on C), because a press then does both.
- **Fixes from the logs**: fuel-depot smoke no longer logs a Unity error each time it removes a light; an OPS command
  is no longer sent to the host before the host's own player exists; tail paint no longer reads a texture from
  materials that don't have one; missions with no objectives no longer flood the log with "Mission Runner was null".
- **Cleanup**: about 6,900 lines of dead, duplicated and over-built code removed with no feature removed (the comms
  client drops the remains of the retired polls, games and stickers; the TAC BOARD drops its unused page whitelist).
  Both builds compile with no warnings.
- **Licence**: the mod's own code is MIT again. Bundled third-party parts keep their licences (see the README).
- **Contributing**: new CONTRIBUTING.md, and a README rewritten around stabilisation, troubleshooting and a FAQ.

## 0.2.10 — update

- **Render scale** ([#31](https://github.com/GrabowMar/Boscali-Summer/issues/31)): `Performance > RenderScale`
  (50–100 %, default 80 %) sets the share RENDER SCALE renders at, and a change applies at once.
- **REMORA** ([#28](https://github.com/GrabowMar/Boscali-Summer/issues/28)): a fired round keeps its claim on the
  missile until the missile dies, so a drone returning to escort no longer frees that missile for the next drone.

- **Combat adjustments** (new module, on by default; every rule has its own switch on SET SERVER, same rules for
  both sides): radars and aircraft still share what they see at once, but ground and ship lookouts report distant
  contacts only now and then; a contact nobody is reporting drifts on the map and in the AI's picture, then leaves
  it (aircraft after 1 minute, ground and ships after 3); about 8 % of guided missiles fail on their own and flares,
  chaff and jamming are 1.5× as strong; armoured vehicles pop smoke at laser, TV and IR guided weapons; ships fire
  decoy salvos at incoming missiles; ground radars switch off when an anti-radiation missile comes for them. With
  another combat overhaul installed, the sharing, drift and missile rules leave the job to it.
- **OPS, simpler**: click a perk on the PERKS tab to arm it (the strip then offers FIRE; a map right-click still fires
  at once). The quick-slot buttons are gone from the page (their hotkeys still work).
- **OPS front windows**: the rail keeps the three postures and drops the funding-split nudges and the focus pin;
  each programme has one CHIP IN button (up to 25 AP, never more than it still needs).
- **SHADOW**: a mission button sends the order straight away when the team and target are ready; otherwise it
  drafts the mission and the form names what is missing.
- **OPS maps first**: the front window is wider and every extra pixel goes to the room, so the ORBIT, NETWORK and SHADOW
  maps are larger. The logs are gone (radio log, station log, session log, signal log, standing orders, the event line
  on the FRONTS cards), and the SHADOW map no longer carries the held/footprint/key notes; only the QRF note stays.
- **Satellite camera**: ENLARGE gives the camera the whole room, with MARK and TRANSMIT in its toolbar (click a bracket
  to pick a track). SHRINK or Esc docks it again.
- **OPS guidance**: each room's footer now says how to use it, in the order of the clicks. An empty track file or
  target list says why and what to do next (an SOF front with no camp points at the CAMP programme). The perk list on
  the rail is easier to read.
- **TASKED**: click a posted package to arm it, then FIRE (the same two steps as a perk).
- **Less noise**: the FRONTS cards drop the funding share and the lock detail; the NETWORK room drops the invented
  numbers (open ports, IP addresses, round-trip times and the hex dump) so everything shown is real game state.
- **OPS feedback**: every programme says what it does (READINESS names the perks it unlocks); hovering a
  posture tells you what it does before you pick it; a sent command shows SENDING … WAITING FOR THE HOST in the
  footer until the answer comes back.
- **OPS side column, streamlined**: superiority reads as one figure (+34 AHEAD) instead of a five-word scale;
  the strategy lock moved into its header; queued programmes are no longer listed twice; the active programme
  lost its repeated numbers line; the perks list says where perks are used (OPS page or C menu).
- **OPS milestones in the cockpit**: when a front programme finishes, fails or an asset is lost, the cockpit line
  says so once with a chime; READINESS UP names the perks it just unlocked. Hovering the superiority bar says what
  raises it on that front and what being ahead gives you.

## 0.2.9 — update

- **World effects**: contrails form behind aircraft at altitude, low passes over land kick up a dust wake, a fast
  close pass gives a sharp crack, the canopy muffles outside sound, and parked AI aircraft sit quiet.
- **Cockpit sound**: new softer RWR tones and missile alarm; switch clicks and the RPM and vortex-ring cues are gentler.
- **Night**: nights are darker and bluer, scaled by the moon (a full moon still lights the ground). The cockpit has
  night lighting. Night vision goggles now cover the eyes as they flip down, open from the middle while the tube
  warms, and show a few scintillating specks.
- **VANGUARD new stores**: SRB-2 TORCH (strap-on booster), HEL-60 SUNSPEAR (pylon laser), PCU-9 STORMCELL (capacitor
  pod), ASQ-X WATCHTOWER (recon pod) and XQ-90 MANTA (a large two-slot wing drone). AI aircraft do not pick them in
  random loadouts.
- **VANGUARD drones**: SEND WHERE I LOOK and SEND TO TARGET; orders stay with each drone, and a right-click on the
  feed sends the drone there.
- **STR map**: front lines draw as striped bands with teeth, offensives show as arrows, and you can draw your own
  offensive.
- **Rod impact**: no more black cloud hanging over the crater; the crater gets soot marks and a new impact sound.
- **Performance**: building damage culls far debris and pools pieces; clouds blend their detail levels between 27
  and 45 km and no longer flicker on the horizon.

## 0.2.8 — update

- **Target-selection smearing after mission restart** ([#22](https://github.com/GrabowMar/Boscali-Summer/issues/22)):
  integrated [qweaeqew's Feed Stack Fix](https://github.com/qweaeqew/Boscali-Summer-Feed-Stack-Fix).
  Missile and drone cameras now leave valid post-processing stacks for URP to reuse, with a recovery
  guard for disposed cached stacks, so the next target camera no longer breaks. Thanks to qweaeqew for
  the fix. The separate fix plugin is no longer needed; remove it when updating.
- **VANGUARD economy**: shooting down a VANGUARD decoy or drone now pays like a vanilla missile kill. MALD-J used to
  pay about three fighter kills. Reusable drones that kill several targets a sortie now cost about what that many
  vanilla missiles would: REMORA 2.4 M, SPECTRE 2.8 M, SENTINEL 2.0 M, HAMILCAR 2.0 M, KESTREL 1.2 M, ORCA 1.8 M,
  MALD-J 0.8 M, MALD-X 0.4 M, AEGIS dart 0.2 M, ALE-X 0.1 M. LANCE slugs cost 0.08 M and SPECTRE shells are at the
  vanilla 30 mm price.
- **MISC screen**: a new last key on the map's button rail, with its own DEV ACCESS page. It carries a plain warning:
  the tools behind it are cheating if you use them outside testing. ACCEPT unlocks them until the game closes
  (nothing is saved, so it asks again next launch); DENY keeps them locked. Once unlocked it shows **ARES**, a host-only
  game-master console (spawn aircraft, ground units, ships, buildings or whole kits for any side with map clicks; act on
  selected units; strikes, weather, the clock and free OPS casts; fire and levelling; god mode, infinite fuel and ammo and
  more), and **DEBUG** (logging and developer tools). The rail keeps its SITUATION / TASKING / COMMS / SYSTEM / AUX labels
  with the extra key, runs to the bottom of the screen with MISC pinned there, and UAV reads DRONE LINK under TASKING.
- **SET maintenance**: THIS PILOT → PERF now offers confirmed CLEAR CACHE and FACTORY RESET actions.
  Cache clearing removes generated Boscali files and unused renderer stacks. Factory reset backs up the
  config and restores defaults while keeping progress and saved presets; restart the game afterwards.
  Factory reset is locked while connected to another host.
- **Trench generation** ([#26](https://github.com/GrabowMar/Boscali-Summer/issues/26)): ditches and wire now lie on
  the ground on slopes. They used to rise into tall fins and hang wire in the air wherever the hill was steeper than
  digging allows. Lines no longer jog sideways in square steps either: a position moves at most one depth band
  between neighbouring stations and breaks the line instead of jumping.
- **TAC BOARD SYSTEMS** ([#23](https://github.com/GrabowMar/Boscali-Summer/issues/23)): SET → COCKPIT → TAC BOARD
  PARTS has a SYSTEMS BLOCK switch. Its warnings still reach the lamps and notices when it is hidden.
- **Map industry markers** ([#24](https://github.com/GrabowMar/Boscali-Summer/issues/24)): SET → MAP has an
  INDUSTRY MARKS switch for the squares, diamonds and triangles on factories, depots and ammo dumps. It is the
  same switch as the MAP screen's INDUSTRY layer.
- **COM / UAV / EVN buttons** ([#25](https://github.com/GrabowMar/Boscali-Summer/issues/25)): on the classic map
  layout their labels use the stock buttons' size on one line, instead of large letters broken over two lines.

## 0.2.7 — update

- **Campaign, chapter 1 — Twelve Miles Out**: the old scripted missions are gone and a new campaign
  mission takes their place. A PMC convoy escort in the middle of the PALA coup, told through animated news screens,
  voiced radio traffic and mission hint cues. A new Pirates side joins the
  PMC, and the script can set factions at peace with each other.
- **VANGUARD drone steering**: TAKE CONTROL now holds the linked drone's course and height instead of
  chasing your nose. MATCH MY NOSE hands it your heading and height, TURN LEFT / RIGHT 45° steer it
  while hand-flown, and the UAV terminal lets you click a point to steer to and queue orders. The
  terminal window is solid again, and the missile and target cards in the UAV screen share its style.
  Needs everyone on the same version.
- **OPS rooms**: the map rooms use the game's own 10 km plate grid. Arming and picking is steadier: an
  arm lasts 30 seconds, a bounce no longer drops it, and one click makes one pick.
- **HUD**: the NAV DATA block (way home, target, fuel endurance, mission clock) is removed from the
  cockpit view and from the TAC BOARD and C menu switches, along with its setting.
- **Cleanup**: the build runs with zero warnings and 34 unused declarations are gone.

## 0.2.6.2 — hotfix

- **Screen smearing after a mission restart fixed** ([#22](https://github.com/GrabowMar/Boscali-Summer/issues/22)):
  after restarting a mission, selecting a target could freeze the picture into ghosted, overlapping
  frames. The missile and drone feed cameras now hand the game's post-processing back cleanly when a
  mission ends, so the target camera no longer trips over them.

## 0.2.6 — spooky update

- **OPS works both ways**: every OPS room now lets you see and answer what the enemy does to you.
  CYBER: when an enemy holds one of our radars, SAM nets, relays, uplinks or data centers, HQ calls it
  out, the NETWORK room shows it under INFOCON, and PURGE (4 CR) cuts every enemy hold 20 s later;
  the intruder sees PURGE INCOMING on that node and can burn it first, and each cut intrusion's trace
  jumps 25 %. SOF: enemy teams near our camps, airbases, uplinks or EW sites are spotted and called
  out, and SWEEP (4 CR) sends a QRF that hunts them for a minute (enough to pin a lone team; cover,
  push or exfil saves it). SPACE: every orbital rod and STARFALL barrage is now announced to its
  targets, an ASAT first puts a launcher on the pad for 60 s that the target side can see and kill
  to stop the strike, and a satellite that relocates after the launch (or any satellite while SPACE
  stands on DEFEND) dodges it. ZERO-DAY and a new forward base are announced too. The WATCH OFFICER
  and AI factions defend with the same tools, and AI factions now build ASATs.
  Needs everyone on the same version (protocol 42).

- **Something is on the air this season.** We are not saying more. Happy Spooktober.
- **A living sea**: the ocean now has real waves that follow the wind and build under storms:
  long swell on a calm day, choppy wave rows and whitecaps in a fresh breeze, steep grey seas,
  foam streaks and breaking crests in a gale, and surf along the shallows. The sea picks up the
  storm you are flying under, so it roughens as a squall line arrives and calms behind it, and
  drifting gust patches keep it from looking uniform. Sun glitter widens as the water roughens,
  cloud and aircraft shadows fall on the waves, and ships sit in calm water instead of being cut
  by crests. Jets passing low and fast over the water throw spray up behind them and leave a
  foaming wash. Both are client-local, under SET › SEA (OCEAN WAVES, SEA SPRAY); off restores the
  game's own water.

- **Trenches look and fight better**: full trench detail (fire bays, wire, roofs, saps) now
  shows wherever you are near the line, not only near its middle, so walking or flying along a
  long position no longer drops to the plain far ridge halfway down it. The earthwork takes the
  colour of the local ground, the fire-side wall is revetted with planks and posts, dry grass
  creeps over the outer slopes, the wire strands show from every angle, and distant trenches no
  longer shimmer. Positions now keep digging all session: when the front moves and old lines
  are lost, new ones are dug instead of the map going empty. Nests spread along the whole line
  instead of crowding one end, hot positions fill out to their full garrison, a line cut off by
  the front comes back to life if the front swings back over its surviving nests, destroyed
  sandbagged buildings stay destroyed, and players who take a long time to load still see
  existing trench lines. A new position no longer gets dug along most of an existing friendly
  one, a hit that kills no nest pauses digging for 20 seconds instead of a full minute (a lost
  nest still stops it for a minute), the end of a long front is no longer skipped, and a sap
  dug on steep ground no longer dips to sea level for other players.
- **VANGUARD drone link**: a UAV TERMINAL in the spirit of Arma's drone terminal lists every VANGUARD drone you have
  in the air (MALD, REMORA, HAWC-X, GLAIVE, KESTREL, HAMILCAR) with its live camera feed, a north-up tactical plot and
  an asset card. Link any drone, TAKE CONTROL to fly it by hand (it goes the way your nose points while you keep flying),
  click the plot to send it to a point it circles, or put it BACK ON TASK. NEXT and PREV switch drones and hand the stick
  over. In flight the same controls live under C › WEAPONS › DRONE LINK, the linked drone's feed rides on a HUD card
  (EO or white-hot IR, zoom, analogue static that thickens with range, a signal-lost freeze), and a new UAV screen on the
  MFD shows the feed and the roster. The link reaches 40 km; past that the drone goes back to its own job.
  The feed is a proper sensor ball: hand-flown it looks ahead, on its own job it stares down, on a waypoint it watches
  the point and with a DESIGNATE it tracks and boxes the target. Its overlay carries heading, altitude and speed tapes,
  the horizon, a gimbal box, the sensor point's slant range and grid, REMORA rounds and flares, link latency and a frame
  counter; clouds and rain shafts now show in the drone and missile feeds. The UAV MFD adds a TELEMETRY row.
- **Faster REMORA**: the escort drone has twice the thrust, so it keeps up with you in afterburner and runs its
  targets down sooner.
- **Wing taxi fix**: a wingman that rolls just past its hold-short or stand now stops there and
  carries on, instead of circling back for the exact spot and getting stuck off the pavement
  (seen at highway strips, where wingmen could not reach the runway). A wingman leaving a hangar
  whose way out crosses a taxi road close to the door now turns onto the road there, instead of
  driving past it and looping back across the verge.
- **Manual TAC BOARD pages**: choose each HUD page from C-menu or SET and show up to four,
  two across and two down (WIDE fills a row first, STACK a column), so the board no longer runs
  across the screen. SYSTEMS is not a page choice any more: it always shows under the lamp line.
  A page with nothing to show draws its own idle face (an empty radar-warning scope reads CLEAR,
  WING says NO WINGMEN) instead of a generic standby; WING shows your wing whenever you have one
  and MISSILE CAM follows your newest missile from the cockpit. Events never replace the selected
  pages and alerts continue independently. Board Parts has six major section switches, with page
  count, layout, declutter, size, shade and visor sway under Display Options.

- **Countermeasures you can read**: the EXPENDABLES rows now run in the order the countermeasure
  key steps through them, the jammer included, and only the selected one carries a caret and SEL.
  Before, a selected jammer showed no mark at all. Rounds and charge are clean bars in one column.

- **CARGO drop computer**: the airdrop page is rebuilt around a heading-up drop plot (drop zone,
  release reach ring, steer cue), a RED / AMBER / GREEN jump light with the next action or the
  seconds until the zone is in reach, the stick drawn as fireteams, a release checklist (load,
  safety, drop zone, reach) and every load aboard by station.

- **Cinematic cameras**: scripts can author heading-level chase shots, fixed-vantage tracking
  and flybys, with off-centre subject framing that respects the camera's aspect and lens.
  Camera motion now reports real velocity during slow playback and held actor-follow shots.

- **Left HUD and dialogue**: mission dialogue joins COMMS with its speaker and organization.
  The event log, COMMS and status flashes share a left inset, native type and thin frames;
  wrapped radio traffic pushes flashes down, and smaller regular status text keeps adjacent
  messages clear. Scripted readouts pause with the mission and clear when it ends.
  A single barely visible shadow now backs the whole left column; brighter log copy and
  slightly larger COMMS text replace the separate dark clouds behind each section.

## 0.2.5 — update

- **Near-future helmet display**: the cockpit visor is a curved HMD glass with an electrochromic sun
  tint, breath fog, a faint coating that shifts hue toward the rim, and hairline scratches drawn at
  screen resolution that catch the sun only where it lines up, and the brow shade above 6 G. There is
  no helmet frame or outline. Sun glare is a tight core, a short halo and eight soft rays, with no
  full-screen veil. Canopy reflections are remade with a Fresnel rim, a sun glint and a faint night
  glow. New config-file settings: HelmetCurvature and HelmetReflection (IMMERSION section). The TAC board stays flat.

- **HALO jump flares**: orange-white burns and short spark trails sit on both ankle canisters
  during the wingsuit glide, with warm smoke near the jumper. They extinguish at canopy
  deployment; troop movement, landing outcomes and countermeasures are unchanged.
- **Landing zones**: right-click the big map to SET, MOVE or CLEAR a landing zone (parachute
  marker). While set, your HALO paratrooper sticks and Vanguard gliders (HAWC-X, KESTREL,
  HAMILCAR) aim at the zone instead of their designated target; moving it never diverts a
  stick or glider already airborne, and a respawn starts clean. Green smoke marks the
  touchdown once a landing is expected (first HALO canopy, HAMILCAR on Final), and a HUD
  cue card (HALO/HAMILCAR ▸ LZ range, DROP/RELEASE NOW in green, OUT OF GLIDE in amber)
  shows while you carry a load for the zone.

- **Chaff visuals**: dispenser bursts and MALD-X ribbons scatter denser, brighter folded silver fibres
  with drag, tumbling sunlight reflections and a soft fade, replacing the expanding smoke puffs.
  Countermeasure timing, ammunition, radar behavior and multiplayer authority are unchanged.
- **Wing departures**: taxi guidance keeps to nearby route segments, checks the actual hold-short and
  lineup positions, and recovers an overshot slot before starting the takeoff roll. South Boscali uses
  the runway end reached by its taxi roads; fixed-wing launches skip remote service points at highway
  strips while helicopters retain those launch positions.
- **Wing airport sweep**: keep curved taxi paths for queued launches, reject disconnected service
  routes, and give runway-entry priority to the physical convoy leader. Pull-aside recovery restores
  its route correctly; a stuck queue can tow to its assigned clear runway slot under the normal
  departure clearance, including landing and occupied-runway checks after the group takes its lock.

## 0.2.4 — update

- **Classic corner map by default**: fresh configs use the game's own corner map, with the holo map
  and terrain ghost off; switching the holo map off now sticks. Opted-in holo maps draw visible air
  contacts ahead of ground clutter.
- **No more flicker with the expanded layout off**: the stock layout no longer redraws its panels
  every frame.
- **Infantry emplacements**: squad encampments are placed on clear ground and no longer spawn inside
  a helicopter.
- **Radar trucks join EW**: new friendly radar trucks are enrolled in the electronic-warfare network,
  so the truck count can grow.
- **Free Flight stays clear**: the native Free Flight mission gets no trenches and no occupied
  buildings.
- **EVENT PICTURES switch**: SET > CLIENT > PERFORMANCE > WORLD can turn event pictures off and show
  generic symbols instead.
- **OPS TASKED tab**: claim posted strikes and steer the cruise missile; the CRUISE perk now flies
  the game's own cruise missile, so steering works.
- **Distant clouds** no longer boil.
- **PMC third faction**: scripted missions and the editor can bring in a PMC side; the Summer Wing mission is flown for the PMC.
- **WMC LOADOUT symmetry**: pylon pairs can be linked or split (issue 19).
- **Wing on the map**: wing markers carry tethers and outlined badges, and the right-click card has
  wing orders.
- **Cutscene boards**: the scripted missions show news, paper, map, satellite and dossier boards with
  voiced narration.
- **Tester feedback**: RWR and status are split, the board is a little smaller, and a one-time
  settings reset applies the new defaults.

## 0.2.3 — update

- **Map selection reaches the target list**: while you fly, contacts picked on the expanded map (click, box,
  right-click menu) are now real weapon targets, several at a time; before, they only looked selected.
  A new tool row on the map corner sets what a left drag does (PAN / BOX), what a click does (ADDS / ONE),
  which side a box takes (ALL / HOSTILE / OWN) and clears the selection. New `Command` settings:
  `MapLeftDragBox`, `MapClickAdds`, `MapBoxSide`, `MapRightDragTurns`, `MapDoubleClickZoom`,
  `MapTurnSensitivity`, `MapZoomStep`.
- **Relief map**: contacts stand on the terrain as 3D miniatures again (`MapMinis3D`, on by default), now
  one mesh and one draw call that is rewritten only when something actually changed. Holding the right
  mouse button and dragging turns the view again, next to the held wheel, Alt + drag and Ctrl + wheel.
  The red and blue rings that formed on the front line are gone: an unheld square closed in by held
  ground is now tinted through instead of being left as a hole with both border lines bent round it.
- **The C menu stays open after you pick something**: every action now leaves the menu up (the row flashes and the result shows
  under the hub), so several things can be set in one visit. Close it with the open key, Esc, or a click away from it. The ring's
  icons and the hub are also much easier to hit: the cursor counts as on one from about 30 px outside its rim.
- **Chaff is a countermeasure like the others** (issue 10): `Next Countermeasure` now steps FLARES, JAMMER, CHAFF, and while chaff
  is selected the `Countermeasures` button dispenses it. The selection shows on the TAC BOARD, the game's own readout and the
  C menu. Single player and hosting, like the dispenser itself.
- **The C menu no longer takes the game's radial wheel** (issue 11): the `Radial Menu` binding opens the game's own wheel again, so
  mods that add to it work; the C menu opens on its own key (`Autopilot.AceRadialKey`, default C). Set the new
  `Autopilot.InteractionMenuOnRadialBinding` to on to open it from a HOTAS or gamepad button as before.
- **The game's radial wheel is stock again**: the `BOSCALI` and `Wing Command` slices are gone from it. Autopilot landing, the
  target presets and the wing orders are in the C menu (FLIGHT, TARGETS, WING).
- **Objective marker redrawn** (issue 13): the contract marker in the cockpit drew a black square behind its area ring. It is now
  drawn in the visor's own line work: corner brackets on the point, a chevron at the screen edge when the target is out of view,
  a dashed area ring, and a shelf with the title and the distance that fills as the hold progresses.
- **Map selection** (issue 14): one left click on the big map selected two contacts, or selected one and dropped it again,
  because the game handed the click to the icons twice. One click is one click now.
- **Visor terrain follows the map**: the terrain ghost and the holo map could keep the relief of the map flown before (Heartland
  hills over the Archipelago). They now check the loaded map every frame and fetch its own relief. The ghost's lines are about a
  quarter fainter and its twice-a-second repaint costs about half.
- **Boscali Summer, the mission:** the **Boscali Summer** entry in the mission picker is now a scripted mission on top of the game's own Escalation. A cutscene tells the build-up in a storm at sunset (the night of the coup, the fall of Agrapol, the fleet coming home), with armoured columns already rolling, place-and-date stamps and the mod's event paintings landing as photographs along a timeline, framed as a surveillance feed and set to its own music. You pick a side as a contract pilot, your handler and your side's command talk you through an opening (fly to the picket station, break the raid on your strip), and then the war opens into the full Escalation sandbox with the story following its milestones to the end. Existing user missions are preserved; no mission file is shipped.
- **Mission scripts:** the mission above is one text file. Your own go in `BepInEx/config/BoscaliSummer/scenarios/`: objectives and spawns written into a copy of any mission, named characters with dialogue, cutscene camera shots with captions, stamps and pinned photographs, hints, and campaigns whose chapters unlock one after another. A dedicated server starts one with `-mission scenario:<id>`. New F1 switch: **Cutscenes in scripted missions**.
- **Mission systems prompt:** every mission, vanilla and workshop included, runs the whole mod again; nothing is locked. When a mission starts, a prompt on the map screen lists the systems with **FULL EXPERIENCE** and **IMMERSION ONLY** presets (immersion only keeps the cockpit, HUD, wing, radio and comms and leaves the mission as its author made it). Start, keep the answer for that mission, or never be asked again; F1 > Mission brings the prompt back.

## 0.2.2 — update

- **Chaff**: your aircraft now carries a chaff dispenser (single player and hosting), built on the
  game's own unused chaff classes. It dazzles radar-guided missiles, most when you fly across the
  missile's line of sight and not at all head-on. Holding the countermeasure button dispenses it
  while a radar missile is inbound; DEFENCE has POP CHAFF and a switch for that link, and
  `Autopilot.ChaffKey` binds a key. The load follows the flare load (24 to 96 bundles), shows on
  the TAC BOARD's expendables and refills with a rearm.
- **C menu additions**: TARGETS has LOCK NEAREST THREAT (the nearest tracked hostile aircraft, alone)
  and TARGET INBOUND MSLS (every missile tracking you joins the selection); WEAPONS has OPEN /
  CLOSE BAY DOORS on airframes with a weapon bay.
- **C menu regrouped**: the ring is now WEAPONS, HUD, FLIGHT, WING, COMMS, COCKPIT, SUPPORT, VIEW,
  DEFENCE, TARGETS. HUD (key 2) holds every TAC BOARD switch: the board itself, declutter, layout,
  each scope page, each board part, shade, size and a held reset. The exterior lights are one FLIGHT
  row, night vision moved to VIEW next to the new holo map switch and ground ghost level, the radio
  became COCKPIT with the cabin effects and the kneeboard card, and DEFENCE gained GO DARK (radar
  silent and every light off in one press).
- **C menu handling**: the view no longer pans while a controller steers the menu; a controller
  enters a category by holding the stick on it for a second (a ring closes round the icon); letting
  go of the open key too early keeps the menu for a click instead of closing it; rows picked with
  the arrows or the mouse wheel run on release; switches inside a list stay up so several can be
  flipped in one visit; a click on the hub goes back and a click in the open closes.
- **Radio chatter rebuilt**: the radio is rebuilt from scratch as script packs, with AWACS, tower,
  enemy and command nets, voice packs, a comms block in the left column and the radio in the MFD
  log. Not yet played through in game.
- **Fused night vision**: a white-phosphor tube with metered, gating gain and a thermal glow on hot
  units; VIEW has SET NVG GAIN while night vision is on.
- **Holo map and terrain ghost**: the corner map is a standing mini hologram that the held map key
  grows into the big one (a tap still opens the MFD map), and a wire relief of the ground shows
  through the cockpit. NAV DATA and the DL EVT LOG event log join the visor.

## 0.2.1 — update


- **MFD index rail rebuilt**: the button column on the right of the map is a new panel in the
  same style as the MFD consoles. Its keys now follow the colour scheme chosen on SET > DISPLAY the
  moment it changes; before, the rail kept the colours it was first drawn with. Keys are grouped
  under SITUATION, TASKING, COMMS and SYSTEM, each screen has its own redrawn icon, and the open
  screen's key reads ON.

- **Relief map pass**: the STR layer now moves with the terrain instead of trailing it during a
  pan; the view redraws at up to 60 Hz while it moves (30 Hz when the frame rate is already low).
  Contact stacks are grouped on the ground, by faction, so panning or turning the map no longer
  reshuffles them, and a knot of units on a grid line reads as one count. Land now carries a light
  red/blue control tint like the sea. Ctrl + wheel turns the view and Shift + wheel tilts it, next
  to the middle-button drag. Reprojecting the contact roster costs far less per redraw.

- **Event responses removed**: the RESPONSE desk on the EVN screen (contain / leverage, treasury
  directive, contract intelligence, pilot channel) is gone. A world event now simply sets its
  support price and reset time until it ends. Host and clients must run the same build.
- **TAC BOARD HUD rework** (GitHub issue 8): a new helmet-visor look with no panel behind it,
  spread wide along the top edge of the screen; the classic column stays as the STACK layout.
  The selected weapon and the jammer are drawn with the game's own line-art pictures.
  New options for layout, size, position, opacity, shade, declutter level, every page
  and block, visor sway and the kill feed and map restyle, on SET > COCKPIT, the C menu (VIEW),
  F1 and the `[TacBoard]` config section, with Reset to defaults. The radar-warning page now
  holds a contact for a set time (6 s by default) and any page stays up a minimum time, so it no
  longer pops on and off. Names and readouts that were cut off or overlapped now fit, and the
  board scales down to 1280 x 720. Switching the board off keeps the kill feed and map restyle
  (it has its own switch), and the visor sway follows the pilot's head, not the aircraft's own turns.
- **Display grade (off by default)**: SET > CLIENT > PERF gains COLOUR GRADE and SHARPEN. Contrast,
  saturation, white balance and sharpening strength are in the F1 advanced view under Effects, and
  any `.cube` LUT dropped into `BepInEx/config/BoscaliSummer/luts` can be named there as the look.
- **Squadron insignia redrawn**: badges are cut, not rounded (angular shield, bullet arch, chamfered
  patch, heavier keylines), with three new shapes (ARROWHEAD, SAWBLADE, COFFIN). The centre marks are
  replaced by 48 new four-colour drawings: pin-ups, predators, cards and dice, skulls, gremlins and
  jokes. The mark's skin tone follows INK and its red follows SECOND. An insignia saved before this
  keeps its shape and colours but shows the new mark with the same number. Enemy ace wings fly only
  the predators, weapons and omens.
- **Tail markings sit where they should**: the multirole wears its insignia on its fins (it was on
  the boom underneath), the fast bomber's is no longer cut by the fin's leading edge, and the ground
  attack jet's and trainer's stay clear of the formation-light strips. Markings are painted at twice
  the resolution.
- **Gun pipper fixed** ([#9](https://github.com/GrabowMar/Boscali-Summer/issues/9)): with a gun
  selected and a target designated, the lead pipper and everything the HUD drew after it went
  missing. The tweak that switched off the game's aim-assist stick correction caused it and is
  removed; the game's own aim assist is back.
- **Occupied city buildings can be levelled again**: under URBAN SIEGE a garrisoned building
  ignored every hit. Bombs now wear it down as intended (3-8 bomb units by roof size), and hits on
  its rooftop nest count against the building.
- **C-key menu is quicker and more forgiving**: release fires after 50 ms on a row (the corner
  brackets close when it will), a pointer that strays between rows or just past the list keeps
  the nearest row, and categories you cross on the way to the list no longer steal the menu. It
  also remembers the last action per category: a chevron marks it, the arrow keys land on it
  first, and Space at the ring jumps straight back to it.
- Pressing Map in the aircraft selection menu no longer leaves the map's glass overlay on screen.
- A patch that cannot start on the player's runtime now switches its module off at load, with one
  line in the log, instead of breaking the game feature it patches.
- Blueprinter now loads the mod's content (Vanguard weapons, HALO paratroopers, container feeder)
  as one pack, "Boscali Summer assets", instead of three. Host and clients need the same build.

## 0.2.0 — first public alpha

- **Wing Command is built in.** Remove the stand-alone Wing Command mod; AI wingmen, the WMC
  page and formations now ship inside Boscali Summer.
- **TAC BOARD HUD**: stores and countermeasure header, system cautions, and nine automatic
  pages for threats, shots, missile camera, approach, wing, strikes, refuelling, objectives,
  and aircraft systems. Includes flight and weapon gauges, fuel endurance, and a notice ticker.
- **C-key interaction menu**: a ring with live action lists, keyboard navigation, formation
  selection, support perks, missile view, and SKYWELL pit-stop orders and station priority.
- **VANGUARD weapons** (needs Blueprinter): RG-12 LANCE railgun, AIM-X AEGIS defence pod,
  MALD-X BAIT and MALD-J SHADOW, REMORA escort drones, HAWC-X SKIP glider, GLAIVE-2A SENTINEL
  and GLAIVE-2S SPECTRE gun drones, ORCA glide torpedo, and ALE-X towed decoy.
- **SKYWELL service tender**: deploy a refuel/rearm kit from a compatible cargo hold. Receivers
  fly formation inside its service zone while the tender delivers fuel and rounds job by job;
  includes fuel/munitions orders, station priority, and threat-triggered breaks.
- **KS-01 KESTREL recon glider**: an unarmed cargo-hold-launched scout that orbits a designated
  ground target, reports hostile contacts, and provides laser designation.
- **CG-9 HAMILCAR cargo glider** (VANGUARD, needs Blueprinter): release it from a compatible
  cargo bay at a designated ground target. It flies fifteen metres for every metre of height
  (up to 45 km), lands on its belly
  about 250 m short of the target and a Hexhound GMG rolls off as a live unit. It needs flat dry
  ground; anything that hits it on the way in loses both.
- **Weather tape**: stories, front markers, contrast-scaled ramps, the multi-keyframe bake and TapeOpening.Solve; the legacy timeline, frontal shield, sky split and cloudShift are gone (held tape; motion is slice 5).
- **Weather console (Ctrl+O) is the MET OFFICE**: a synoptic chart of fronts, cells and storms, sky and
  METAR readouts, pin any of the 47 skies, hold and pace the weather, set-pieces and an anchor, rain
  override, six one-click scenarios and a key-driven command line. Clients see it read-only.
- **Airborne** (needs Blueprinter): HALO paratroopers, Ibis fast-rope and rappel insertions.
- **OPS fronts**: SPACE / CYBER / SOF fronts with directives, programmes and readiness.
- **Squadron insignia**: layered crest editor, tail-fin markings for supported aircraft, and
  cosmetic crest sharing between players.
- **Weather by role**: every player now gets native weather for their own seat. The host and a dedicated
  server set fog, wind, turbulence and cloud height from the theater; each client from their own camera and
  aircraft. The native sun no longer dies at a front (vanilla's grey-and-no-sun gate is never reached; the
  overcast look comes from the mod), a client's fog, wind and cloud height keep following their own camera
  and aircraft while the weather is held (the host's and a single player's are theater-level; light and rain
  are always local), and the cloud height follows the deck you are under. The MET OFFICE gets a working STORY stepper (AUTO and the five stories), and the
  ENV screen shows the story, the next front ahead and a forecast at your position (HELD while the tape is held).
- **Weather and cockpit immersion**: 47 sky profiles, revised volumetric clouds and canopy
  rain, pilot body and breathing cues driven by native G-LOC, recorded pilot/effect audio,
  and a kneeboard picture-card gallery.
- Reworked OPS/STR/COMMS consoles, command map, world-event art, destruction, and wildfire effects.
- Private spectator cinematography tools for camera paths and shot editing; no video encoding.
- Player build: developer cheats and tools are locked off and hidden from the F1 window.
- Clean Release builds after integration; unused fields removed and isolated-test telemetry
  warnings separated from production diagnostics.
