# Crap Mechanics — Physics Objects / Cars and more!

> Pistons, bearings, electric and fuel motors, drive shafts, slip rings, wheels, pedals, a steering wheel, a turret seat, a recoupler, a beacon, small fuel tanks, rubber seals that keep a room airtight and a computer you work from a phone in your hand: build working cars, rovers, cranes, turrets and airtight ships in Approximately Up.

**Game update 1.0.327 (December 2026):** the game now glues more sides of its blocks, and every port. A ship built before may now be glued where it wasn't, for example a ring of blocks closing around a bearing or piston. Then that joint doesn't move and the log says it is "still attached to the base through another path": move the block that now glues across the joint. Older versions of the mod (before 0.31.37) fail on every update since 1.0.323: update to the latest.

**Updating from 0.25.0 or older?** The mod's files now have English names: **delete the old BepInEx/plugins/Mecanica folder** and install the new BepInEx/plugins/CrapMechanics folder. While the old folder is still there the new version stays off (the BepInEx log says so). Nothing you made is lost: your settings and knob values are copied from the old files on the first launch, and the blueprints in the game's blueprint folder are converted to the new part names when the game starts (a .bak-0.27 copy of each changed file is kept). For a blueprint kept somewhere else, close the game and run **bp_convert.py** from the plugin folder (instructions inside it). In multiplayer, everyone needs the same version.

**Updating from 0.19.13?** The old **Piston 2**, **Piston 4** and **Piston 8** are no longer in the mod: they were replaced by a single Piston (up to 8 m) and the Piston End block, so blueprints that use the old pistons need them replaced with the new Piston. Motors now glue only by the bottom of their base and the small fuel tanks only by their brackets (like the game's tanks): in old blueprints, anything glued to their other faces needs to be glued again.

## Description

Crap Mechanics adds moving parts to Approximately Up. Pistons push, bearings spin, motors drive them, and wheels, pedals and a steering wheel turn a pile of frames into a car you can actually drive. Data and power reach the moving side through a **Slip Ring**, so nothing has to be left unpowered. Everything is made to look like the game's own parts, uses the game's ports and data cables (plus its own **Drive Shaft**), and lives in its own **Mechanics** tab of the inventory.

The name is a joke on a certain other building game. The physics are not a joke: every joint is a real Unity Physics joint, with soft starts, brakes and all the care needed so your contraptions don't explode (most of the time).

This mod was vibe-coded, I designed it and tested but didn't write the code.

## Installation instructions

1. Install **BepInEx 6.0.0-be.788 (IL2CPP, Windows x64)** into the game folder (the folder with ApproximatelyUp.exe) and run the game once, so BepInEx creates its folders.
2. Install **BepInEx Interop Patcher (by CohoJET, on Nexus Mods)**.
3. Install **Components Framework (by CohoJET, on Nexus Mods)**.
4. Extract this archive into **BepInEx/plugins** (you get **BepInEx/plugins/CrapMechanics/** with CrapMechanics.dll, Localization.json, the CrapMechanics asset bundle and bp_convert.py).
5. Start the game. The new parts are in the **Mechanics** tab of the garage inventory.

## Main features

- **Piston (up to 8 m)** and **Mini Piston** (0.25 m block, up to 4 m): push the block on top, proportional to the signal; status LED shows what they are doing. Put a Piston End or Mini Piston End plate on the piston's axis and the stroke becomes exactly that distance: the rod is already drawn extended in the garage, so you can build things that compress when the simulation starts. The knob shows the stroke in % and in meters; with the game's H display on, a translucent guide bar shows each piston's stroke.
- **Bearing**: free hinge, motor (a Drive Shaft from a Motor) or servo (a data signal holds an angle; two knobs set how far it turns each way: +10 to +360 degrees at a signal of 1 and 0 to -360 at -1). In motor mode a signal of 0 lets it coast; the motor's brake holds it. Small arrows show the direction it turns with a positive signal. A data output gives the angle it is at right now, in degrees or on the same scale as the input, so you can feed it back into your own logic. A SPRING knob turns it into a spring: with no signal it holds the middle and gives under a push, then comes back (a coil shows on the block); its strength is set for the load it really carries, so the same knob works on a light arm or a whole mech (Bearing, Gyro Bearing, Bearing with Slip Ring and Arm Bearing).
- **Gyro Bearing**: keeps whatever is on top of it level against gravity (two stacked at 90 degrees = a gimbal for a camera, antenna or platform); a data signal adds an offset. **Mini Bearing** and **Mini Gyro Bearing** (0.25 m blocks, a quarter of the force): the same, for small mechanisms.
- **Slip Ring** and **Mini Slip Ring**: carry data and power across a moving joint, with no cable crossing it. Bearings, pistons, the Recoupler and the Turret Seat have pass-through ports; put a Slip Ring on the moving side and port 1 pairs with port 1, and so on. Each pair carries data either way, or power. The plugs take the colour of the cable plugged in, like the Frame Quarter With Ports.
- **Bearing with Slip Ring**: a Bearing whose top row is a slip ring, in one block. The 4 pass-through ports of the base are paired with the 4 ports of the built-in ring (1 with 1, 2 with 2...), so data and power cross the joint with nothing else to build; the ring, its plugs and the cables plugged into it turn with the piece on top. While flying, a cable plugged into a ring port is drawn broken where it meets the port: it still carries, and the drawing is on the list to fix.
- **Electric motors** (small / medium / large) and **fuel motors** fed by the game's pipes and any fuel mix; a motor's force is shared among the bearings it drives (one motor per wheel = a much stronger car); every motor has a brake input that locks the wheels it drives.
- **Drive Shaft**: the mod's own iron-colored cable that carries a motor's force to the bearings; a **Differential** splits one shaft into 4, a **Shaft Reverser** is a reverse gear and a **Shaft Transmitter** sends it wirelessly (steering knuckles, suspensions).
- **Wheels**: Sports and Offroad, 1 / 1.5 / 2 m; they only attach by the inner (flange) side. **Rail Wheel**: a 50 cm steel wheel with deep flanges on both sides that runs on a rail 2 MicroFrame cells wide (gates, carts).
- **Pedals** and **steering wheel** for driving; **turret seat** that aims with the mouse and turns everything glued to its plates, with pass-through ports on its base for each plate. Three knobs on the front of its base limit how far it turns: left and right, up, and down. Two outputs next to them give the left and right mouse buttons of whoever sits there.
- **Recoupler**: re-attaches a part that a decoupler released, even in flight. **Beacon**: shows on every radar with its own icon (signal waves, car or ship, picked with its knob), and keeps a loose part simulated beyond 100 km from you (the game normally switches far parts off): a probe with a powered Beacon keeps its physics, camera, transmitter and thrusters working out there.
- **Rubber Seal**: eight pieces (three lengths and a corner, in the normal and in the MicroFrames grid) that keep a room airtight where the game's blocks leave a gap — around a gate made of MicroFrames on pistons and bearings, for example. The lip sticks out 3 cm (2 cm on the mini) and is soft: it blocks the air but never pushes, so a gate can close over it. The whole block is paintable.
- **Sound through small blocks**: the game only counts blocks of 0.5 m or more on the part you are in, so a gate made of MicroFrames and seals was an open hole for sound. The mod tells the game's sound which sides your blocks really close, so a closed gate finally shuts the thrusters out, and an open one still lets them in.
- **Remote Computer** and **Phone Dock**: a PC tower with 10 rows and a phone you take in your hand (hold **E** on the dock) to press your ship's buttons from anywhere, by cable or on the game's wireless channels. Each row is an output (button or switch, 0..1 or x..y) or an input that shows the value arriving; the channel and every button can be named, and a hotbar like the game's shows what you are carrying.
- **Pilot Seat**: the game's seat that turns your mouse into data signals for a mech or a camera rig, without turning anything itself. Seated, the cursor hides and the mouse drives two outputs (yaw and pitch); a switch picks **angle** (it stays where the mouse left it, -1..1 of the knob's range: ready for a servo bearing) or **speed** (0 when the mouse stops), and the Wrench can set it for each axis on its own. Two knobs set the range of each axis, and one button on each armrest (bindable to keys, and pressed by the mouse buttons too) have outputs of their own. Ctrl shows the cursor, the middle button centres.
- **Gyroscope**: reads its own pitch, roll and **yaw** straight from the physics (nothing drifts), plus how fast each one turns, in its own axes whatever face it is glued to. A MODE input picks the reference: gravity (like the Gyro-Line) or free (against the pose at launch or at the last RESET, so it works in space). Knobs on top set how it is mounted (flat, on a panel, upside down, on a wall) and offsets for each angle. The display on top shows the attitude live.
- **Reaction Wheel**: turns the part it is glued to with no thrust, from three torque inputs (pitch, yaw, roll). A flywheel on top takes the opposite spin (you see it spin) and fills up: when it is full on an axis it stops pushing that way until you turn back. Two switches hold pitch and / or yaw where it is. Strong enough by default for a 7000 kg mech, with torque, flywheel size and power in the config.
- **Suspension**: a tall 4x8x4 block, a coil spring around a damper, like Scrap Mechanic's: the base glues at the bottom and what you glue on top rides on the spring (up to 30 cm down). The knob sets the stiffness in how far it sinks under its own load, the same for any weight. No power, no wires. With nothing glued on top it reacts to what touches its plate (the ground, a loose block): the plate sinks and the spring pushes back.
- **Stabilizer**: a big 12x6x12 electromagnet that keeps the part it is glued to level (top up), pitch and roll only, by pulling against the planet's field like a satellite's magnetorquer. As strong as the local gravity lets it be (nothing in deep space), hungry for power, and as strong as you like in the config. Inputs for a PITCH and a ROLL target (it holds that lean instead of level) and a HOLD HEADING switch that keeps the heading too, turned by a HEADING input. **Mini Stabilizer**: half the size, a quarter of the strength.
- **Gravity Generator**: a block that makes its own gravity inside a box: loose pieces in it (balls, crates, anything not joined to the ship) fall by its gravity instead of the planet's, even in space. Size, gravity, direction (down, up, to the centre, from the centre) and place are set with the Wrench, or the size and gravity with its two inputs; the box's edges show while the Wrench is in your hand. The bigger and stronger, the more power. What it pushes pushes back on the ship, and players are not affected.
- **Balls**: four sizes (0.125, 0.25, 0.5 and 1 m) that come loose at the launch and roll, and three looks any size can wear (pool ball, football, basketball; the rest of the ball takes paint). Look, mass, bounce, grip, rolling resistance, drag and how much gravity they feel are set with the Wrench. Walk into one and it rolls ahead; aim at one and press the action key to pick it up, the same key lets it go and a left click throws it in a gentle arc (host / solo). For claw machines, pool tables, basketball hoops...
- **Ball Ring / Ball Hole**: a ring with a sensor for each ball size. The opening is really open, and when a ball goes through it the output is 1 for a moment (Wrench: how long) and a light goes on. The Ring is a hoop on a small bracket (a basket, a goal); the Hole is a flat tile with the opening in its middle (a pool pocket, a golf hole). The table, the green and whatever catches the ball are yours to build.
- **Pool Cue, Putter and Ball Triangle**: three tools on racks of their own, taken with E in flight into the hotbar like the Wrench. Cue and putter: aim at a loose ball and shoot where you face (hold the left button for the power and release, or pull the mouse back for the power and release: `[Entertainment] cue_pull_mouse`). The triangle racks the nearest balls of one size touching each other where you aim, as often as you like (right click: triangle of 15 / 10 / 6, diamond of 9, line).
- **Chess Board** (1 m): a whole chess set in one block, with the rules built in. In flight, aim at a piece and click, then click where it goes: only legal moves are made (castling, en passant, promotion to a queen, check, checkmate, draws), the squares a piece may go to light up, and the game is kept with the ship. Hold the action key for a second for a new game. Play alone against the computer: the Wrench sets its level (easy, medium, hard) and its side. Ports: outputs on White's right (TURN, STATE, the last move's FROM and TO column and row, MOVES, REFUSED), inputs on White's left (RESET, a move by its coordinates with FROM/TO column and row and MOVE, BOT for the computer's level). In multiplayer the host keeps the game and the clients play through it. The balls, the rings and the chess board have their own **Entertainment** tab in the inventory.
- **Arm Bearing**: a Bearing with an arm on top that leans forward or back with its own servo input (up to 90 degrees each way, two limits set in the Wrench) and a head at the tip that turns like a bearing: a shoulder or a knee in one block. With nothing on a lean input the stem swings free between its knobs (gravity, loads; with the SPRING knob it gives and comes back); a signal makes it a servo again. In the Wrench's Advanced group each lean can be Auto, Servo, Free or Locked at an angle, and the head can be locked with no signal.
- **Arm Bearing 3-Axis**: a ball joint on a bearing: the stem leans forward/back and left/right (up to 60 degrees each, two inputs, four limits set in the Wrench, two angle outputs) and the head turns like a bearing. With the SPRING knob on, the whole joint gives in every direction and comes back: an ankle for a mech. With nothing on a lean input the stem swings free between its knobs (gravity, loads; with the SPRING knob it gives and comes back); a signal makes it a servo again. In the Wrench's Advanced group each lean can be Auto, Servo, Free or Locked at an angle, and the head can be locked with no signal.
- **Arm Bearing with Slip Ring** and **Arm Bearing 3-Axis with Slip Ring**: the Arm Bearings with the slip ring of the Bearing with Slip Ring built into their top quarter: the 4 pass-through ports of the base are paired with the 4 ports of the ring, and the ring turns and leans with the head. In the garage the Wrench turns a Bearing, Arm Bearing or Arm Bearing 3-Axis into its version with slip ring and back, keeping its place, settings and cables.
- **Rubber Tiles, Ramps and Blocks**: the shapes of the MicroFrames plates and ramps and of the 0.5 m frames, in rubber with the grip of the Offroad wheels, for a mech's feet or anything that must not slide. Paintable.
- **Circuit Chip** (experimental): select a circuit with the game's selection tool (G) and press K, and the next Circuit Chip you place holds it, at half the weight. Its logic, maths, memory and wireless run inside the chip in flight, a miniature of the circuit stands in its glass case, and **Chip Pins** in the circuit become the chip's 4 inputs and 4 outputs. Knobs on its sides turn, move and scale the miniature, a VIEW knob can show only the miniature, and a LOGIC switch makes it pure decoration; aim at a chip and press K to update it from a blueprint, keeping its knobs. The Wrench's panel of a chip has the K actions as buttons.
- **Wrench** and **Wrench Rack**: a real tool (Tools and Mechanics tabs, next to the welder and the paint rollers). Hold it and aim at a block of the mod, or at one of the game's logic, math and electronics blocks (switches, knobs, levers and number labels; numbers are typed): its knobs and switches show in the upper right corner, and a right click opens a panel with every setting of that block — the knobs and switches of its model, plus an **Advanced** group with settings that have no knob — with Default, Copy, Paste and "Paste all" (every block of that kind on the ship, with a confirmation and an undo). A Debug group in flight overrides any data input with a number of yours and shows every output, to test without building the logic. The left click stays the game's. In flight, take the Wrench from a Wrench Rack on the ship (E), like the phone. Thrusters, fans and RCS blocks have their force there: this one, every one of its type, or all of them. Bearings also get a Start angle there, one number per axis on the Arm Bearings: held from the launch until the first signal, or always (a signal of 0 is that angle), so a mech keeps its stance standing still. Every blueprint keeps the mod's settings of its blocks in a .cmbp file next to it (Ship Share carries it). In the garage K opens the panel of the block you aim at, with or without the Wrench in the hand.
- **Thrusters**: a force slider for every thruster type (plus a global one) in the settings. With the game's H display on in the garage, a panel shows how far each group of thrusters pushes from the centre of mass, which way that turns the ship and how many cm to move them so it flies straight.
- **Single Cell Battery**, **Mini Solar Panel**, **Mini Electric Thruster** and a **Long Range Transmitter** (no distance limit, channel set by a data input; carries camera video too).
- **Small blue / green fuel tanks** (1x2x1, 500 fuel).
- Wheels, motors, small tanks and the turret seat take only the space of their shape (like the game's curved frames), so other parts and cables fit around them.
- **Mirror with V**: every asymmetric part has a mirrored version; a mirrored bearing turns the other way with the same signal, so the left and right wheels of a mirrored car both push forward.
- **Ship Share**: send a ship as one `.aupship` file. Click the share icon on it in the blueprint menu (or press Ctrl+E over it): the file is saved and copied, ready to paste in Discord with Ctrl+V. It carries the blueprint, the knob values and names of its blocks, the key bindings of its seats and your flight settings. Your friend clicks **Import ship** in the blueprint menu and picks it. Nobody's settings or ships are overwritten: the imported copy gets its own block ids, and the settings that came with it apply only while that ship is in the garage or flying. Knob values and names now also survive when a blueprint is added to a garage that already has something in it (the game gives its blocks new ids).
- **Flight settings per ship**: the flight settings in the menu are the ones of the ship in the garage, saved with it; a new ship starts with the defaults (or one set for every ship with [Share] my_settings_for_every_ship). With [Physics] auto_size the mod sizes its own forces (joints, Reaction Wheel, Stabilizer) for the ship's mass, so a small ship and a giant one both work without touching the numbers.
- Works with blueprints, time rewind and the game's seat key bindings. Settings in the game's options menu with Mod Menu, including extra inventory amounts for any block (other mods' blocks too).

## Requirements

- BepInEx 6.0.0-be.788 (IL2CPP, Windows x64)
- BepInEx Interop Patcher (by CohoJET, on Nexus Mods)
- Components Framework (by CohoJET, on Nexus Mods)
- Mod Menu (optional: rebind this mod's keys and change its settings in the game's options menu)

Tested on the Steam version of Approximately Up on 17 December 2026 (update 1.0.327).

## Modding practice

No game files are redistributed. The archive contains only the mod's own code (and, for Crap Mechanics, its own meshes, icons and the asset bundle built with the official Modkit). Meshes, materials and fonts from the game are linked at run time by name; nothing is copied out of the game.

Install and uninstall by adding or removing the mod's folder under BepInEx/plugins. Settings live in BepInEx/config and in the folder itself; blueprints and saves are never modified by the mod.

Please do not re-upload the archive elsewhere; link to the Nexus page instead.

A few parts (the small fuel tanks, the turret seat, the Shaft Transmitter, the Long Range Transmitter, the Mini Electric Thruster, the Mini Solar Panel and the Drive Shaft cable) are set up as Modkit copies of the game's own parts with changed sizes and numbers; their prefab definitions are therefore derived from the game; only the generated bundle ships. Everything else is modelled from scratch.

## Shout outs

- **CohoJET** for the BepInEx Interop Patcher and the Components Framework, which made modding this game possible.
- The **BepInEx** and **Il2CppInterop** teams.
- **MicroFrames** by CohoJET, which I've been loving to build with: the tiny frames are perfect for fitting mechanisms in tight spots.
- **Approximately Games** for Approximately Up.

## Other mods I'm working on

- **Replay mod**: Record your adventures and replay it after.
- **Mod menu**: Adds a menu tab for configuring your mods.
- **Extended Controller Support**: Adds support for gaming controllers with a bunch of functionalities.
- **Camera 3P**: Adds a different POV for the player (like minecraft F5).
- **Quick Start**: Skips the main menu and the planet selection, going straight to the last saved location.
- **Time Rewind Binds**: Adds configurable keybinds to Pause, Accelerate time and the Time Rewind panel buttons.
- **Clip Weld Unpatch**: Brings clip welding back: place components overlapping in the garage (F7 turns it on and off).

<details><summary>Nexus description (HTML, ready to paste)</summary>

```html
<h2>Crap Mechanics <em>- Physics Objects / Cars and more!</em></h2>
<p><strong>Game update 1.0.327 (December 2026):</strong> the game now glues more sides of its blocks, and every port. A ship built before may now be glued where it wasn&#x27;t, for example a ring of blocks closing around a bearing or piston. Then that joint doesn&#x27;t move and the log says it is &quot;still attached to the base through another path&quot;: move the block that now glues across the joint. Older versions of the mod (before 0.31.37) fail on every update since 1.0.323: update to the latest.</p>
<p><strong>Updating from 0.25.0 or older?</strong> The mod&#x27;s files now have English names: <strong>delete the old BepInEx/plugins/Mecanica folder</strong> and install the new BepInEx/plugins/CrapMechanics folder. While the old folder is still there the new version stays off (the BepInEx log says so). Nothing you made is lost: your settings and knob values are copied from the old files on the first launch, and the blueprints in the game&#x27;s blueprint folder are converted to the new part names when the game starts (a .bak-0.27 copy of each changed file is kept). For a blueprint kept somewhere else, close the game and run <strong>bp_convert.py</strong> from the plugin folder (instructions inside it). In multiplayer, everyone needs the same version.</p>
<p><strong>Updating from 0.19.13?</strong> The old <strong>Piston 2</strong>, <strong>Piston 4</strong> and <strong>Piston 8</strong> are no longer in the mod: they were replaced by a single Piston (up to 8 m) and the Piston End block, so blueprints that use the old pistons need them replaced with the new Piston. Motors now glue only by the bottom of their base and the small fuel tanks only by their brackets (like the game&#x27;s tanks): in old blueprints, anything glued to their other faces needs to be glued again.</p>
<h3>Description</h3>
<p>Crap Mechanics adds moving parts to Approximately Up. Pistons push, bearings spin, motors drive them, and wheels, pedals and a steering wheel turn a pile of frames into a car you can actually drive. Data and power reach the moving side through a <strong>Slip Ring</strong>, so nothing has to be left unpowered. Everything is made to look like the game&#x27;s own parts, uses the game&#x27;s ports and data cables (plus its own <strong>Drive Shaft</strong>), and lives in its own <strong>Mechanics</strong> tab of the inventory.</p>
<p>The name is a joke on a certain other building game. The physics are not a joke: every joint is a real Unity Physics joint, with soft starts, brakes and all the care needed so your contraptions don&#x27;t explode (most of the time).</p>
<p>This mod was vibe-coded, I designed it and tested but didn&#x27;t write the code.</p>
<h3>Installation instructions</h3>
<ol>
<li>Install <strong>BepInEx 6.0.0-be.788 (IL2CPP, Windows x64)</strong> into the game folder (the folder with ApproximatelyUp.exe) and run the game once, so BepInEx creates its folders.</li>
<li>Install <strong>BepInEx Interop Patcher (by CohoJET, on Nexus Mods)</strong>.</li>
<li>Install <strong>Components Framework (by CohoJET, on Nexus Mods)</strong>.</li>
<li>Extract this archive into <strong>BepInEx/plugins</strong> (you get <strong>BepInEx/plugins/CrapMechanics/</strong> with CrapMechanics.dll, Localization.json, the CrapMechanics asset bundle and bp_convert.py).</li>
<li>Start the game. The new parts are in the <strong>Mechanics</strong> tab of the garage inventory.</li>
</ol>
<h3>Main features</h3>
<ul>
<li><strong>Piston (up to 8 m)</strong> and <strong>Mini Piston</strong> (0.25 m block, up to 4 m): push the block on top, proportional to the signal; status LED shows what they are doing. Put a Piston End or Mini Piston End plate on the piston&#x27;s axis and the stroke becomes exactly that distance: the rod is already drawn extended in the garage, so you can build things that compress when the simulation starts. The knob shows the stroke in % and in meters; with the game&#x27;s H display on, a translucent guide bar shows each piston&#x27;s stroke.</li>
<li><strong>Bearing</strong>: free hinge, motor (a Drive Shaft from a Motor) or servo (a data signal holds an angle; two knobs set how far it turns each way: +10 to +360 degrees at a signal of 1 and 0 to -360 at -1). In motor mode a signal of 0 lets it coast; the motor&#x27;s brake holds it. Small arrows show the direction it turns with a positive signal. A data output gives the angle it is at right now, in degrees or on the same scale as the input, so you can feed it back into your own logic. A SPRING knob turns it into a spring: with no signal it holds the middle and gives under a push, then comes back (a coil shows on the block); its strength is set for the load it really carries, so the same knob works on a light arm or a whole mech (Bearing, Gyro Bearing, Bearing with Slip Ring and Arm Bearing).</li>
<li><strong>Gyro Bearing</strong>: keeps whatever is on top of it level against gravity (two stacked at 90 degrees = a gimbal for a camera, antenna or platform); a data signal adds an offset. <strong>Mini Bearing</strong> and <strong>Mini Gyro Bearing</strong> (0.25 m blocks, a quarter of the force): the same, for small mechanisms.</li>
<li><strong>Slip Ring</strong> and <strong>Mini Slip Ring</strong>: carry data and power across a moving joint, with no cable crossing it. Bearings, pistons, the Recoupler and the Turret Seat have pass-through ports; put a Slip Ring on the moving side and port 1 pairs with port 1, and so on. Each pair carries data either way, or power. The plugs take the colour of the cable plugged in, like the Frame Quarter With Ports.</li>
<li><strong>Bearing with Slip Ring</strong>: a Bearing whose top row is a slip ring, in one block. The 4 pass-through ports of the base are paired with the 4 ports of the built-in ring (1 with 1, 2 with 2...), so data and power cross the joint with nothing else to build; the ring, its plugs and the cables plugged into it turn with the piece on top. While flying, a cable plugged into a ring port is drawn broken where it meets the port: it still carries, and the drawing is on the list to fix.</li>
<li><strong>Electric motors</strong> (small / medium / large) and <strong>fuel motors</strong> fed by the game&#x27;s pipes and any fuel mix; a motor&#x27;s force is shared among the bearings it drives (one motor per wheel = a much stronger car); every motor has a brake input that locks the wheels it drives.</li>
<li><strong>Drive Shaft</strong>: the mod&#x27;s own iron-colored cable that carries a motor&#x27;s force to the bearings; a <strong>Differential</strong> splits one shaft into 4, a <strong>Shaft Reverser</strong> is a reverse gear and a <strong>Shaft Transmitter</strong> sends it wirelessly (steering knuckles, suspensions).</li>
<li><strong>Wheels</strong>: Sports and Offroad, 1 / 1.5 / 2 m; they only attach by the inner (flange) side. <strong>Rail Wheel</strong>: a 50 cm steel wheel with deep flanges on both sides that runs on a rail 2 MicroFrame cells wide (gates, carts).</li>
<li><strong>Pedals</strong> and <strong>steering wheel</strong> for driving; <strong>turret seat</strong> that aims with the mouse and turns everything glued to its plates, with pass-through ports on its base for each plate. Three knobs on the front of its base limit how far it turns: left and right, up, and down. Two outputs next to them give the left and right mouse buttons of whoever sits there.</li>
<li><strong>Recoupler</strong>: re-attaches a part that a decoupler released, even in flight. <strong>Beacon</strong>: shows on every radar with its own icon (signal waves, car or ship, picked with its knob), and keeps a loose part simulated beyond 100 km from you (the game normally switches far parts off): a probe with a powered Beacon keeps its physics, camera, transmitter and thrusters working out there.</li>
<li><strong>Rubber Seal</strong>: eight pieces (three lengths and a corner, in the normal and in the MicroFrames grid) that keep a room airtight where the game&#x27;s blocks leave a gap — around a gate made of MicroFrames on pistons and bearings, for example. The lip sticks out 3 cm (2 cm on the mini) and is soft: it blocks the air but never pushes, so a gate can close over it. The whole block is paintable.</li>
<li><strong>Sound through small blocks</strong>: the game only counts blocks of 0.5 m or more on the part you are in, so a gate made of MicroFrames and seals was an open hole for sound. The mod tells the game&#x27;s sound which sides your blocks really close, so a closed gate finally shuts the thrusters out, and an open one still lets them in.</li>
<li><strong>Remote Computer</strong> and <strong>Phone Dock</strong>: a PC tower with 10 rows and a phone you take in your hand (hold <strong>E</strong> on the dock) to press your ship&#x27;s buttons from anywhere, by cable or on the game&#x27;s wireless channels. Each row is an output (button or switch, 0..1 or x..y) or an input that shows the value arriving; the channel and every button can be named, and a hotbar like the game&#x27;s shows what you are carrying.</li>
<li><strong>Pilot Seat</strong>: the game&#x27;s seat that turns your mouse into data signals for a mech or a camera rig, without turning anything itself. Seated, the cursor hides and the mouse drives two outputs (yaw and pitch); a switch picks <strong>angle</strong> (it stays where the mouse left it, -1..1 of the knob&#x27;s range: ready for a servo bearing) or <strong>speed</strong> (0 when the mouse stops), and the Wrench can set it for each axis on its own. Two knobs set the range of each axis, and one button on each armrest (bindable to keys, and pressed by the mouse buttons too) have outputs of their own. Ctrl shows the cursor, the middle button centres.</li>
<li><strong>Gyroscope</strong>: reads its own pitch, roll and <strong>yaw</strong> straight from the physics (nothing drifts), plus how fast each one turns, in its own axes whatever face it is glued to. A MODE input picks the reference: gravity (like the Gyro-Line) or free (against the pose at launch or at the last RESET, so it works in space). Knobs on top set how it is mounted (flat, on a panel, upside down, on a wall) and offsets for each angle. The display on top shows the attitude live.</li>
<li><strong>Reaction Wheel</strong>: turns the part it is glued to with no thrust, from three torque inputs (pitch, yaw, roll). A flywheel on top takes the opposite spin (you see it spin) and fills up: when it is full on an axis it stops pushing that way until you turn back. Two switches hold pitch and / or yaw where it is. Strong enough by default for a 7000 kg mech, with torque, flywheel size and power in the config.</li>
<li><strong>Suspension</strong>: a tall 4x8x4 block, a coil spring around a damper, like Scrap Mechanic&#x27;s: what you glue on top rides on the spring (up to 30 cm down). The knob sets the stiffness, in how far it sinks under its own load, the same for any weight. With nothing glued on top it reacts to what touches its plate (the ground, a loose block): the plate sinks and the spring pushes back.</li>
<li><strong>Stabilizer</strong>: a big electromagnet that keeps the part it is glued to level (top up) by pulling against the planet&#x27;s field, like a satellite&#x27;s magnetorquer. As strong as the local gravity lets it be, power hungry, and as strong as you like in the config. Inputs for a PITCH and a ROLL target (it holds that lean instead of level) and a HOLD HEADING switch that keeps the heading too, turned by a HEADING input. <strong>Mini Stabilizer</strong>: half the size, a quarter of the strength.</li>
<li><strong>Gravity Generator</strong>: a block that makes its own gravity inside a box: loose pieces in it (balls, crates, anything not joined to the ship) fall by its gravity instead of the planet&#x27;s, even in space. Size, gravity, direction (down, up, to the centre, from the centre) and place are set with the Wrench, or the size and gravity with its two inputs; the box&#x27;s edges show while the Wrench is in your hand. The bigger and stronger, the more power. What it pushes pushes back on the ship, and players are not affected.</li>
<li><strong>Balls</strong>: four sizes (0.125, 0.25, 0.5 and 1 m) that come loose at the launch and roll, and three looks any size can wear (pool ball, football, basketball; the rest of the ball takes paint). Look, mass, bounce, grip, rolling resistance, drag and how much gravity they feel are set with the Wrench. Walk into one and it rolls ahead; aim at one and press the action key to pick it up, the same key lets it go and a left click throws it in a gentle arc (host / solo). For claw machines, pool tables, basketball hoops...</li>
<li><strong>Ball Ring / Ball Hole</strong>: a ring with a sensor for each ball size. The opening is really open, and when a ball goes through it the output is 1 for a moment (Wrench: how long) and a light goes on. The Ring is a hoop on a small bracket (a basket, a goal); the Hole is a flat tile with the opening in its middle (a pool pocket, a golf hole). The table, the green and whatever catches the ball are yours to build.</li>
<li><strong>Pool Cue, Putter and Ball Triangle</strong>: three tools on racks of their own, taken with E in flight into the hotbar like the Wrench. Cue and putter: aim at a loose ball and shoot where you face (hold the left button for the power and release, or pull the mouse back for the power and release: <code>[Entertainment] cue_pull_mouse</code>). The triangle racks the nearest balls of one size touching each other where you aim, as often as you like (right click: triangle of 15 / 10 / 6, diamond of 9, line).</li>
<li><strong>Chess Board</strong> (1 m): a whole chess set in one block, with the rules built in. In flight, aim at a piece and click, then click where it goes: only legal moves are made (castling, en passant, promotion to a queen, check, checkmate, draws), the squares a piece may go to light up, and the game is kept with the ship. Hold the action key for a second for a new game. Play alone against the computer: the Wrench sets its level (easy, medium, hard) and its side. Ports: outputs on White's right (TURN, STATE, the last move's FROM and TO column and row, MOVES, REFUSED), inputs on White's left (RESET, a move by its coordinates with FROM/TO column and row and MOVE, BOT for the computer's level). In multiplayer the host keeps the game and the clients play through it. The balls, the rings and the chess board have their own <strong>Entertainment</strong> tab in the inventory.</li>
<li><strong>Arm Bearing</strong>: a Bearing with an arm on top that leans forward or back with its own servo input (up to 90 degrees each way, two limits set in the Wrench) and a head at the tip that turns like a bearing: a shoulder or a knee in one block.</li>
<li><strong>Arm Bearing 3-Axis</strong>: a ball joint on a bearing: the stem leans forward/back and left/right (up to 60 degrees each, two inputs, four limits set in the Wrench, two angle outputs) and the head turns like a bearing. With the SPRING knob on, the whole joint gives in every direction and comes back: an ankle for a mech.</li>
<li><strong>Arm Bearing with Slip Ring</strong> and <strong>Arm Bearing 3-Axis with Slip Ring</strong>: the Arm Bearings with the slip ring of the Bearing with Slip Ring built into their top quarter: the 4 pass-through ports of the base are paired with the 4 ports of the ring, and the ring turns and leans with the head. In the garage the Wrench turns a Bearing, Arm Bearing or Arm Bearing 3-Axis into its version with slip ring and back, keeping its place, settings and cables.</li>
<li><strong>Rubber Tiles, Ramps and Blocks</strong>: the shapes of the MicroFrames plates and ramps and of the 0.5 m frames, in rubber with the grip of the Offroad wheels, for a mech&#x27;s feet or anything that must not slide. Paintable.</li>
<li><strong>Circuit Chip</strong> (experimental): select a circuit with the game&#x27;s selection tool (G) and press K, and the next Circuit Chip you place holds it, at half the weight. Its logic, maths, memory and wireless run inside the chip in flight, a miniature of the circuit stands in its glass case, and <strong>Chip Pins</strong> in the circuit become the chip&#x27;s 4 inputs and 4 outputs. Knobs on its sides turn, move and scale the miniature, a VIEW knob can show only the miniature, and a LOGIC switch makes it pure decoration; aim at a chip and press K to update it from a blueprint, keeping its knobs.</li>
<li><strong>Thrusters</strong>: a force slider for every thruster type (plus a global one) in the settings. With the game&#x27;s H display on in the garage, a panel shows how far each group of thrusters pushes from the centre of mass, which way that turns the ship and how many cm to move them so it flies straight.</li>
<li><strong>Single Cell Battery</strong>, <strong>Mini Solar Panel</strong>, <strong>Mini Electric Thruster</strong> and a <strong>Long Range Transmitter</strong> (no distance limit, channel set by a data input; carries camera video too).</li>
<li><strong>Small blue / green fuel tanks</strong> (1x2x1, 500 fuel).</li>
<li>Wheels, motors, small tanks and the turret seat take only the space of their shape (like the game&#x27;s curved frames), so other parts and cables fit around them.</li>
<li><strong>Mirror with V</strong>: every asymmetric part has a mirrored version; a mirrored bearing turns the other way with the same signal, so the left and right wheels of a mirrored car both push forward.</li>
<li><strong>Ship Share</strong>: send a ship as one .aupship file. Click the share icon on it in the blueprint menu (or press Ctrl+E over it): the file is saved and copied, ready to paste in Discord with Ctrl+V. It carries the blueprint, the knob values and names of its blocks, the key bindings of its seats and your flight settings. Your friend clicks <strong>Import ship</strong> in the blueprint menu and picks it. Nobody&#x27;s settings or ships are overwritten: the imported copy gets its own block ids, and the settings that came with it apply only while that ship is in the garage or flying. Knob values and names now also survive when a blueprint is added to a garage that already has something in it (the game gives its blocks new ids).</li>
<li><strong>Flight settings per ship</strong>: the flight settings in the menu are the ones of the ship in the garage, saved with it; a new ship starts with the defaults (or one set for every ship with [Share] my_settings_for_every_ship). With [Physics] auto_size the mod sizes its own forces (joints, Reaction Wheel, Stabilizer) for the ship&#x27;s mass, so a small ship and a giant one both work without touching the numbers.</li>
<li>Works with blueprints, time rewind and the game&#x27;s seat key bindings. Settings in the game&#x27;s options menu with Mod Menu, including extra inventory amounts for any block (other mods&#x27; blocks too).</li>
</ul>
<h3>Requirements</h3>
<ul>
<li>BepInEx 6.0.0-be.788 (IL2CPP, Windows x64)</li>
<li>BepInEx Interop Patcher (by CohoJET, on Nexus Mods)</li>
<li>Components Framework (by CohoJET, on Nexus Mods)</li>
<li>Mod Menu (optional: rebind this mod&#x27;s keys and change its settings in the game&#x27;s options menu)</li>
</ul>
<p>Tested on the Steam version of Approximately Up on 17 December 2026 (update 1.0.327).</p>
<h3>Modding practice</h3>
<p>No game files are redistributed. The archive contains only the mod&#x27;s own code (and, for Crap Mechanics, its own meshes, icons and the asset bundle built with the official Modkit). Meshes, materials and fonts from the game are linked at run time by name; nothing is copied out of the game.</p>
<p>Install and uninstall by adding or removing the mod&#x27;s folder under BepInEx/plugins. Settings live in BepInEx/config and in the folder itself; blueprints and saves are never modified by the mod.</p>
<p>Please do not re-upload the archive elsewhere; link to the Nexus page instead.</p>
<p>A few parts (the small fuel tanks, the turret seat, the Shaft Transmitter, the Long Range Transmitter, the Mini Electric Thruster, the Mini Solar Panel and the Drive Shaft cable) are set up as Modkit copies of the game&#x27;s own parts with changed sizes and numbers; their prefab definitions are therefore derived from the game; only the generated bundle ships. Everything else is modelled from scratch.</p>
<h3>Shout outs</h3>
<ul>
<li><strong>CohoJET</strong> for the BepInEx Interop Patcher and the Components Framework, which made modding this game possible.</li>
<li>The <strong>BepInEx</strong> and <strong>Il2CppInterop</strong> teams.</li>
<li><strong>MicroFrames</strong> by CohoJET, which I&#x27;ve been loving to build with: the tiny frames are perfect for fitting mechanisms in tight spots.</li>
<li><strong>Approximately Games</strong> for Approximately Up.</li>
</ul>
<h3>Other mods I'm working on</h3>
<ul>
<li><strong>Replay mod</strong>: Record your adventures and replay it after.</li>
<li><strong>Mod menu</strong>: Adds a menu tab for configuring your mods.</li>
<li><strong>Extended Controller Support</strong>: Adds support for gaming controllers with a bunch of functionalities.</li>
<li><strong>Camera 3P</strong>: Adds a different POV for the player (like minecraft F5).</li>
<li><strong>Quick Start</strong>: Skips the main menu and the planet selection, going straight to the last saved location.</li>
<li><strong>Time Rewind Binds</strong>: Adds configurable keybinds to Pause, Accelerate time and the Time Rewind panel buttons.</li>
<li><strong>Clip Weld Unpatch</strong>: Brings clip welding back: place components overlapping in the garage (F7 turns it on and off).</li>
</ul>
```

</details>

# Details
A mod for **Approximately Up** (BepInEx 6 IL2CPP) that adds pistons, bearings, electric and fuel motors, wheels, pedals, a steering
wheel, a turret seat, a recoupler, a beacon and fuel tanks: everything you need to build working cars, rovers, cranes and turrets.
All blocks live in the **Mechanics** tab of the inventory and are always unlocked. Version **0.43.0**, by Andre + Claude.



## Blocks

| Block | What it does |
|---|---|
| **Piston** / **Mini Piston** | Pushes the block on its top face up to 8 m (Mini: 0.25 m block, up to 4 m, a quarter of the force), proportional to the signal (0..1); with a **Piston End** on its axis the stroke is the distance to it and the rod is born extended. The old Piston 2 / 4 / 8 still work in old blueprints (hidden from the inventory). Power: 2.5 P/s per meter of stroke while moving; without power it holds its position. Status LED: green = pushing, yellow = guided (closes a ring of joints), red = welded. |
| **Piston End** | 0.25 m block that marks where a Piston ends. Glues on all 6 faces; place it on the piston's axis (any distance up to the piston's maximum, on the garage grid), attached to what the piston will push. The piece attached to it is separate in the garage (the garage bot flags it; that is expected). |
| **Mini Bearing** / **Mini Gyro Bearing** | 0.25 m versions with a single untyped input in the middle of the bottom face and a quarter of the force. Spring in the Wrench, like the Bearing's. |
| **Bearing** | The top face spins around the axis. Its 4 ports have no type (like the Frame Quarter with Ports): a **Drive Shaft** from a Motor = **motor** (speed and direction from the motor's signal, 0 brakes); a **data** cable (knob, lever, steering wheel) = **servo** (−1..1 → −45°..45° by default, each side set by its own knob; car steering). Both wired: the shaft drives while it turns, and the servo takes over when the shaft is at 0. Nothing wired = spins freely. |
| **Small / Medium / Large Motor** (electric) | Input −1..1, **shaft output**: a Drive Shaft to a Bearing, or to a Differential for several. Uses up to 7 / 28 / 70 P/s. Without power the bearings spin freely. The 4th (yellow) port is a mechanical brake that locks all wheels of the vehicle. |
| **Fuel Motor Small / Medium / Large** | Like the electric one, 50% stronger. Takes fuel through the pipe connection (same face as the ports, bottom corner), burns up to 0.85/s at signal 1 and accepts any mix (the force follows the mix efficiency). Uses 5 P/s of power while turning. Without fuel it brakes. |
| **Drive Shaft** | A cable (placed like the game's cables, iron colored) that only connects shaft ports: motor output, bearing ports, Differential and Shaft Reverser. It carries force, not a value. The game's own plasma cable does not transmit (the log warns). |
| **Differential** | 2×2×2. 4 shaft inputs (orange) on one face, 4 outputs (purple) on the other. Motors on the inputs add up (force summed, speed and signal averaged by force); the total is split among every bearing reached. A shaft that goes into an output does not transmit. Motors turning against each other lock their bearings (red LED on the bearing). |
| **Shaft Reverser** | 2×2×1, like the game's math blocks. Reverse gear: the bearings after it turn the other way (+1 becomes −1). |
| (shaft ports) | Orange = shaft input, purple = shaft output, half and half = both (Shaft Transmitter). |
| **Shaft Transmitter** | 2×2×2, the game's Wireless Transmitter for shafts (same lever and channel number, iron colored). A Drive Shaft that goes into one comes out of every other Shaft Transmitter on the same channel, on any vehicle — for wheels on a steering knuckle or a suspension, where a cable can't cross the joint. Its channels are separate from the data transmitters'. |
| **Single Cell Battery** | 2×4×2: one cell of the game's small rechargeable battery (500 P, a quarter of it), with the game's charge bar. |
| **Mini Electric Thruster** | The game's small electric thruster at half size (0.5 × 1 × 0.5): a quarter of the force and power use, same glow/flame/reverse button. |
| **Long Range Transmitter** | Wireless data with no distance limit. 2 ports: signal (wire it to an output to send, to an input to receive) and channel (data input, can change during the simulation; the screen shows it). Own channels. |
| **Small Blue / Green Tank** | 1×2×1 m, 500 fuel, comes full. Valve, gauge and fuel-level data output, like the game's tanks. |
| **Sports / Offroad Wheels (Small / Medium / Large)** | 1 / 1.5 / 2 m wheels to put on top of a Bearing. Sports = light, friction 1.5; Offroad = heavier, friction 2.2. |
| **Rail Wheel** | 0.5 m cube, 12 kg: a steel wheel 37.5 cm long, tread 32 cm, flanges 50 cm (9 cm deep), 29 cm between them for a 25 cm rail (2 MicroFrame cells). Goes on top of a Bearing like the other wheels; glues by the inner side. |
| **Wrench** | Inventory tool (no block): aim at a block of the mod or a logic / math / electronics block of the game — its knobs and switches show in the upper right corner; right click opens its settings panel. Settings = the model's knobs and switches (the same values: turning one turns the other); Advanced = settings kept with the block in `knobs.txt` (Ship Share carries them). Default / Copy / Paste / Paste all (confirm, then undo for 20 s). Mouse wheel / arrows change the value under the mouse (Shift x10, Ctrl x0.1). Debug group (flight, host): override any data input with a number, every tick, and see every output (temporary). Circuit Chip: collision box (block, MicroFrame, custom X/Y/Z, none). |
| **Wrench Rack** | 0.25 x 0.125 x 0.75 plate, 2 kg, glues by its bottom face, with a Wrench on it: in flight tap E to take the Wrench into the hotbar, tap E on the empty rack to put it back (like the Phone Dock). |
| **Pedals** | Two floor pedals in one block with one output: left = −1, right = +1, none = 0. |
| **Steering Wheel** | Works like a Horizontal Joystick (−1..1, springs back to the middle); wire it to bearings in servo mode. |
| **Turret Seat** | Sit down and aim with the mouse: everything glued to its 4 plates turns with your view (up to a full circle sideways and 135° up or down; the 3 knobs on the front of the base set each limit, by default free / 135° up / 30° down, also when the whole ship turns), no bearings needed. Two outputs on the front corner give the left / right mouse buttons (1 while held). The cursor key (Left Ctrl by default) shows/hides the cursor. |
| **Pilot Seat** | The game's seat (1×2×1) with 4 outputs on the front of its base: mouse yaw, mouse pitch, button 1, button 2. Angle mode: the mouse adds degrees (the Turret Seat's sensitivity) up to ± the knob's range and the output is that angle over the range (−1..1). Speed mode: the mouse's speed over the knob's value in °/s. The range knobs go from 10 to 180°. The armrest buttons are the game's buttons (bind them from the seat); `[Pilot Seat] mouse_buttons` makes the mouse buttons press them too; the Wrench makes each button a switch (each press turns its output on or off). Nothing on the seat moves. |
| **Gyroscope** | 0.5 × 0.25 × 0.5, 0.5 P/s. Front, bottom row: pitch, roll, yaw (degrees) and the RESET input; top row: their speeds (°/s) and the MODE input; power at the back. Axes: the arrow on top is forward, up is up. MODE below 0.5 = gravity reference, 0.5 or more = free; RESET (a signal above 0.5) takes the current pose as the reference, which is also taken at launch. Knobs on top: MOUNT (6 ways to mount it) and yaw / pitch / roll offsets (5° steps). On top, a live attitude display: the horizon turns with the roll and slides with the pitch, the orange mark turns with the yaw. |
| **Reaction Wheel** | 0.5 × 0.125 × 0.5 plate. Front edge: inputs pitch / yaw / roll (−1..1 of the torque, the block's own axes like the Gyroscope) and the output = how full the flywheel is (−1..1); power on the back edge. The flywheel on top spins as fast as it is full. Defaults: 20000 N·m (enough for a 7000 kg mech), 200000 N·m·s per axis, 10 P/s at full torque (`[Reaction Wheel]`). |
| **Suspension** | 0.5 × 1 × 0.5 (4x8x4), 40 kg: a tall spring around a damper. The base glues at the bottom, the top face is loose (like the piston): what is glued on top rides on the spring, 30 cm down / 3 cm up. Knob = stiffness (0.8–6 Hz: the same sag under any load). `[Suspension] damping`. |
| **Stabilizer** | 1.5 × 0.75 × 1.5 (12x6x12), 700 kg. Front edge: STRENGTH input (0..1, none = full), EFFORT output (0..1), power. Keeps its part's top up against the local gravity (pitch and roll; the heading stays free), up to `[Stabilizer] torque` × (gravity / 9.81, at most 1.5); `[Stabilizer] power` P/s at full torque, a tenth to keep the field up. |
| **Arm Bearing** | 4x4x4. A Bearing (same base, ports, knobs and switches) with an arm on top: the arm leans toward the knobs' face with a signal up to +1 (to the MAX knob) and the other way down to -1 (to the MIN knob), 0 to 90° each, 45° by default, upright at 0. Arm input and arm angle output on the base, +X face, bottom row (middle cells); the head at the tip turns like a bearing's top and takes motor, servo, side input and pass-through ports. |
| **Arm Bearing 3-Axis** | 4x4x4, 50 kg. The Bearing's base with a ball on top: the stem leans forward/back (input 1, angle output 2, +X face bottom row) and left/right (input 3, output 4, underneath by the +Z edge), up to 60 degrees each; the head at its tip turns like a Bearing. SPRING knob: the head's turn and both leans become a spring around the commanded pose. Normal + M. |
| **Arm Bearing with Slip Ring** / **Arm Bearing 3-Axis with Slip Ring** | 4x4x4, 49 / 54 kg. The Arm Bearings with the ring plate of the Bearing with Slip Ring in their top quarter. Ports in order: the stem's, the Bearing's 4 inputs and 4 pass-through, the 4 ring ports (on the plate, 1-2 on -X, 3-4 on +X), the angle output and the side input; pass-through 1 pairs with ring port 1, and so on. The ring turns and leans with the head. The Wrench's "Add a slip ring" / "Remove the slip ring" button (garage) swaps a Bearing / Arm Bearing / Arm Bearing 3-Axis for its pair in place. Normal + M. |
| **Mini Stabilizer** | 0.75 × 0.375 × 0.75 (6x3x6), 90 kg: the Stabilizer at half size, a quarter of its torque and power. Both have PITCH / ROLL target and HEADING inputs and a HOLD HEADING switch on the -Z face (`[Stabilizer] target_angle`, `turn_speed`). Wrench: **Power level** 0.1–100 on each block, multiplies its torque (the power asked goes with the square root, never above what the power cable takes). |
| **Gravity Generator** | 1 × 0.75 × 1 (8x6x8), 250 kg. Ports: AREA (longest side in metres, 0 = off), GRAVITY (m/s², negative = the other way), field output, power. Wrench: X, Y, Z 0.5–30 m, gravity 0–50 m/s², direction, offset of the box, take out the planet's gravity or add to it, when the edges are drawn. Power = `[Gravity Generator] power_per_m3` (0.25) × volume × gravity / 9.81; on a planet, holding its gravity back costs at least as much as that gravity; never more than `max_power` (150 P/s, what one power cable takes). |
| **Tiny / Small / Medium / Large Ball** | 0.125 / 0.25 / 0.5 / 1 m; 0.3 / 2 / 10 / 40 kg by default (Wrench: 0.02–5000). Rolling friction: stays put on slopes up to 2° (Wrench: 0–30°). Bounce (walls, other balls) and Floor bounce apart in the Wrench. Wrench: look (pool ball, football, basketball). Sphere collider; their only glue (a small square under them) is released at the launch. Bounce and grip count from the next launch, the rest right away. |
| **Ball Ring Tiny / Small / Medium / Large** | A ring on a bracket, 0.125 thick: opening 0.22 / 0.44 / 0.9 / 1.4 m for the 0.125 / 0.25 / 0.5 / 1 m ball; 1 / 3 / 8 / 15 kg. Glues by the back of the bracket; the port (BALL, out) is under the bracket. Output 1 for a moment when a ball's centre goes through the opening, from either side (Wrench: signal length, 0.05–10 s). Colliders: the ring itself. |
| **Ball Hole Tiny / Small / Medium / Large** | A tile 0.5 / 0.75 / 1.25 / 1.75 m square, 0.125 thick, with the same openings; 5 / 15 / 40 / 80 kg. Glues by its four sides and bottom; the port (BALL, out) is on the -Z side. Same sensor and setting. |
| **Pool Cue Rack / Putter Rack / Ball Triangle Rack** | Plates 0.25 × 0.125 × 1.5 / 0.25 × 0.125 × 1 / 0.75 × 0.125 × 0.75, glued by the bottom. The tool on it is taken with a tap of E in flight (hotbar) and put back the same way. `[Entertainment]`: `cue_pull_mouse`, `cue_speed`, `putter_speed`, `cue_charge_time`, `cue_reach`, `triangle_shape`, `triangle_radius`. In multiplayer a client's shot, rack, picked-up ball and chess move are sent to the host, which makes them (both need the same version of the mod). |
| **Chess Board** | 1 m square (squares of 11 cm), 10 kg. Glues by its bottom and sides. Outputs on the +X side, to the right of White: TURN (0 white, 1 black), STATE (0 playing, 1 check, 2 checkmate, 3 draw), FROM COLUMN, FROM ROW, TO COLUMN, TO ROW of the last move (1 to 8, 0 = none yet), MOVES (moves made in this game), REFUSED (1 for half a second after a MOVE that was not legal). Inputs on the -X side: RESET, FROM COLUMN, FROM ROW, TO COLUMN, TO ROW (1 to 8), MOVE (a signal makes that move for the side to move), BOT (0 no computer, 1 easy, 2 medium, 3 hard; connected, it rules over the Wrench). Wrench: Computer (nobody / easy / medium / hard), Computer plays (Black / White). The pieces are drawn by the mod and do not collide. |
| **Rubber Tile / Ramp / Block** | 15 shapes: plates 1x1 to 4x4 cells (0.125 thick), micro ramps 1x1 / 1x2 / 1x4, and 0.5 m blocks and ramps 8x8x4 / 4x8x4 / 4x4x4. Rubber with the Offroad wheels' grip (`[Rubber] tile_friction`); weighs what the frame of the same shape weighs; paintable. |
| **Circuit Chip** (experimental) | 0.5 m glass case. Select a circuit with G and press K (`[Chip] make_key`): the next chip placed holds it (file `config/CrapMechanics/chips/<id>.chip`) and weighs half of it; aim at a placed chip and press K to update it (from a circuit waiting, or from a blueprint: K over it in the blueprint menu), its knobs stay. In flight (host) its Constant, Condition, gates and maths, Accumulator, Memory, Delay, Differentiator, Remapper, Fader, Threshold, Round, Data Hub and Wireless blocks run inside; the rest is only drawn in the miniature. 4 data inputs (back), 4 outputs (front). On the model: the LOGIC switch and the VIEW knob (normal / base only / miniature only); in the Wrench: the miniature's YAW, PITCH, ROLL, X, Y, Z and SCALE (`[Chip] mini_scale_min`, `mini_scale_max`, `mini_cables`, `mini_max_blocks`) and the chip's collision box. |
| **Chip Pin** / **Chip Pin (power)** | One cell, a knob on top. A data pin with number N: fed by the circuit = the chip's output N; feeding the circuit = the chip's input N. The power pin only marks where power arrives (POWER 1 / 2). |
| **Recoupler** | The opposite of the decoupler: with signal ≥ 0.5, if it is touching (within 0.5 m and 30°) the face of a Decoupler that has already fired, it pulls the piece into place and merges both parts again (the decoupler works again afterwards). |
| **Beacon** | Shows on every Radar with its own icon, in real time, while powered (5 P/s). Its knob picks the icon — signal waves, car or ship — and the small display shows it. Hides from the radar of its own vehicle. |
| **Rubber Seal 4/4 · 2/4 · 1/4 · Corner** | 1 m / 0.5 m / 0.25 m long, 0.25 × 0.25 cross-section (like the game's pipes), plus a 0.25 m corner. Seals the gap a room still has after the blocks are in place: the lip sticks out 3 cm past the face and is soft (blocks the air, pushes nothing), so a gate can close over it. The straight pieces glue by their back face, the corners by their two walls. All paintable. |
| **Mini Rubber Seal 4/4 · 2/4 · 1/4 · Corner** | The same in the MicroFrames grid: 0.5 m / 0.25 m / 0.125 m long, 0.125 × 0.125, 2 cm lip, and a 0.125 m corner. |
| **Remote Computer** | 0.5 × 1.25 × 0.75 m, 2 P/s. Front: power, status LED and the channel display (0..99). Back: 10 rows, each with a data port, a channel display and 4 switches — DESTINATION (cable / cable + channel), TYPE (button / switch), VALUE (0..1 / x..y) and DIRECTION (output / input). An input row shows on the phone the value arriving by cable or on its channel. Aim at a row (or at the front display) and press **E** to name it. |
| **Phone Dock** | 0.25 m wireless charger with a phone on it, no power needed. Tap **E** for the app on the dock, hold **E** to take the phone in your hand (a hotbar like the game's appears). The app shows the 10 rows of the nearest computer on the chosen channel, 1..0 as shortcuts, and x / y typed on a keypad. Every computer on that channel within 2000 m obeys. |
| **Bearing with Slip Ring** | A Bearing whose top row is a slip ring: the 4 pass-through ports of the base are paired with the 4 ports of the ring (1 with 1...), with nothing to assemble. The ring, its plugs and the cables plugged into it turn with the piece on top (`[Slip Ring] embedded_ring_turns = false` draws the ring still). Known: in flight the cable plugged into a ring port is drawn broken at the port; it still carries. |
| (bonus) | `[Bonus] extra_blocks` gives an extra inventory amount to any block, by name or by whole category. |

Most blocks have a mirrored version (press **V** in the garage), so the left and right wheels of a mirrored car both push forward.

## How the physics works (summary)

- In the simulation, the top face of a piston/bearing is released like a decoupler, and the mod connects the two parts with a Unity
  Physics joint (piston = position motor + 4 rails; bearing = hinge + 2 support points on the axis; motor/servo = velocity motor).
- **Staggered start**: everything spawns locked; after `soft_start` the joints are unlocked one at a time (`start_stagger`): first the
  bearings attached to the chassis, then the ones above them (wheel on the steering knuckle), on the same level the lightest first;
  pistons last.
- At start a wheel doesn't collide with the parts above it in the bearing chain (steering wheel vs. chassis); collision comes back
  `Wheel.no_collision_at_start` seconds later.
- The servo is implemented by the mod (the Unity Physics angle motor made a full turn when the rotation came with the opposite sign).
- When the game rebuilds the parts (decoupler, breakage), the joint is recreated in the same frame, in the same pose.
- Parts are linked as a tree: each part is attached to the base by ONE path of joints. A piston/bearing that would close a ring of
  joints stays welded or runs free/guided, and the log says why.
- **Turret link**: a structure attached to 2+ faces of the turret (plate+plate, plate+base, 3, 4…) becomes a *link*: it turns with
  the turret, but with normal inertia and limited acceleration (`Turret Seat.link_acceleration`, °/s²), so it doesn't explode when a
  wheel touches the ground. A plate on its own (one face) works as before. If the base and the plates are on the SAME structure and
  the base has nothing else, the whole ship turns with the aim.

## Ship Share (0.31.40)

- **Export**: open the blueprint menu and click the share icon in the corner of a ship (or point at it and press `Ctrl+E`, `[Share] export_key`). `<name>.aupship` is written to `Documents/Crap Mechanics Workshop/Exported` (another folder with `[Share] folder`) and put in the clipboard: Ctrl+V in Discord attaches it. It is a zip with `ship.bp`, `ship.bpmeta`, `ship.bpex` (when the ship has extra data) `crapmech.json` and `seats/*.seat`: the knob values and Remote Computer names of that ship's blocks, the key bindings of its seats (the game keeps them outside the blueprint, in `SeatKeyBindings`), the flight settings, and the list of mods the sender had.
- **Import**: click **Import ship** (next to the Workshop button) and pick the files (the window opens in Downloads), or put `.aupship` files in `Documents/Crap Mechanics Workshop/Inbox` (imported every 3 s, then moved to `Inbox/Imported`, or `Inbox/Failed` + a `.txt` with the reason). The ship appears in the blueprint menu folder **Crap Mechanics: Workshop**; an open menu refreshes itself.
- **Nothing of yours is replaced**: every block of the imported copy gets a new id (the game keeps the ids when you save a ship again, and the mod keeps knob values and names by id), so the copy's knobs and names are its own.
- **Flight settings**: only the sections that change how the ship's blocks behave travel (Thrusters, Physics, Piston, motors, Bearing, Wheel, Recoupler, Slip Ring, Signal, Cheats, and `Turret Seat` whole_until_aimed / mass_factor_max / gain / max_speed / link_acceleration / infinite_inertia, `Beacon` power, `Remote Computer` power / range_m / wireless_send_ticks, `Air` frame_seam_like_game). They are kept in `config/CrapMechanics/ships/<id>.txt` and are in effect only while that ship (or one saved from it) is in the garage or flying. Your `.cfg` is never written. `[Share] use_ship_settings = false` = always your settings; delete the profile file to fly that ship with yours.

## Mark error (debug)

Set `Debug.mark_error_key` (e.g. `F8`; off by default) or bind it in the options menu. When you see something wrong, press it: the log
gets a line `===== ERROR MARK #n — mark key pressed at HH:MM:SS.mmm =====` with the state of every joint, motor (fuel included),
recoupler and beacon, and a screenshot goes to `logs/marks/`. A small window opens so you can write what happened, with a "Send with
screenshot" checkbox (Ctrl+Enter sends, Esc cancels; an unchecked screenshot is moved to `logs/_old`).

## Logs

`BepInEx/plugins/CrapMechanics/logs/session-YYYYMMDD-HHMMSS.log`: one per session, with everything that goes through BepInEx. The 5 most
recent are kept; older ones are moved to `logs/_old` (nothing is deleted).

## Config (`BepInEx/config/com.approximatelyup.mods.crapmechanics.cfg`)

Since 0.13.0 the sections and keys are in English. Values from older (Portuguese) configs are carried over automatically on the
first launch. Up to 0.26.x the file was `com.approximatelyup.mods.mecanica.cfg` and the knob values were in `config/Mecanica/knobs.txt`:
0.27.0 copies both to the new names on its first launch (`config/CrapMechanics/knobs.txt`) and leaves the old files in place.

- `General`: `enabled`, `detailed_log`.
- `Piston`: `speed` (m/s), `max_impulse`, `power_per_meter_v2`, `rails`, `rails_per_meter`, `max_tilt`, `snap_back`, `collide_with_load`,
  `whole_until_moved`, `mass_ratio_max`.
- `Small Motor` / `Medium Motor` / `Large Motor`: `max_speed`, `max_impulse`, `power`.
- `Small Fuel Motor` / `Medium Fuel Motor` / `Large Fuel Motor`: `max_speed`, `max_impulse`. `Fuel Motor`: `fuel_per_second`, `power`.
- `Motor`: `ramp`, `brake_factor`, `force_pool` (4 = each motor's force, split among the bearings it drives).
- `Bearing`: `servo_impulse`, `servo_degrees`, `servo_speed`, `servo_gain`, `servo_tip_speed`, `servo_invert`, `extra_support`.
- `Wheel`: `friction`, `offroad_friction`, `no_collision_at_start`.
- `Physics`: `auto_size` (the mod sizes its own forces for the ship's mass; only settings still at their default), `rigid_joints`, `zero_gravity_on_launch`, `soft_start`, `start_stagger`, `fit_wait`, `solver_iterations`,
  `solver_iterations_rigid`, `solver_iterations_moving`, `base_reinforcement`.
- `Suspension`: `damping`, `free_tip`. `Stabilizer`: `torque`, `power`, `full_at`, `target_angle`, `turn_speed`.
- `Rubber`: `tile_friction` (the Rubber Tiles' grip; 2.2 = the Offroad wheels).
- `Chip`: `make_key` (K: turns the blocks selected with G into a circuit for the next Circuit Chip placed; aimed at a chip, updates it), `mini_scale_min`, `mini_scale_max`, `mini_cables`.
- `Turret Seat`: `sensitivity`, `gain`, `max_speed`, `link_acceleration`, `seat_mode` (`cockpit` / `A` / `B`),
  `seat_offset`, `player_position_b`, `view_position_a`, `view_a_rotates`, `infinite_inertia`, `camera`, `cursor_key`, `bindings_reach`,
  `whole_until_aimed`.
- `Recoupler`: `tolerance`, `max_angle`, `pull_time`, `merge`.
- `Beacon`: `power`, `hide_within`, `hide_on_own_vehicle` (false = also shows on your own vehicle's radar), `icon`, `icon_slot` (preferred slot),
  `keep_simulated_far`.
- `Seat`: `bindings_reach` (how far the key bindings of the game's normal seat reach).
- `Signal`: `fix_stuck_ports`.
- `Bonus`: `extra_blocks` — extra inventory amount of any block, as `name=amount` separated by commas. The amount is **added** to what the
  game gives. A name can be:
  - a block: `SC_FrameAA=400` (other mods' blocks too; the pre-0.27.0 names of this mod's blocks are accepted)
  - the name the inventory shows: `Power Router=5`
  - a **group of the game**, which gives the amount to *every* block in it: `Frame=400` (or `group:Frame=400`), and the same for `Glass`,
    `Pipe`, `Nanopipe`, `Nanoframe`, `Label`, `MathBlock`, `DigitalOrAnalogMeter`, `BasicControllers` (buttons, switches, knobs and joysticks)
  - an inventory tab, with the `tab:` prefix: `tab:Electronics=50`

  A group and an inventory tab with the same name are **not** the same list: group `Frame` is the 37 normal frames (and `Glass` the 23
  normal glasses), while tab `Frame` also holds the nanoframes and the micro frames, and tab `Glass` the nano glasses.

  A later entry wins over an earlier one, so `Frame=400, SC_FrameAA=5000` gives 400 to every frame and 5000 to that one. A block that is
  still locked is skipped (the log says so). **`config/CrapMechanics/blocks.txt`**, written at every start, lists every block the game
  registered with its group, its tabs and the amount the game gives — that file is where to read the names for this setting.
- `Air`: `sound_sees_small_blocks` (the game's sound sees your small blocks and the parts on joints), `sound_cells_settle`
  (a sound cell that stopped changing goes back to still, so the game does less work), `frame_seam_like_game` (closed MicroFrame faces
  close their seams the way the game's frames do).
- `Remote Computer`: `power`, `range_m`, `wireless_send_ticks`, `long_press_s` (how long E takes the phone), `hand_3d`, `hand_low`
  (how low the phone sits in your hand), `hotbar_game_look`.
- `Cheats`: `rubber_seal_solid_percent` — how much of each Rubber Seal pushes things (100 = the honest seal). It says it is a cheat.
- `Slip Ring`: `grow_circuit_list` (on: a circuit whose list of components is already full gets room for the power bridge, the way the
  game makes room when it adds a part; off: that circuit's slip rings carry no power and the log says which), `embedded_ring_turns`.
- `Multiplayer`: `host_only` (the server runs the mod's physics; clients only draw), `break_on_client`, `ring_on_client`,
  `fake_client`, `net_log` (debug), `test_loopback` (test the turret seat's network path in a solo game). See *Multiplayer*.
- `Debug`: `mark_error_key`, `turret_adjust_numpad`, `trace`, `flight_trace` (log only: the `trace:` lines described in *Logs*), `thrust_balance_on_h` (the thrust balance panel in the garage).

Changes made in the options menu ("Mod settings", with Mod Menu) apply immediately.

## Building

- Plugin: `Plugin/CrapMechanics.csproj` (Modkit format; in the Modkit workspace the mod lives in `Assets/Mods/CrapMechanics`).
  `dotnet build CrapMechanics.csproj -c Release -p:ModkitGameDir="...\Approximately Up" -p:CFDir=<folder with ComponentsFramework.dll>`.
- Prefabs: `python3 gen_prefabs.py <Content/Prefabs> <workspace>/Assets/Game/GameObject` (generated YAML; the tanks are copies of the
  game's `SC_GreenTank`). Then, in the Modkit's Unity editor: **Modkit > Mods > Build (+ Deploy)** to produce the AssetBundle.
- Nothing from the Modkit workspace (derived from the game) is published.

## Multiplayer (0.28.0, experimental)

Everyone in the game needs the same version of Crap Mechanics (the log compares them when a player joins). The game always hosts,
even alone (so friends can join): the rules below apply only while another player is in the game, or when you join someone else's. The game is not lockstep:
the server owns the parts and sends their poses to the clients. So:

- The **server** runs everything the mod does to physics: splitting the ship at launch, the joints, motors, pistons, bearings, brakes,
  the Turret Seat, the Recoupler and the knob values saved in `knobs.txt`.
- A **client** never touches physics or the game's joints. It draws the mod's parts from the poses the server sends (piston rods and
  heads, the bearing's angle output, the Turret Seat's seat and rings) and its knob changes reach the server through the game itself.
- The **Turret Seat** of a player sitting on a client: the client adds that player's mouse to the aim and sends it to the server over
  the mod's own channel (Steam networking messages, channel 7741, separate from the game's connection); the server turns the turret.
- Where the mod's parts are: the game sends a part again only after it moved 0.2 m or turned 12.6 degrees, too coarse for a ball or
  the top of a bearing. The server tells the clients over the mod's channel, 20 times a second while they move, where the loose
  balls are and where each part behind a piston or a bearing is relative to the part on the other side of that joint; a client puts
  them there every tick and every frame (`[Multiplayer] client_follow`, on by default). On a client the balls collide with nothing
  and the parts joined by the mod's joints do not collide with each other.
- The settings the blocks keep (the Wrench's values, the chess position, the look of a ball) are the server's: it tells them to every
  client when it joins and when they change. A client keeps them in memory only and its Wrench shows them read only.
- The **Recoupler** only locks on a network (merging two parts is not something the game sends to the other players).
- Parts farther than 100 km follow the game's own rule on a network (the beacon exemption only works in a solo game).
- Replay Mod 0.10.0+ does not freeze the world during playback on a network, and the mod keeps running meanwhile.

Test settings: `[Multiplayer] test_loopback` (solo game: the Turret Seat aim goes through the network message path and comes back as if
another player had sent it), `fake_client` (solo game: this machine behaves like a client, nothing of the mod moves) and `net_log`
(every message of the mod's channel in the log). If on a client the top of a piston or bearing jumps or stays stuck to its base, try
`break_on_client = true` on that client and report what changed.

## Old blueprints and part names (0.27.0)

Up to 0.26.x some parts had Portuguese prefab names; 0.27.0 renamed them (the mirrored `... M` versions too):

| Before 0.27.0 | From 0.27.0 |
|---|---|
| `SC_Pistao` | `SC_Piston` |
| `SC_MiniPistao` | `SC_MiniPiston` |
| `SC_PistaoFim` | `SC_PistonEnd` |
| `SC_MiniPistaoFim` | `SC_MiniPistonEnd` |
| `SC_MotorP / M / G` | `SC_MotorSmall / Medium / Large` |
| `SC_MotorCombP / M / G` | `SC_MotorFuelSmall / Medium / Large` |
| `SC_RodaSportsP / M / G` | `SC_WheelSportsSmall / Medium / Large` |
| `SC_RodaOffroadP / M / G` | `SC_WheelOffroadSmall / Medium / Large` |
| `SC_Volante` | `SC_SteeringWheel` |
| `SC_TanqueAzul` | `SC_TankSmallBlue` |
| `SC_TanqueVerde` | `SC_TankSmallGreen` |

A blueprint stores each part by the hash of its prefab name. When the game starts, before it reads any blueprint, the mod goes through the
`.bp` files of the game's blueprint folder (subfolders too) and swaps the old hashes for the new ones; each changed file is copied to
`<name>.bp.bak-0.27` first (the log says `old prefab names: <file> — N part(s) renamed` and, at the end, how many were converted). A file
that doesn't follow the format to the last byte is left alone. A converted file has no old name left, so later starts only read it.

Offline converter, for blueprints kept somewhere else (a copy, a download) or to convert a folder by hand:

1. Start the game once with 0.27.0: it writes `BepInEx/config/CrapMechanics/prefab-renames.txt` (both names and both hashes of every
   renamed part, as the game computes them).
2. Close the game and, in the game folder, run
   `python BepInEx/plugins/CrapMechanics/bp_convert.py BepInEx/config/CrapMechanics/prefab-renames.txt --dry-run`
   to see what would change, then the same without `--dry-run` to convert. With no blueprint path it converts the game's blueprint folder
   (`%USERPROFILE%/AppData/LocalLow/ApproximatelyGames/ApproximatelyUp/Blueprints`); pass `.bp` files or folders to pick others.
   Each changed file is copied to `<name>.bp.bak-0.27` first, and a file it doesn't fully understand is left alone.

## Changelog
- 0.43.0: **Gravity Generator** and **Balls** in four sizes; the force of thrusters in the Wrench (this one, every one of its type, all of them); a copy made with the selection tool (G) keeps the mod's settings; right click + drag looks around with the Wrench's panel open; Pilot Seat buttons as switches; spring on the Mini Bearings; **Chess Board** with the rules; a 12.5 cm ball, real rolling friction on the balls, **Ball Rings** and **Ball Holes** with a sensor for every ball size; a power level for each Stabilizer in the Wrench; **Pool Cue**, **Putter** and **Ball Triangle** on racks, used from the hotbar; Floor bounce apart from Bounce on the balls; an **Entertainment** tab in the inventory for the balls, the rings and the chess board; chess against the computer (easy, medium, hard) and ports for the last move and for playing from logic blocks; **Friction** in the Wrench on every block; the games, the mod's parts and the Wrench's values in multiplayer; the Pilot Seat in fast forward.
- 0.42.6: Start angle "Always" (a signal of 0 holds that angle) and one start angle per axis on the Arm Bearings; Pilot Seat angle or speed per mouse axis; fixes for bearings pushed off their axis at the start of the simulation; Copy / Paste to a mirrored block no longer swaps MAX and MIN.
- 0.42.5: Arm Bearing and Arm Bearing 3-Axis with Slip Ring; a Wrench button that adds or removes a bearing's slip ring in place; K opens the Wrench panel in the garage; a Rigid choice for a bearing's head with no signal; the start angle kept within the servo's range; no more z-fighting on the slip ring disc.
- 0.39.0 to 0.42.3: the **Wrench** (a settings panel for every block of the mod and for the game's logic, math and electronics blocks, with Advanced and Debug groups) and the Wrench Rack; cleaner bearing and chip models; Arm Bearings with a free stem; a Start angle on the bearings; settings saved with the blueprint (`.cmbp`); Circuit Chip collision box; mirrored Bearing / Mini Bearing fix; performance.
- 0.38.22: Arm Bearing 3-Axis, Rail Wheel, a SPRING knob on the bearings, knobs kept when a blueprint is added.
- 0.38.11: Circuit Chip controls (LOGIC, VIEW, angles, place, scale), update a chip from a circuit or a blueprint keeping its knobs, a safer miniature; coin-pattern Rubber Tiles, grooved Rubber Seals.
- 0.38.5: Circuit Chip (experimental) with Chip Pins: a circuit selected with G becomes one block, with a miniature in a glass case, 4 inputs and 4 outputs; a decoration switch.
- 0.37.1: Rubber Tiles, Ramps and Blocks (Offroad grip); Stabilizer PITCH / ROLL target and HEADING inputs and a HOLD HEADING switch; the Arm Bearing's arm turns around the block's middle.
- 0.36.0 / 0.36.1: Arm Bearing; Mini Stabilizer; the Reaction Wheel's switch tooltips in the garage.
- 0.35.0: `[Physics] auto_size`: the mod's forces are sized for the ship's mass.
- 0.34.0: flight settings belong to the ship in the garage (`[Share] my_settings_for_every_ship` for one set for all).
- 0.33.2 / 0.33.3: Gyroscope on a panel with the arrow down; Suspension with nothing on top reacts to what touches its plate; its knob is read in flight.
- 0.33.1: new blocks Suspension (spring + damper) and Stabilizer (keeps its part level against the planet's field); the solver iterations go up while a rigid servo or piston moves (a mech's legs opened under the weight); Ship Share carries the new blocks' settings.
- 0.33.0: every bearing has one more input on its side and an input switch (bottom inputs / side input); the side not in use closes, with a lid, and takes no cable.
- 0.32.10: every bearing has a SPEED knob on its side: that bearing's own servo speed (0 = `[Bearing] servo_speed`, then 0.1 to 10 rad/s).
- 0.32.9: the Mechanics tab of the inventory is grouped by kind (joints, transmission, wheels, seats and controls, sensors, power and radio, others), each group on its own rows (`[General] inventory_groups`).
- 0.32.8: new blocks **Pilot Seat** (the mouse as data signals: yaw / pitch outputs in angle or speed mode, a push button on each armrest), **Gyroscope** (pitch, roll and yaw read straight from the physics, their speeds, a live attitude display, RESET / MODE inputs, mount and offset knobs) and **Reaction Wheel** (turns its part with no thrust through a flywheel that fills up; pitch / yaw hold switches; strong enough by default for a 7000 kg mech); mirrored versions of the three. Bearings get a second knob for the servo's MIN side. Turret Seat: two outputs for the mouse buttons. Knob tooltips update instantly.
- 0.31.41: the Massmeter shows the whole vehicle's mass across the mod's joints (`[Physics] massmeter_whole_vehicle`); a ship with a moving joint keeps each thruster's push on its own piece and runs the stabilisation once for the whole vehicle (`[Physics] thrust_moving_as_one`).
- 0.31.40: **Ship Share**: a ship travels as one `.aupship` file with its knob values, names, seat key bindings and flight settings; import by dropping it in `Documents/Crap Mechanics Workshop/Inbox`. Imported blocks get new ids and the settings apply only to that ship, so nobody's config is overwritten.
- 0.31.39: faster sound sealing after a launch (`[Air] sound_seal_burst_ms`).
- 0.31.38: fixed a ship standing still with its lift thrusters on never leaving the ground (the game's 0/0 in the thrust stabilisation; `[Physics] thrust_zero_divide_fix`).
- 0.31.37: for the game update of 23 November (1.0.323): it split each cable collider in four and every block of the mod failed to start ("Method not found"). The Drive Shaft now takes the game's cable colliders whatever they are called.
- 0.31.36: new block **Bearing with Slip Ring** (and its mirrored version): the 4 pass-through ports of the base are paired with the 4 ports of the built-in ring, and the ring, its plugs and the cables turn with the piece on top (`[Slip Ring] embedded_ring_turns = false` draws the ring still). Mirrored version of the Remote Computer. The in-flight hotbar now has the game's own dark slots. Fixed a wrong size used when the phone in your hand was made.
- 0.31.35: Remote Computer rows can be **inputs**: a 4th switch per row picks OUTPUT or INPUT, and an input row shows on the phone the number arriving by cable or on its channel, in the colour and with the decimals you choose. The channel and every button can be **named** (at the computer with E, or with the pencil on the phone). The mod asks the game far fewer questions per physics tick, and sound cells that stopped changing go back to still (`[Debug] perf_read_cache`, `[Air] sound_cells_settle`).
- 0.31.34: the phone comes **in your hand** (hold E on the dock) with a hotbar in flight, and the phone app also opens in the garage to set what each row starts as. Sound fix: a wall lying near the middle of the game's 0.5 m sound cells (a gate leaf on the MicroFrames grid, layers of rubber) let the sound walk in.
- 0.31.32: new blocks **Remote Computer** and **Phone Dock**: 10 rows of buttons and switches you press from a phone, by cable or on the game's wireless channels, with the standby trick so two computers on the same channel never fight.
- 0.31.31: the game's sound now sees MicroFrames, Rubber Seals, small blocks and the parts on joints (`[Air] sound_sees_small_blocks`): a closed gate finally shuts the thrusters out. The whole Rubber Seal is paintable.
- 0.31.30: new `[Cheats] rubber_seal_solid_percent`: how much of each seal pushes things, so a gate can press into the rubber as if it squeezed (the air is blocked either way). One master switch `[Debug] debug_tools` for every debug line and test.
- 0.31.29: Rubber Seal redone in the sizes of the game's pipes and the MicroFrames (8 pieces); corners glue by their two walls with the lip turned into the opening. Closed MicroFrame faces now close their seams like the game's frames do (`[Air] frame_seam_like_game`).
- 0.31.28: new block **Rubber Seal**, to seal the small gaps of a room.
- 0.31.11: a Long Range Transmitter whose signal cable goes straight into a joint's pass-through port (bearing, piston, turret) works: the game gives that port no direction, so the mod looks across the joint — a monitor over there makes it receive, a camera makes it send — and the slip ring carries the data across; with no slip ring, that port is the joint's own signal input (a servo bearing, a motor, a piston), so the transmitter receives and drives it.
- 0.31.10: a Long Range Transmitter whose signal port gets no direction from the game (red LED, "not wired" in the log) now logs the whole path of its cable: each port, block and type, and where it ends.
- 0.31.9: thrust balance in the garage: with the game's H display on, a panel in the top right corner shows the ship's mass and, for each group of thrusters pushing the same way (up, forward...), how far from the centre of mass its thrust line passes, which way it turns the ship (nose up/down, left/right, roll) and how many cm to move them. `[Debug] thrust_balance_on_h` turns it off.
- 0.31.8: flight trace (`[Debug] flight_trace`, on, log only): every 2 s for the first 3 minutes of each launch, which way the ship turns, the centre of mass with the real and with the physics masses, the thrust and the torque it makes around the real centre of mass, the same with every thruster at its garage pose, and the thrusters off the hull that moved from it.
- 0.31.7: new `[Slip Ring] grow_circuit_list` (on): a circuit whose list of components was full even before the power bridge's one entity now gets a bigger list (with the game's own code, the same that runs when it adds a part), so its slip rings carry power too.
- 0.31.6: several slip rings fed from the same circuit all work at once: each bridge used to add its own entity to the game's component list of the circuit, and that list has a fixed size — with 15 parts of the game in it only one bridge fit, so only one of two rockets on two pistons worked. Now each circuit gets one bridge entity that carries every bridge touching it.
- 0.31.5: power reaches the end of a chain of joints (ship -> piston -> slip ring -> bearing -> slip ring -> ...): the cable between two joints has no circuit of its own in the game, so each bridge in the middle stopped there. The bridge now follows the chain from joint to joint and carries the power from the first real circuit to the last one. A slip ring wired crosswise (power on ring port 1 and joint port 3, the other cables on the other two) now swaps the two ports so both match.
- 0.31.4: power now crosses a chain of joints (piston -> bearing -> bearing ...): the slip ring only took a cable as power when the port at its far end was a power port, and inside a chain that far end is the next joint's pass-through port, so the wings' cameras lived on their solar panels alone. New `[Thrusters] reinforce_joints` (on): while a thruster multiplier above 1 is in use, the game's joints are that much stronger (x3 thrust = x3 strength), so a ship pushed harder doesn't tear itself apart; off = the game's own strength.
- 0.31.3: pressing G in the garage closed the game since its 1.0.300 update. The update moved a field of the game's garage data and the mod still read it at the old place, so in edit mode it followed a value that is not a pointer. The mod now finds the fields it reads by name in the game's own definitions, so a game update that moves them doesn't break it.
- 0.31.2: slip rings match a power cable with a power cable even when it is on a different port number (a Mini Piston has 1 pass-through port and the ring 4, so a power cable on the ring's other ports never got across). Turret seat: the plate pieces have their own cap for the physics-only mass (`[Turret Seat] mass_factor_max`, 4), and when they stop following the aim (blocked) the mod stops forcing them for 2 s instead of pushing them through whatever blocks them. The black box no longer reports a universe shift every second.
- 0.31.1: flight recorder ("black box"), log only: a `flight:` line every 5 s (speed, spin, air density, parts, mass balance); a screenshot plus a full snapshot (parts and their real/physics mass, game joints closest to breaking, thrusters, cameras and monitors with ports and power, turret seats, mod joints) by itself when something comes off in flight or a camera/monitor changes state, and whenever the mark key (F8) is pressed — without the note window now (`[Debug] mark_note_window`). It also logs every time the game moves the universe back to the player.
- 0.31.0: the physics-only mass of `[Piston] mass_ratio_max` is spent only where it is needed: a piece jointed to one single part and more than 50 times lighter than it (landing legs, dampers, flat fans) keeps its real mass, and no piece counts as more than `[Piston] mass_factor_max` (25) times its real mass — on a 125 t ship this went from +113 t to a few tonnes, and the game's structural stress follows those kilograms. Turret seat: a seat left invisible by 3P View's F5 (standing up while in 3rd person) gets its layer back. The log lists each thruster type's efficiency in space, atmosphere and water.
- 0.30.3: the physics-only mass that `[Piston] mass_ratio_max` gives the light pieces (so the welds and the turret pivot hold) is now taken back from the vehicle's heaviest part, whose centre of mass is moved to match: the solver still sees 10:1 at every weld, but the vehicle's total mass and centre of mass are the real ones (before, a 103 t ship flew as 130 t with its centre of mass pulled toward the turret).
- 0.30.2: a thruster mirrored with V now follows the slider of its normal version (it stayed at 1, so a mirrored pair pushed unevenly and turned the ship); the thruster sliders only set the force's magnitude and leave its direction to the game (RCS gimbal, fans); a multiplier within 0.5% of 1 leaves the block alone. The log sums up the physics-only mass that `[Piston] mass_ratio_max` puts on the ship and how far it moves the centre of mass.
- 0.30.1: `[Thrusters]` has a force slider for each thruster type (small/medium/large electric, fuel and maneuvering, atmospheric, fans, ducted, flat, RCS...) on top of the global `force_multiplier`. Fixed the multiplier compounding on every launch. Power and fuel use are not multiplied.
- 0.29.1: `[Bonus] extra_blocks` also takes the `group:` prefix (`group:Frame=400` = `Frame=400`), to read symmetrically with `tab:` — a
  group and a tab with the same name do not hold the same blocks. Turret seat: a **time rewind** left the seat broken (only a seat that
  had already separated and still had its pieces was rebuilt; one whole until aimed, one in the cooldown and one that had lost its pieces
  kept a state the rewind had undone), and in the **garage** the 16 pass-through plugs on its base now take the colour of the cable
  plugged into the slip ring on the other side, like the piston's and the bearing's do since 0.23.1 — without it there was no way to see
  which of the 4 ports of a set goes with which port of the ring, so power never got across. The log also says which side of a channel has
  the power cable.
- 0.29.0: `[Bonus] extra_blocks` takes a whole category instead of one block at a time — a group of the game (`Frame=400` for every frame,
  `Glass`, `BasicControllers` for buttons/switches/knobs/joysticks, …), an inventory tab (`tab:Electronics=50`) or the name the inventory
  shows (`Power Router=5`); the new `config/CrapMechanics/blocks.txt` lists every block with its group, so the names don't have to be
  guessed. The two bonuses that were fixed in the code (extra cables per unlocked motor, +1 Radar for the complete car kit) are entries of
  this setting's default value now, so every extra amount is in one place and editable: they no longer depend on having those blocks
  unlocked, and a config from 0.28.x or older keeps exactly what it had.
- 0.28.2: ships and cars came apart at launch: in 0.28.1 a comment swallowed the line that installs the mod's game hooks, so the joint
  was no longer created in the same physics tick in which the game splits the parts (and the wheel friction, the hidden mirrored parts,
  the world unload pause, the radar icon and the time rewind button were off too). Also: a solo game counted as a network game (the
  game always hosts, as ServerOpen), so the Recoupler only locked, beacons lost the 100 km exemption and Replay playback didn't freeze;
  now the network rules apply only with another player in the game.
- 0.28.1: the game closed by itself while starting, right after the Components Framework applied the texts: 0.27.0/0.28.0 converted old
  blueprints with a hook on a function the game calls for every saved blueprint at start, and that hook crashed. Old blueprints are now
  converted on disk at start, before the game reads them, keeping a `.bak-0.27` copy of each changed file. The transition log works again.
- 0.28.0: **multiplayer** (experimental, see *Multiplayer*) — the server runs the mod's physics and clients only draw the mod's parts
  from the server's poses; a player seated in a Turret Seat on a client aims it (the aim goes to the server over the mod's own Steam
  channel, which also compares the mod versions and plugin lists of the players); knob values are restored only by the server; the
  Recoupler locks without merging and the 100 km rule is the game's on a network. Before, a client broke the game's joints of every
  piston/bearing on its own copy of the ship at launch and could drive the server's parts. New `[Multiplayer] net_log` and
  `test_loopback`.
- 0.27.0: **English release** — everything is in English, code included. Plugin folder `BepInEx/plugins/CrapMechanics`
  (`CrapMechanics.dll`, `CrapMechanics` asset bundle), config `com.approximatelyup.mods.crapmechanics.cfg`, knob values
  `config/CrapMechanics/knobs.txt`. The old `.cfg` and `knobs.txt` are copied on the first launch; the new version stays off while
  `plugins/Mecanica` is still installed (both would register every block twice). Parts with Portuguese prefab names were renamed (see
  *Old blueprints and part names*): old blueprints in the game's blueprint folder are converted on disk when the game starts, with `bp_convert.py` for any other folder.
  The mirrored (V) wheels are generated again (they were left over from 0.19, before parts took only the space of their shape): they now do, like
  the normal wheels.
  Everything from the 0.26.x test builds is in it too:
- 0.26.x (test builds): **rigid joints** (`[Physics] rigid_joints`, on by default) — pistons and servo bearings hold the requested
  position exactly (a weld whose length/angle the mod sets): no sag, no wobble, a blocked piston just stops. **Zero gravity while the
  game splits the ship at launch** (`zero_gravity_on_launch`, ramped back afterwards). A piston stays one part with its load until it
  gets a target (`[Piston] whole_until_moved`) and the Turret Seat until someone sits and aims (`[Turret Seat] whole_until_aimed`).
  The piston's part and its load collide (`collide_with_load`). Mass and inertia are balanced across piston welds and the bearings
  next to them (`mass_ratio_max`), so heavy ships don't sag on light legs and cars don't sag on mini pistons. Servos accelerate and
  brake smoothly and limit the speed of the far end of what they turn (`[Bearing] servo_tip_speed`), so turning a big wing no
  longer tears it apart. Joints are created inside the physics step in which the game splits the parts (the first launch after
  loading no longer blows the ship apart); a piece that lands more than 0.5 m from its fit is left loose instead of welded there.
  `solver_iterations_rigid`. The mod's cost per frame roughly halved with a big ship. Pistons and bearings wired to a Wireless
  Transmitter read the channel from the sending transmitter. A chain of pistons and slip rings no longer doubles its power draw
  on every toggle (or burns the wires with the piston knob at 10%). New `[Multiplayer]` section.
- 0.25.0: **Turret Seat limit knobs** — three knobs on the front of the base set how far it aims left/right (up to a full circle), up and down (up to 135° each); default = as before (free / 135° up / 30° down); they also limit the whole-ship mode, and the values are kept per seat. `[Turret Seat] pitch_min` / `pitch_max` removed. Mini Piston, Mini Piston End, Mini Slip Ring and Mini Electric Thruster back in the Mechanics tab; the mirrored Bearing / Mini Bearing draw the angle switch in its place (it sat on the data port). Log files and folders in English (`logs/session-*.log`, `logs/marks`, `logs/_old`).
- 0.24.0: config with one section per kind of part (Mod Menu order) and dead keys removed; piston rails spread with the piston's length (`rails_per_meter`), a bent or stuck piston stops pushing (`max_tilt`), launch fit by time and progress (`fit_wait`) and `snap_back` to the garage pose; knob values no longer reset after an update; Turret Seat ports stay on the base; normal-seat key bindings work in third person (`[Seat] bindings_reach`); stuck Wireless Transmitters across a joint are repaired (`[Signal] fix_stuck_ports`); crash in the tutorial manual fixed; `[Bonus] extra_blocks`; `[Bearing] servo_gain`; `[Debug] trace`.
- 0.23.2: in-game descriptions follow the game's style (short; the long version is in `DESCRICOES_COMPLETAS.txt`), port tooltips trimmed, and every block shows **status lines** in the inventory panel (max force, power consumption, stroke, grip…) — the plugin fills `_customProperties` at run time from the Localization file, so it works in both languages.
- 0.23.1: the angle output kept its blue output plug (the pass-through painter was grabbing it, which also shifted the ring pairing by one); the switch has its own tooltip and its own saved value instead of the knob's; a pass-through port with no cable now shows the colour of the cable on the **other** side of the joint, like the Frame Quarter With Ports.
- 0.23.0: **angle output** on the Bearing, Gyro Bearing and the minis — the last port gives the angle the top is at, in degrees or on the same scale as the servo input, picked by a switch beside the knob. Pistons use 1 P/s per meter of the stroke they actually make (was a flat rate for the full 8 m).
- 0.22.7: cables can reach the pass-through ports on the sides of the turret seat's base (its collision volume no longer covers them).
- 0.22.0–0.22.6: **Slip Ring** and **Mini Slip Ring** — data and power cross a moving joint with no cable over it. Pass-through ports on the Bearing, Gyro Bearing, Piston, Recoupler (4), the minis (1) and the Turret Seat (4 per plate); their plugs take the colour of the cable plugged in. **Piston End** and **Mini Piston End** as plates; Piston 2 / 4 / 8 and the old cube Piston End removed. Motors glue only by the bottom of their base and the small fuel tanks only by their brackets; wheels, motors, small tanks and the turret seat take only the space of their shape. A bearing driven by a motor coasts at signal 0, and a motor's brake locks only the wheels it drives. New look for the Long Range Transmitter, the Shaft Transmitter and the Mini Solar Panel; the piston knob shows % and meters with no Piston End.
- 0.21.x: first try at carrying signals across a joint with the cable itself — replaced by the Slip Ring in 0.22.0.
- 0.20.1–0.20.5: Mini Bearings accept a Drive Shaft; a piston with a Piston End starts right on launch and survives a quick load.
- 0.20.0: single **Piston** (up to 8 m) instead of the 2 / 4 / 8 tiers (old ones hidden, still work) + **Piston End** block: placed on the piston's axis, the stroke becomes the distance to it and the rod is drawn extended already in the garage; with the game's H display on, a translucent guide bar shows the stroke, red on the piston nearest to a misaligned Piston End. **Mini Piston** (up to 4 m), **Mini Bearing** and **Mini Gyro Bearing** (0.25 m, one input, a quarter of the force). Knobs in the garage update every 0.1 s (was 0.5 s); the piston knob tooltip shows the stroke in meters when a Piston End is set.
- 0.19.15: knob values are kept per block (the game does not save them in the blueprint) and the knob tooltips also work in the garage.
- 0.19.14: **Gyro Bearing**; the mirrored (V) piston shows its rod again; the mirrored small battery's charge bar stays inside the block.
- 0.19.13: parts farther than 100 km from you stay simulated while they carry a powered Beacon (the game normally switches them off), and nothing is switched off during Replay playback.
- 0.19.12: diagnostic only — a transition log: whenever the game runs Core.CleanupWorldToDefaultState or Core.ClearGame (it happens on every atmosphere entry/exit), the state of every Long Range Transmitter, Wireless Transmitter, camera and monitor (ports, links, sources, power, slices, signals) is written before, right after, and 1 / 3 / 6 s later.
- 0.19.11: the Long Range Transmitter keeps passing its signal during Replay Mod playback (monitors fed through it showed static while a recording was playing).
- 0.19.10: port sources are followed through the cable itself (cell by cell) when the game's cached link points at a cable cell —
  after a time rewind load or a ship rebuild every Long Range Transmitter lost its channel/signal source at once; now the mod
  finds the other end on its own. Garage diagnostic line for pistons left extended.
- 0.19.9: Long Range Transmitter: the channel is also held when the path to its source disappears (leaving the atmosphere), not only
  when it reads 0; the log then shows which link of the path was lost and the block's state. Warning when a SENDING transmitter loses
  its signal source. The "not an LED" warning is logged once per block instead of every 2 s.
- 0.19.8: Long Range Transmitter LED: the prefab's LED renderer had alpha 0 and was born without a colour slot (nothing to paint);
  it now uses the game's indicator material and alpha 1, like the Wireless Transmitter (needs the bundle rebuilt). Log line when the
  video a transmitter sends stops changing (the camera on the other vehicle is not being simulated — out of the atmosphere / another planet).
- 0.19.7: Long Range Transmitter: the LED is the smallest coloured renderer of the block (the mesh reference did not tell them apart
  and the body was still painted green); the channel is held when its source momentarily reads 0 (leaving the seat, time rewind).
- 0.19.6: Long Range Transmitter: the signal copy and the channel read now run inside the physics tick (camera video no longer
  flickers at fast forward, the channel no longer drops to 0 for a few frames) and the channel only changes after it is stable
  for 0.3 s. The LED is recognised by the indicator mesh (learned from any wireless transmitter) — the body is never painted
  green/red again. Pistons left extended out of the simulation are retracted (re-checked every 0.5 s). Turret seat, whole-ship
  mode: aim and heading are continuous — turning right past 180° keeps turning right.
- 0.19.5: radar: the beacon's icon entities were leaking every time you went back to the garage (the game then counted them as its
  own icons: all slots "in use", duplicated/stale icons on the screen) — orphans are now destroyed. Pistons left extended in the garage
  after a simulation are pulled back to rest when rediscovered.
- 0.19.4: crash fix — the crash dumps (LocalDumps) showed an access violation in the Long Range Transmitter code reading a port
  entity the game had already destroyed (it recreates the blueprint's entities when you place a block in the garage, and on unload).
  The cached ports are re-found when they die; every raw read checks the entity first. Dead transmitters are skipped in the LED loop.
- 0.19.3: radar: beacon icons no longer stay on the screen after the simulation ends, and the icon position formula was wrong
  (always pushed to the edge) — now checked against the base icon and logged. Transmitter LEDs actually light (the renderer colour
  is packed; the LED is found through the game's indicator entity / the alpha-0 renderer). Bearing/piston knob now points out of the
  panel (the game overwrites the knob's rotation, so the knob spins around Z) and its tooltip works in the garage too. Steering
  Wheel per Andre's drawing: column rising from the centre of the box's top face, tilted towards the player, wheel on top, ONE output
  on the back face. Colliders follow the model: one convex hull per part (boxes, cylinders, arcs), concave parts split — cables, sensors
  and logic blocks fit in the gaps (also pedal, steering wheel, single cell battery). See-through faces fixed: port pockets on the
  steering wheel, reverser, pistons, electric and fuel motors and differential; tyre/rim gap on all wheels; pedal wedge/box gap.
  Turret seat z-fighting (sleeve collar, hub flanges) fixed and corner plates seated. Mini Electric Thruster reverse switch pulled out.
- 0.19.2: beacon icons are written straight into the radar's icon buffer (they also show in Replay playback). Status LED on both
  transmitters (green = linked, yellow = more than one sender on the channel, red = nobody on the other end); the Long Range
  Transmitter is dark grey like the Shaft Transmitter. Knob on the Bearing (servo angle, 10–360°) and on the Pistons (stroke
  limit, 10–100%), with tooltips; mirrored Beacon. Convex colliders built from the models (cables pass the corners of bearings,
  motors, pistons and the recoupler). Steering Wheel redesigned (low 2x1x2 box, wheel entering through a socket, outputs on both
  sides); pedal output in the corner cell; turret seat details; bolt heads no longer see-through; Mini Electric Thruster plugs
  stick out of the body. Crash guard: the mod pauses while the game unloads the world.
- 0.19.0: Mini Solar Panel (Frame Quarter size, 1/8 of the solar panel). Mirrored (V) versions of the Single Cell Battery, Long
  Range Transmitter and Mini Solar Panel. Mini Electric Thruster ports moved off the bottom to the lower corner, on two neighbouring
  sides. The transmitters' inventory icons show the channel number. The Long Range Transmitter passes camera video. Step-by-step log
  right after a blueprint is loaded (to find a crash).
- 0.18.2: the Long Range Transmitter's screen shows its channel (the number arriving on the channel input).
- 0.18.1: Mini Electric Thruster with a box collider of its own size (the game's mesh collider ignored the half scale); Long Range
  Transmitter with the flat screen and the editable label of the Wireless Transmitter.
- 0.18.0: Single Cell Battery, Mini Electric Thruster and Long Range Transmitter.
- 0.17.3: `[Beacon] hide_on_own_vehicle` (false = the beacon never hides itself; the radar can't hide it from just one radar, so
  with the Replay free camera it used to vanish everywhere). Radar icons re-checked when the simulation starts/ends.
- 0.17.1: Drive Shaft / Shaft Transmitter get their color right when placed (the renderers now follow the painted color);
  the channel number shows on the Shaft Transmitter (text material relinked); the beacon's knob is clickable; bearing ports
  are half orange, half purple; the beacon's radar icons only go over game icons nothing is using right now (re-checked on
  load, every 30 s and when the simulation starts or ends).
- 0.17.0: Drive Shafts pass through Frames With Ports; inputs/outputs are enforced; several motors on the same shaft add up
  (Differential now has 4 inputs); opposite signals lock the bearings (red LED). Drive Shaft and Shaft Transmitter in dark gray.
  Beacon: knob + display to pick its radar icon (signal waves, car, ship). The beacon no longer has a mirrored version.
- 0.16.0: **Shaft Transmitter** (wireless Drive Shaft, a copy of the game's Wireless Transmitter with its own channels) and colored
  shaft ports: orange = input, purple = output.
- 0.15.0: **Drive Shaft**, **Differential** and **Shaft Reverser**. The motors' output is now a shaft port (connect it with a
  Drive Shaft, not a data cable), and the bearing's 4 ports have no type: Drive Shaft = motor, data = servo (both: the shaft wins
  while it turns). The force is split among the bearings reached through the shafts. Blueprints made with 0.14 or older need the
  data cables between motors and bearings replaced by Drive Shafts.
- 0.14.0: a motor's force is now **shared** among the bearings it drives, and every motor got 4x the force (`[Motor] force_pool`):
  one motor per bearing = 4x stronger; one motor for 4 bearings = the same as before (old blueprints don't get weaker). Top speed
  is unchanged (it comes from the motor size and the wheel diameter).
- 0.13.2: turret seat — seat key bindings (Space/Shift bound to the car or ship) keep working when you aim backwards: their reach is
  measured from the nearest of the game's own seated view and the turret's forward view, instead of your turning view.
- 0.13.1: the mirrored versions (" M") no longer show up as duplicates in the inventory (V still swaps to them). Works with the renamed
  library (Mod Menu).
- 0.13.0: English release; mirror with V for every asymmetric part; wheels attach only by the flange side; turn arrows on the bearing;
  debug keys off by default; the game's own meshes are no longer shipped in the bundle (linked at runtime).
