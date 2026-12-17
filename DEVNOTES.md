- **v0.20.43** – Battle target search uses every model node along the circle's ray (Shadows have no Bip01 skeleton), party excluded, re-checked every 1.5 s; plane fallback. Only the command ring (texts + button icons around Joker) is moved/hidden; bottom bar and enemy banner stay vanilla.
- **v0.20.42** – First-person battle UI: command labels next to the target circle / hidden / vanilla (option), view turns to the selected target, target circle moved onto the enemy in first person. Battle probe now covers the remaining large draws (body effect) and stops itself if the caller lookup misbehaves.
- **v0.20.39/40** – Battle UI callers found by stack scan; test helper "Battle UI probe": F8/F7 hide one battle UI draw function at a time (logged).
- **v0.20.38** – Fix: text of other message boxes (Joker's thought bubble when sleeping) vanished in first person. Battle UI diagnostics: primitives drawn outside the 2D layers are logged by their calling game function.
- **v0.20.37** – Speaker detection rebuilt: each head gets its own model root and model id (most frequent cDDDD name token); bust-up match by id with real 3D distances (Ryuji was dropped as "at the camera" before). No match -> normal text box (option "Guess speaker without match"). Bubble side kept per speaker (option Auto/Right/Left).
- **v0.20.36** – Speaker found by bust-up id -> model (c10xx for non-party characters: Kawakami, Sojiro), heads at the camera ignored, no per-frame search. Conversation opens straight with the bubble when the speaker is in view. Bubble beside the face (head size + real box extents), steadied world anchor. New options: Portraits in first person (only when speaker not in view / always hidden / always shown), Text box when speaker not in view, Speech bubble steadiness.
- **v0.20.35** – Speech bubble only while the speaker is on screen; otherwise the normal text box and the speaker's portrait return, cross-faded (0.25 s). Bubble 50 units lower, no more sliding. Answer choices (layers 82/84) are no longer moved. Speaker kept per conversation (no hopping); model names read correctly.
- **v0.20.34** – First-person speech bubble: the game's own dialogue window (box, name, text, arrow) is drawn at half size beside the speaking character's head (bust-up character matched to its field model, otherwise the character nearest the view centre). Options: Speech bubble, size, height above head, gap.
- **v0.20.33** – First-person UI hiding moved to the 2D primitive level: all dialogue callbacks run (logic, animation, input intact), only their drawing is dropped. Portrait hidden again this way (Joker's own bust-up kept). Diagnostics: which element draws which primitives where.
- **v0.20.32** – Portrait hiding from v0.20.31 removed again (it froze conversations in first person). Mouse look keeps the movement made before each game cursor re-centre, so mouse and WASD work together; 1 s mouse diagnostics in the log.
- **v0.20.31** – Speaker portrait hidden in first person (callback 0x1625910, found by the v0.20.30 probe: hidden during the first Sojiro talk). Probe switched off.
# First Person Camera (Persona 5 Royal, Reloaded-II) – prototype v0.20.30


## v0.20.30
- Portrait probe, third run: v0.20.29 clip started after the first five candidates; it ruled out 0xBBAAC0 and 0xB762E0. Remaining 5 (0x1625910, 0x12A2CA0, 0x128F810, 0x11E7460, 0xBD7070), 4 s each; restarts every time first person is switched on.

## v0.20.29
- Mouse look works in conversations again (mouse+keyboard). The view jumping up/down when a conversation opens/closes came from the game moving the cursor; user32!SetCursorPos is hooked and every game cursor move resets the mouse reference (plus 0.3 s of ignored mouse input around control changes), instead of switching mouse look off.
- Portrait probe, second run: v0.20.28 clip showed the portrait still visible while 0xB75740, 0xB765E0, 0x11E7490, 0x11E74D0 were hidden; the remaining 7 candidates are hidden 3 s each, counted only while the conversation is open.

## v0.20.28
- In-game result v0.20.27: dialogue box hidden in first person, still shown in third person (user-verified); portrait still visible -> the portrait is drawn by a callback active all the time (log: layer 73 0x1625910 = the 'bustup' task's queued callback is the prime suspect).
- Portrait probe (once per game start, first dialogue in first person): hides each other active 2D callback for 2.5 s, logged, to identify the portrait from a screen recording.

## v0.20.27
- First person only: dialogue box (2D callbacks 0x1693010, 0x16920D0) and speaker portrait (0x16BCE10, 0x16BCC80) are not drawn - identified from the v0.20.26 log (they appear exactly when the dialogue opens and disappear when it closes). Options "Hide dialogue box" / "Hide speaker portrait". Which pair is box and which is portrait is inferred from where the code lies; to be confirmed in game.
- ARFix probe result (14:25 run): both "Fit" places were untouched 5 s after start and carried ARFix's own hooks at 30 s - no other mod hooks them.

## v0.20.26
- First-person UI moved to the real 2D draw path: the v0.20.25 log showed the UI tasks have no render function of their own (bustup, CalcMsgMng, ...); they queue 2D draw commands that the 'drawTask' executes layer by layer (0x1416273B0). That loop is hooked; in first person only, callbacks listed in "UI hidden in first person" are skipped; third person runs the original function. Debug log: "[ui2d]" lists 2D callbacks per layer as they appear/disappear. The task-render approach of v0.20.25 is removed.
- Read-only diagnostic for the 21:9 problem: logs the bytes at the two places P5R_ARFix failed to hook (P5R.exe+0x1A197F / +0x1A1A2A) 5 s and 30 s after start, and which module a jump there leads to.

## v0.20.25
- Removed the whole "characters waiting off-camera" feature (v0.20.20-v0.20.24) at the user's request; no character is hidden or faded by the mod any more.
- Car steering reverted to exactly the v0.20.21 behaviour (45 deg steering angle, back = brake).
- First-person UI groundwork: UI elements are gfd tasks with a render function (Task+0x38); tasks named in "UI elements hidden in first person" get a no-op render function while first person is on screen and are restored when it ends. Debug log lists every UI task appearing/disappearing ("[ui task]").

## v0.20.24
- Staging, cause found in the v0.20.23 log: the drawn Makoto (c0006) was hidden, but her model root sits at the world origin <0,0,0> (scripted walks move only her bones); the "shown by the game's camera" test used that root, which was inside the shot -> un-hidden 2 ms later. The test now uses the character's head bone (pelvis fallback); the log names the bone used and the position when a character is first shown.
- Car steering restored to the v0.20.22 behaviour (20 deg max angle, 0.7 s build-up, back = brake); the v0.20.23 turn-speed experiment is removed.

## v0.20.23
- Staging: characters are taken from the models actually passing the draw call, not from the scene graph. Cause of the Makoto failures: the scene-graph c0006 instance already had the game's own skip-draw bit set (never drawn); the visible Makoto is another instance. No game flags are written any more; hidden = draw call skipped. Debug log: every drawn character mesh, scene-graph instances with their skip-draw state, and per 2 s draw calls vs skipped draws per staged character.
- Car steering: input controls turn SPEED (aim = steer * "Car: max turn speed" (70 deg/s) * frame time) instead of a fixed angle the car chased at the game's full turn rate; quadratic response curve; build-up 0.8 s, 3x faster return. Debug log compares wanted vs actual turn speed.

## v0.20.22
- Car steering: proportional and gradual - full left/right = 20 deg off the heading ("Car: steering angle"), reached after holding 0.7 s ("Car: steering build-up time"), centres 3x faster when released. Taps give small corrections.
- Staging (Makoto = c0006 was found and marked hidden but stayed visible): hidden characters now also get the mesh's own skip-draw bit 0x400, which the game itself checks in the mesh update and the draw callback; logged per character.

## v0.20.21
- Car: the log proved the game rebuilds the car's rotation from its own state every update ("the game replaced our rotation"), so a reversing car is not possible with the game's car movement. New first-person steering instead: stick/WASD relative to the car - W straight on, A/D steer (max 45 deg off the heading, continuous turning while held), S brakes (no U-turn). Option "Car: first-person steering", "Car: steering angle".
- Car look: own look offset (mouse / right stick / arrows), clamped to +-40 deg around the car heading; no longer derived from the chase camera (it wrapped around +-180 and snapped the view to the other side).
- Staging: scans both render scenes, only named characters (c0002-c3999; crowds untouched), logs when a character is first shown and the scene's node names (to identify the Makoto rooftop model).

## v0.20.20
- Scenes: characters the game's camera has not shown yet (waiting to walk in, e.g. Makoto at the rooftop door) are hidden in first person and fade in when the game's camera first frames them; characters that walked >1.5 m and stay off the game's camera for 1.5 s fade out. Events only (not field talk). Option "Scenes: hide characters waiting off-camera".
- Car look: proportional mapping of the chase camera onto +-40 deg (no more stuck clamp).
- Car reverse diagnostics: logs whether the game kept or replaced the rotation, and scans the player work for the car's own yaw value.

## v0.20.19
- Car reverse: the log showed the player movement update runs while driving, so the walking-backwards method is used for the car: pulling back points the car along the backward direction for the movement update only and turns it back right after (car keeps facing forward). Guarded: only after 1 s stable in the car, only if the player rotation provably is the car's heading (logged once). Option "Car: reverse instead of turning".
- Scenes: a hidden Joker model (node visibility 0) is no longer followed; the shown one is searched and used (camera moves with the character when a scene repositions him using another model).

## v0.20.18
- Walking/running/sprinting: camera up to 28 further ahead (sprint gets the full amount, new option "Extra ahead when moving").
- Car: camera up to 60 further ahead at dash speed ("Car: extra ahead at speed"); left/right view smoothed (no snapping when the chase camera swings back).
- Scenes / room changes: when a new Joker model appears while first person is held, the view re-aims to where Joker's head is looking.
- Debug: car speed / whether the player movement update runs while driving (for the reverse-driving investigation).

## v0.20.17
- Crash fix (attic, ~2 s after leaving first person): P5R.exe+0x5ED4D77 null read in the geometry cull update (0x140213580 -> 0x140214084). The mod cleared Joker's bounding-box culling bits while in first person; the game then never set up the per-pass cull object, and when the bit was restored it dereferenced the empty slot. The culling bits are no longer touched.

## v0.20.16
- Whole head drawn again in first person (option "Hide own head", now off by default) -> full head in the shadow.
- Camera 18 in front of the head centre ("Forward offset"), plus up to 14 more while moving (full at sprint, "Extra ahead when moving").
- Look limits 50 deg up / 75 deg down.

## v0.20.15
- Look down limit 45 deg (new option "Max look down"); the same up/down limits apply in scenes.
- Scenes: left/right look limited to 110 deg around the way Joker faces ("Scenes: head turn limit").
- Camera 13 in front of the head centre (was 9; new option "Forward offset"), just in front of the face.
- Running / sprinting: the head-bob filter follows the head closely at speed, so the eye no longer trails into the head.

## v0.20.14
- Head: only hair, glasses, mask, eyes, eye highlights and tongue are hidden; the face/neck mesh stays (option "Keep face / neck mesh"). Closes the neck hole and gives the shadow a head shape (without hair).
- Looking down moves the eye forward over the chest ("Look-down forward shift", 8).
- Look limits while walking: 30 deg up / 30 deg down; standing still the head turns up to 110 deg before the body follows.
- Car: camera 45 in front of the front axle; view limited to 40 deg left/right of the car and 20 deg up/down.

## v0.20.13
- Reverted the v0.20.12 head-shadow attempt (colour-mask head): it showed flat-coloured hair in front of the camera and did not bring the head back into the shadow. Head is removed as in v0.20.11 again.
- Car camera placed from the measured car layout: 25 in front of the front axle, 140 up, 40 to the left (left window, over the bonnet). New options Car: camera forward / height / side.
- Car controls: the "steer where you look" remap of v0.20.12 is removed (it made the view spin on S/W). The view now looks where the game's chase camera looks, so the game's own camera-relative steering matches the view; right stick / mouse turn the game's camera as in third person.

## v0.20.12
- Head in the shadow: the shadow-caster node is queued by the same piece submission as the colour draw, so hiding the head removed it from the shadow too. The head is now drawn depth-only (colour mask 0, outline flag cleared) - the game's own pre-pass recipe - so it stays in the shadow. Option "Own head still casts a shadow" (on).
- Tongue (tan01) and eye highlights are now treated as head pieces.
- Mementos car: camera in front of the windscreen over the bonnet (Car: camera position 0.08, height 185 - new option names, old values are not reused). Debug log lists the car's node layout once.
- Mementos car: stick / WASD steer relative to the first-person view (option "Car: steer where you look").

## v0.20.11
- Root cause of the up-close flicker found: the model draw call only *queues* draw commands (per-pass lists, executed later); the material fade alpha is read when the queue runs. v0.20.5–v0.20.10 forced alpha 255 and restored it right after the call, i.e. before the queued draw used it -> timing-dependent flicker. The alpha is now held at 255 while first person keeps a model solid and handed back when first person ends.
- Joker's own motion-blur copies (Blur_body/Blur_hair/Blur_face, part of his model) are hidden in first person (all passes): they were drawn around the camera -> flickering second body, lingering silhouette, doubled arms in the shadow. Option "Hide own motion blur".
- Debug log: "[opaque]" line every 2 s (draws held solid / game alpha rewrites caught).

## v0.20.10
- The fade trace showed: right next to Panther/Skull no colour/alpha call happens at all; the only alpha changes come
  from effect systems on unnamed meshes (effects, dash afterimages). Close up, the game instead toggles mesh bit 0x20
  ("do not draw own geometry", checked at 0x14018D8AF) as the distance hovers around its threshold -> flicker.
- For fading character models, bit 0x20 is now hidden from the draw call too (and put back afterwards).
- Only character models (a "c####_" node: NPCs, party, Joker) get any override; unnamed meshes (effects,
  afterimages) and Joker copies other than the camera's model are drawn exactly as the game wants -> no lingering
  silhouettes / doubled body.

## v0.20.9
- Fix (lingering silhouettes / flickering double body): dashing creates afterimage copies of Joker's model (c0001)
  that the game fades out; the draw-time alpha override made them solid. Every c0001 model except the one the camera
  is attached to is now drawn exactly as the game wants.
- Diagnostic: assembly-only hooks on SetCharaColor (0x14119BCB0) and the mesh colour setter (0x144C59D60) record
  their callers in a ring buffer; "[fadecall]" log lines name every game function that lowers a model's alpha while
  first person is on. Goal: switch off the proximity fade at its source instead of overriding alpha at draw time.

## v0.20.8
- Reverted the v0.20.7 head trick (colour mask): it does not cover P5R's cartoon outline shell, so the hair outline
  appeared as a flat blue shape in front of the camera (Leblanc). Head hiding is back to the per-draw hidden flag.
  The experiment is still available as "Own head still casts a shadow (experimental)", off.
- Joker's own model gets the alpha fix again (blur pieces excluded): the game fades him to alpha 0 when its camera is
  close behind him (Mementos, his room upstairs), which made the body invisible in v0.20.7.
- Known: with the camera inside another character, you see the inside of its outline shell as a flat-coloured shape
  and pieces cut by the near clip plane (previously hidden by the game's fade).

## v0.20.7
- Fix (lingering body silhouettes / flicker): the speed-blur afterimage pieces ("Blur_*") were also included in the
  per-draw clearing of transparency bits, so they rendered solid. They are now left completely as the game sets them.
  Joker's own model only gets the fade-bit strip (no piece/material changes that raced with the update thread).
- Head shadow: Joker's model is drawn in a single pass (0xF00001), so the shadow comes from the same submission. The
  head is now hidden by switching off its colour output (geometry colour mask +0x158) instead of removing it, so it
  can still cast a (depth) shadow. Setting "Own head still casts a shadow" (on); off = previous method.
- Back of the neck while running: horizontal head-bob smoothing reduced to 0.08 s (vertical keeps 0.3 s), so the eye
  no longer trails the head when Joker leans forward.

## v0.20.6
- Fix (flickering / layered body in Mementos since v0.20.5): Phantom Thief models contain motion-blur copies
  ("Blur_hair", "Blur_face", "Blur_body") whose material alpha is the game's speed-blur effect. They are excluded
  from the alpha override and keep the game's alpha.
- Fix (headless shadow): Joker's head is no longer hidden with a persistent flag (that also removed it from the shadow
  pass). It is hidden per draw call of his own model only, never in the shadow/depth passes (0xF00004/0xF00005), and
  only for pieces in that model's live geometry list. The pass ids actually used are logged once.

## v0.20.5 (party members / NPCs no longer fade to invisible up close)
- Found the fade amount: the game's fade logic calls SetCharaColor (0x14119BCB0) -> mesh colour setter (0x14018E910)
  -> every material's constant colour (material+0xB8, RGBA, alpha = low byte, via 0x1401D5D10); mesh bit 0x40000
  makes the model use that alpha. v0.20-v0.20.4 only removed the bit, so the alpha stayed in the materials.
- While first person is on screen, a model drawn with its fade bit set gets alpha 255 on all its materials for that
  draw call only; the game's colour is put back right after (unless the game changed it meanwhile). The game's fade
  state and third person are untouched.
- Known trade-off: a character the game deliberately keeps at alpha 0 (e.g. fading in after a door) appears
  immediately instead of fading in while first person is on.

## v0.20.2
- No-fade also clears the transparency bits on every piece of a model for its draw call (restored right after), for
  fades that put the pieces into the transparency pass without the mesh fade bits (party members following you).
- Diagnostic (Debug logging): "[fade]" lines record what changes on character models (mesh flags, P5R state word,
  piece flags, material fingerprint) while first person is on.

## v0.20.1 (crash hardening)
- Crash fix (R3 in a scene): the R3 debug dump read up to 2 KB from saved addresses (player-movement data, field
  camera data, target node) that are freed / unmapped while a scene runs. An invalid read inside .NET code cannot be
  caught, so the game died instantly. Every raw memory access in the mod was audited: hex dumps, task-list walks,
  task names, scene camera lookups, camera view/FOV/near-clip reads and writes and the diagnostics line now validate
  the memory first. The heavy dumps/traces are behind a new setting "Verbose diagnostics" (off).
- The visibility registry is shared by the update thread and the render thread; it is now locked.
- Crash recorder only handles faults in native modules (game, Windows, drivers, overlays); faults inside .NET code are
  left to the runtime untouched.

## v0.20 (no see-through people/objects up close; roadmap step 2: Joker's body)
- P5R fades whole models (GFD Mesh flags bits 17/18, 0x60000) when they are near the game's own third-person
  camera; the per-model draw function (0x14018D880) then puts every piece of that model into the transparency pass.
  In first person that camera is not where you look from, so NPCs, props, food and Joker's own body (attic, city)
  turned see-through. The mod hooks the draw function and, only while first person is on screen, hides the fade bits
  from each draw call and puts them back right after (the game's fade state is untouched). Third person: unchanged.
- Settings: "Keep people and objects solid up close" (on), "... also in scenes and battle" (on).
- Not affected: being physically inside a model (camera near clip plane), models with no interior (the Mementos car).

## v0.19.2
- Crash fix (Mementos car handover, first person only): the first-person view was written into the game's field
  camera and stayed there for a whole frame. When the car took over, the game set up the car and its camera from a
  camera sitting inside Joker's head (distance 0 to its target) and crashed a moment later. The first-person view is
  now drawn by the render callback; it only goes into the game camera for the player-movement update while the player
  is in control, and is removed again right after it. Talks, the car handover, driving and battle starts never see it.
- Crash recorder lists the non-Windows modules in the process (injected overlays).

## v0.19 (roadmap step 3: Mementos car and battle)
- Mementos car: when the field camera targets the car (axle nodes h_f_tire / h_b_tire, no head), R3/F6 first person
  is a driver's-seat view (new state "Vehicle"). The view turns with the car; the right stick looks around relative
  to the car's heading (the game does not receive it then). Steering is the game's own; the mod writes nothing into
  the car. Settings: "First person while driving", "Car: eye height" (150), "Car: seat position" (0.25).
- Battle: the mod hooks btl::camera::Usually::update (the battle's default camera, same function P5R Freecam hooks)
  only to know when it is active. While it runs (new state "Battle"), the render callback draws first person from
  Joker's battle model's eyes, starting in the direction Joker faces; the right stick looks around. Attack, skill,
  Persona and All-Out Attack cameras are other camera classes and keep the game's camera. Setting: "First person in
  battle".
- Third person is unchanged in both.

## v0.18.5
- Crash fix (Mementos, the moment the car takes over, also with the v0.18.2 movement fix): when the camera target
  changed, the mod restored the flags it had changed on Joker's head/body pieces. The car replaces Joker, so the game
  frees his field model at that moment; the freed memory stays mapped and looks valid, and the restore wrote into
  blocks the allocator had already reclaimed (heap corruption, crash a moment later, no access violation). Restores
  now only write to pieces of a model proven to be in the live scene (top node listed in a current scene root's child
  list, model root reachable downwards from it). Scene look-around uses the same live check for scene models.
- Crash recorder also logs the managed call stack (which mod's code) of a crashing thread.

## v0.18.3
- The view no longer turns when a conversation starts or ends: P5R moves its own on-screen cursor for the dialogue
  UI, and that jump was read as mouse look. Mouse and keyboard look (arrow keys also pick dialogue choices) now only
  apply while the player is in control; the mouse reference is reset while not in control.
- Logs the reason once if first person has to hand a conversation over to the game camera.

## v0.18.2
- Crash fix (Mementos intro, the moment the car takes control): the movement code turned the character through the
  game's rotation setter after only checking a model pointer. When the field camera switched its target to the car,
  first person was still active for a few frames, so the rotation and a dirty flag were written into the car's
  player-movement data (different layout): silent memory corruption, crash a moment later. Now the rotation is only
  touched when, in that same frame, the field camera still targets the model whose head was found, the head node is
  valid, the memory is readable and the stored rotation is a unit quaternion. First person is also never "allowed"
  in a frame without a head under the current target (no visibility changes on the car either).
- Crash recorder: access violations are written to fpcam_log.txt (module+offset, address, registers, stack).

## v0.18 (roadmap step 1: crashes and camera bobbing)
- Crash fix: every pointer the mod follows in the scene graph (node walks, parents, names, positions, object lists)
  is validated first through a cached per-thread memory-region check. P5R updates and streams its scene graph partly
  on worker threads; following a node that was being freed led into unmapped memory (v0.16 repair scan, v0.17 NPC
  diagnostic while driving in Mementos). A stale node now ends the walk instead of crashing the game.
- The v0.17 NPC diagnostic (whole-scene scan every 3 s) is removed; its result: NPCs fade when they come within
  ~1.3-1.7 m of the game's own camera (model-level fade), not because of FLD_NPC_UNDISP (a script-only hide list).
- "No head bone found" + node dump is logged once per target instead of every 1.8 s (Mementos car).
- Camera bobbing: the eye is anchored to Joker's model root (parent of Bip01), which carries his real movement, plus
  the head's offset from it, low-pass filtered (new setting "Head bob smoothing", default 0.3 s, replaces
  "Vertical smoothing"). Breathing / idle sway / walk-cycle wobble no longer move the camera; real movement does.
- Prepared but switched off for this build: model-fade bypass for Joker's body (roadmap step 2).

## v0.16.1
- Crash fix: the copy repair scanned the whole scene graph of both scene buffers every 0.75 s (partly from the render
  callback) while the game added/removed objects. It now only scans Joker's own model (gameplay model from the field
  camera hook, the scene's Joker from the render callback that already reads it every frame).

## v0.16 changes
- Headless Joker after room/scene changes: the game builds Joker's model for the new room as a copy of the current
  one, so a copy made while first person was active inherited the hidden head. The mod remembers every mesh it changed
  (by vertex/triangle count) and repairs copies that still carry its exact signature (Hidden + culling bits removed),
  both when first person picks the copy up and by scanning the scenes while first person is not drawing.

## v0.15 changes
- Scene look-around / held transitions no longer flicker between first and third person every frame: the render
  callback no longer requires the scene to match the game's update frame index (GFD renders one buffer while updating
  the other, so every other frame was skipped).
- Character visibility only undoes the mod's own changes (Hidden on head pieces it hid, culling bits it cleared).
  It no longer writes back flag snapshots, which re-hid jacket/arms/head when the snapshot was taken while the game
  had Joker faded during a door transition. Pieces are identified by geometry address + vertex/triangle count.

Inspired by **P5R Freecam** by Rirurin. Copyright (C) 2026 Dwnsty. Licensed under the GNU GPL v3.0 (see LICENSE.txt).

## Controls
| Input | Function |
|---|---|
| Left stick | Move relative to the view: forward, backward, strafe left/right, diagonals (body keeps facing the view) |
| Right stick | Look around (full 360° yaw + up/down) |
| Mouse / Arrow keys / PgUp-PgDn | Look around on keyboard & mouse |
| R3 | Toggle first / third person (in a scene: look-around <-> game camera for that scene) |
| F6 | Keyboard toggle (configurable) |

## How it works
* The game's field camera keeps running in the background. Before each of its updates the mod gives it back its
  own previous view matrix, so overriding the view never feeds back into the game's camera logic.
* In first person the mod owns yaw/pitch. `XInputGetState` (and `gfdDevicePadGetData` for DirectInput pads) is hooked:
  the right stick is consumed by the mod (the game camera no longer sways). The game computes camera-relative
  movement from the view matrix that is current when the player updates - which is the first-person view - so
  forward walks where you look with the normal walk/run animations.
* Body turns with the camera through the game's own code. Player movement update (`fldPCMoveUpdate`, work in
  `task+0x48`) runs a per-state handler; the turning states build a yaw quaternion and call the generic field
  character rotation setter (`SetCharaRotation(chara = pcWork+0x2670, Quat*)`, 114 callers, then
  `chara+0x298 |= 1<<32`). The current rotation lives at `chara+0x3D0` and is what the movement code rotates its
  forward vector with. The game's movement always walks along that rotation. First-person movement therefore
  works in two steps per frame, both through the game's own setter:
  1. before the player update the rotation is set to the pushed direction relative to the view (forward, back,
     sideways, diagonal) - the game then moves him that way with its own collision, physics and walk/run animation;
  2. after the update the rotation is set back to the view direction (instantly while moving, at BodyTurnSpeed
     while standing), so he keeps looking where the camera looks. Backwards/sideways use the forward walk animation.
  Because it is the character's real rotation, he keeps it when you return to third person.
* The camera is attached to the controlled character's head bone ("Bip01 Head", camera placed between the eye bones; attached models such as Morgana in the bag are skipped),
  so there is no follow lag when sprinting. Entering first person faces the way the character is facing.
* Own body stays visible: the bounding-volume and PostTransparencyMask flags of the character's geometry are cleared
  in first person (the engine otherwise culls/fades the character when the camera is inside it); face, hair and
  glasses get the Hidden flag so you don't see the inside of your own head. Everything is restored in third person.
* Camera states - one debounced state machine (`CameraState.cs`), evaluated once per frame; a raw state must be
  observed continuously for a confirmation time before it becomes active (Transition 120 ms, Gameplay 350 ms,
  scene look / game camera 400 ms, third person immediate). Logged as `Camera state: A -> B (reason)`.
  - Gameplay: field camera running, not locked, Joker's head found (includes field moments without player control);
  - SceneLook: an event is running and Joker is in the rendered scene -> look-around from his eyes through the
    engine's per-scene view callback (`gfdScene+0x1A0`, called at 0x140186DF5; the engine restores the game's view
    after rendering, so event/field camera logic is never affected). The game's own callback (0x14139B100, camera
    sway) is chained, not replaced. Right stick looks, body and position untouched, left stick left to menus;
  - GameCamera: event without Joker (cinematic), or R3 pressed during this scene;
  - Transition: no field camera / field camera locked (doors, loading). With "Keep first person during room
    transitions" (default) the view stays at the field Joker's eyes through the render callback as long as his head
    is still in a live scene - only the field Joker is used here, never a model found by scene search (battles etc.);
  - ThirdPerson: chosen with R3.
  Joker's head is only accepted if its parent chain reaches the hierarchy of one of the two live GFD scene slots
  (v0.12 used a stale head from the previous map; v0.13 only accepted the slot current at that instant - GFD
  alternates between both slots, so look-around never rendered).
* Visibility (`Visibility.cs`): geometry objects belong to the cached model resource and are shared by every
  instance of Joker's model, so they survive room loads even though the scene nodes are freed. Original flags of
  every piece ever touched are kept in a registry keyed by geometry address; a piece is validated by the geometry
  itself (still a geometry object, identical non-volatile flag bits) and always restored, also after its owner node
  was freed. Pieces are only hidden by the renderer that is actually drawing first person, and restored whenever
  first person is not drawing, on every state change, map change and settings change.
* R3 during a scene only switches that scene between look-around and the game camera; it resets when gameplay resumes.

## Build
`dotnet build -c Release` → output in `bin/mod/`. Requires mods: reloaded.sharedlib.hooks,
Reloaded.Memory.SigScan.ReloadedII, p5rpc.opengfd.

## Offsets (P5R Steam, from opengfd / xrd744-lib)
See `Gfd.cs`. gfdGlobal tasks @0x2C40, graphics @0x30, Camera view @0x20, near @0x1A0, fovy @0x1A8,
fld::Camera: flag @0xC, gfd camera @0x50, target node @0x58, target pos @0x80/0xA0.
