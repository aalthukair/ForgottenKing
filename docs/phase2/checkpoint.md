# Phase 2 — Systems Vertical Slice Checkpoint

**Project:** ForgottenKing — a 2.5D shadow-themed arena combat slice
**Engine:** Unity 6000.6.0f1, Universal Render Pipeline 17.6.0
**Scene:** `Assets/Scenes/Arena.unity` (graybox platform arena)

---

## 1. Playable Slice Summary

### Start → end boundaries
The slice is playable end-to-end without intervention. Loading `Arena` places the
player on the graybox arena and `SpawnController` immediately spawns **round 1 (5
enemies)** at raycast-validated ground positions. The player fights until the arena is
cleared or they are killed.

### Core loop
> **Engage** → **fight** (melee string, dash/jump movement, time-warp ambush) →
> **kill** → **absorb** the corpse's element → **bank** it toward the element wheel.

The loop runs consistently and repeatably. Kills refund time-warp charge, which feeds
back into the next engagement, so the combat economy is closed.

### Win / fail behaviour
- **Fail:** player health reaches 0 → death state latches, control is locked and the
  death animation plays. Player has 100 HP with a 0.45 s invulnerability window after
  each hit so a group cannot stun-lock.
- **Win:** clearing every spawned enemy ends the round. `SpawnController` runs a round
  state machine — Idle, Intermission, Victory, GameOver — with `AliveEnemyCount` tracked
  live, an intermission countdown between rounds, and an `OnGameOver` event.
- **Presentation:** `RoundUI` shows the round number and remaining enemy counter, plus
  centre-screen banners for round start, round clear, intermission, victory and game over.

### Known limitations
- **Rounds are endless by default.** `maxRounds` is 0, so the Victory state is reachable
  but no finite round target currently triggers it.
- **Element abilities are framework only.** The five elements are tracked, banked and
  displayed, but banking an element does not yet grant a power.
- **Level design needs to be completed**
- **Part of the enemy roster has no AI yet.** Five further enemies (Bat, Rat, Mimic,
  NightBorne, Bringer of Death) are built as prefabs with animation, colliders and
  attack hitboxes, but ship without behaviour scripts pending their AI pass.

---

## 2. Systems Implementation Status

### Controls & interaction model
Input System package only. Keyboard/mouse and gamepad are both bound.

| Action | Binding | Behaviour |
|---|---|---|
| Run | `A`/`D`, arrows | Short acceleration build-up to max speed |
| Jump | `Space` / `A` button | 0.10 s coyote time + 0.10 s input buffer |
| Dash | `L-Shift` / `RB`,`X` | Gravity-immune; Roll on ground, Dash in air |
| Crouch / Slide | `S`,`Down`,`L-Ctrl` / `B` | Crouching at or above run speed becomes a slide that decays to a crouch |
| Wall jump | `Space` near a wall while airborne | Launches up and away |
| Attack | Left click | 2-hit string (Attack → Attack2), 0.5 s combo window |
| Time warp | Hold right click | Slows the world, including the player |
| Absorb | Hold `E` near a corpse | Drains that body's element |
| Element wheel | Hold `F` | Radial menu of banked elements |

Attacking applies heavy friction and locks facing — direction can still be influenced
but the character will not turn mid-swing.

### Physics & collision
- 3D `Rigidbody` + `BoxCollider` constrained to the XY plane at **z = −9**, dynamic
  with continuous collision detection.
- Layers: `Default(0)`, `Ground(6)`, `Wall(7)`, `Player(8)`, `Enemy(9)`.
- `PhysicsLayers` disables Player↔Enemy and Enemy↔Enemy collision at runtime so
  characters cannot stand on one another.
- Zero-friction `PhysicsMaterial` with Minimum combine, so PhysX friction does not
  fight the velocity the controller writes each `FixedUpdate`.
- Ground detection is a **normal-filtered `BoxCast`** that rejects zero-distance hits
  and any surface whose normal is too shallow, so slopes and walls never read as floor.
- **Hit detection is deterministic:** attack volumes are polled with an explicit
  `Physics.OverlapBox` every `FixedUpdate` rather than relying on trigger callbacks,
  which proved unreliable against sleeping rigidbodies and colliders enabled while
  already overlapping.
- `OneWayPlatform` supports jumping up through a platform and dropping down on command,
  for both the player and enemies.

### AI & challenge logic
`EnemyAI` is state-driven on range bands, with a shared coordinator above it:

- **Bands:** aggro 24 → far 7.5 → melee 2.6 units, each selecting a different
  behaviour (approach, jump-dash closing, attack).
- **Traversal:** enemies jump up to platforms and drop through them to reach the
  player, gated by elevation limits and cooldowns.
- **Attack selection:** grounded Attack 1 vs airborne Attack 2, each on its own
  cooldown; an optional jump-on-player attack mode exists per enemy.
- **`EnemyFlankCoordinator`** assigns formation slots so a group splits evenly left and
  right of the player and staggers into position rather than stacking into one column.
  It self-creates at runtime — no scene wiring needed.
- **`EnemyPush`** is a defensive self-save: after a set number of hits the enemy shoves
  the player away, so the player cannot trivially corner-lock a target.

Navigation runs on the **A\* Pathfinding Project**. `EnemyAI` uses a custom
`ITraversalProvider` that penalises graph nodes already claimed by another enemy's
route, so when two paths overlap beyond a threshold one enemy reroutes — groups spread
out instead of filing down a single line. `PlatformEntries` lets a designer author
entry points, ordered approach waypoints and cross-platform links per platform.

Seven enemy types ship (Martial Hero soldier, Slime, Bat, Rat, Mimic, NightBorne,
Bringer of Death), differing by animator, sprites and Inspector values — the behaviour
code is shared. The latter five are built and animated but await their AI pass.

### Combat
Damage flows through a single `DamageInfo` struct and `IDamageable` interface, carrying
amount, push direction, stun and crit flags. Attack hitboxes are **driven by the
animations themselves** via `m_IsActive` curves, so the active frames of a swing match
the art exactly. Enemies have 30 HP, telegraph with a soft red tint and a sparkle at
head height, and on death remain physical so corpses fall rather than freezing mid-air.

### Time warp
Three charges, drained by holding right click. While slowed, the camera pulls back to a
stored return point, enemies in range highlight on hover, and left click teleports
behind the marked enemy for a critical strike. Kills refund 1.5 charge. Attack input is
suppressed during the warp so the two control schemes do not overlap.

### Game-state flow
`TimeController` is the **single owner of `Time.timeScale`**. Both the warp slow and
combat hitstop request time changes through it, so the two systems compose instead of
overwriting each other. UI and FX that must keep animating during hitstop run on
unscaled time.

---

## 3. Real-Time Graphics, Tech Art & Polish

- **Rendering:** URP with a global Volume stack — Bloom, Tonemapping, Vignette,
  Chromatic Aberration, Lens Distortion, Motion Blur. Directional + point lighting over
  a graybox arena kept readable by silhouette contrast.
- **`FXKit`** is a single pooled particle service: dust, sparks, embers, stretched
  "soul mote" rods and homing absorb orbs, plus a pooled sprite-animation player. Dot
  textures are generated in code; smoke and landing puffs use the DUST sprite sheets.
- **`SpriteFlash`** swaps to a flat-colour silhouette shader for hit flashes, the
  marked/burning pulse, and a death fade whose glow gutters non-linearly down to dark
  (two incommensurate sines over a squared falloff) rather than fading linearly.
- **`ShockwaveFX`** drives the warp's colour drain and lens warp through the Volume
  stack.
- **Camera:** `CameraFollow` pans on X/Y only, never rotates, with a dead zone and
  velocity look-ahead so the player sits off dead-centre. Screen shake is centred and
  magnitude-capped, built from two incommensurate sines with exponential decay.
- **Animation:** 90+ clips across 8 animator controllers (player plus seven enemies),
  including per-animation collider and hitbox curves.

---

## 4. UI & Audio First Pass

### UI
- **HUD** — pulsing heart container, red health rail, blue time-charge rail.
- **`WarpUI`** — blink-range ring and crosshair cursor, shown only during a warp.
- **`HurtScreenFX`** — brief blood-red edge vignette on damage, on unscaled time so it
  still reads during hitstop.
- **`ElementWheel`** — radial menu on hold-`F`: five element icons around a dark
  backdrop disc, a per-element fill bar (max 4, glowing when full), hover grow-and-glow,
  and a depth-of-field blur separating the menu from the world.

Several of these build their own canvas at runtime, so they need no scene wiring.

### Audio
91 clips are integrated across two dedicated components:

- **`PlayerAudio`** — footsteps, jump, soft/hard landing, air dash, ground roll, slide
  skid, wall jump, attack swings, hit connect, backstab crit, hurt, death, plus warp and
  absorb loops. Uses a 4-voice pool so overlapping sounds do not cut each other off.
- **`EnemyAudio`** — patrol footsteps, marked-state ember crackle loop, both attack
  swings with exertion grunts, weapon impacts, take-hit, death cry and corpse ash decay.
- **`ProceduralSFX`** synthesises effects in code — modal metal resonators, formant
  vocal grunts, filtered noise sweeps, sub-bass impacts and granular ember crackle.

**Carry-over:** no music bed, and no AudioMixer group routing or mixing pass yet.

---

## 5. Playtest Report

### Setup
Two complementary methods were used:

1. **Hands-on play sessions** by team members on the Arena graybox, focused on game
   feel — movement responsiveness, combat readability and camera comfort.
2. **Scripted verification through the Unity CLI**, driving the live Editor. Play-mode
   runs place the player at a known position, inject input through the controller's
   debug overrides, and record pose, velocity and grounded state **every
   `FixedUpdate`** to a log. This catches behaviour that frame-sampling from outside the
   Editor is too coarse to observe, and makes physics claims measurable rather than
   impressionistic.

### Findings and resulting changes

| Finding | Change made |
|---|---|
| Camera shake drifted away from the player | Perlin noise replaced with two incommensurate sines + exponential decay and a magnitude cap, so shake is centred and bounded |
| Characters could come to rest on top of each other | `PhysicsLayers` disables character-vs-character collision |
| Enemies killed mid-air froze in place | Corpses keep gravity and damp their horizontal slide |
| Attack telegraph read poorly (full red tint + crosshair) | Reduced to a slight tint plus a short sparkle at head height |
| Wall mechanics had accumulated too many patches | Wall sliding removed entirely; reduced to a single clear rule — jump near a wall while airborne |
| Ground movement was being cancelled by PhysX friction | Zero-friction `PhysicsMaterial` with Minimum combine |
| Hit detection missed against resting targets | Replaced trigger callbacks with explicit `OverlapBox` polling |
| Sprite facing did not flip under the custom shader | Facing mirrors `localScale.x` instead of relying on `flipX` |

### Performance & stability
Cost control was handled by design rather than late optimisation:

- **`FXKit` pools everything** — particle systems, sprite-animation players and absorb
  orbs are allocated once and reused, so combat does not instantiate per effect. Dot
  textures are generated in code, so the effects carry no texture memory from art.
- **No per-frame allocation in the hot path** — physics probes use `NonAlloc` casts
  against pre-sized buffers.
- **`PlayerAudio` uses a fixed 4-voice pool** instead of spawning sources per sound.
- **Runtime self-assembly** — the flank coordinator and several UI layers create
  themselves on demand, which keeps the scene light and avoids duplicated wiring.

Formal profiler captures (frame-time breakdown and bottleneck analysis) are **not yet
part of this checkpoint** and are scheduled for Phase 3 alongside the enemy-count
stress test, since spawn counts scale per round.

### Priority items for the next iteration
1. **Collider authoring (high).** The physics collider is currently animated per clip.
   Moving to one stable body collider, with attack volumes kept as separate animated
   triggers, will make character-vs-world response fully deterministic.
2. **Behaviour for the new enemies (high).** Five prefabs are built and animated but
   have no AI; the flying types need their own movement model.
3. **Audio mixing (medium).** Route SFX through AudioMixer groups and add a music bed.
4. **Level design (medium).** Finish the arena layout and author platform entry data
   for the new geometry.

---

## 6. Production Update

### Workflow
The team worked collaboratively on GitHub, managing several branches (`main`, `karrar`,
`KaStar`) and integrating work through pull requests into `main`. Feature work was
developed on owner-named branches and merged once playable, keeping `main` in a
runnable state.

### Completed this phase
- Player controller: run, jump, dash/roll, crouch/slide, wall jump
- Deterministic collision, ground detection and hit detection
- Standardised enemy with seven types, A\*-based AI, flank coordination and defensive push
- Menu, settings with rebindable controls, and save/continue persistence
- Round system with intermission, victory and game-over states plus its HUD
- Melee combo system with animation-driven hitboxes, damage, stun and knockback
- Time-warp slow, mark and teleport-ambush execution
- Element absorption and the element wheel UI
- Enemy spawning with round-scaling parameters
- Full FX pass: particles, hit flashes, hitstop, screen shake, post-processing
- HUD, warp UI, damage vignette
- 91 integrated SFX across player and enemy, plus a procedural SFX synthesiser

### Carry-over to Phase 3
- AI for the five newly built enemy types
- Element abilities (the tracking framework is already in place)
- Stable body collider refactor
- Music and audio mixing
- Finish level design and platform entry authoring

### Phase 3 readiness
- Core loop is closed and repeatable — the foundation to build progression on top of.
- Systems are decoupled behind clear seams (`IDamageable`, `TimeController`, `FXKit`,
  `ElementAbsorber`), so new content extends rather than rewrites.
- Enemies are data-driven: new types need an animator, sprites and Inspector values,
  not new behaviour code.
- Spawning already accepts round number, scaling and per-round overrides, so wave
  progression is a matter of driving it.
- Verification tooling (scripted play-mode runs with per-frame logging) is in place and
  reusable for regression checks.
