# Phase 3 — Final Build & Presentation

**Project:** ForgottenKing — a 2.5D shadow-themed action game
**Engine:** Unity 6000.6.0f1, Universal Render Pipeline 17.6.0
**Target:** WebGL (Brotli-compressed), played in browser

---

## 1. Final Build Summary

**Play it here:** https://play.unity.com/en/games/d7618323-64a5-4833-9a57-34919d7acded/forgotton-king-project

No install required — the build loads in any modern desktop browser. First load pulls
roughly 29 MB, so give it a moment on a slow connection. A gamepad is detected
automatically if one is plugged in.

### Build composition

| File | Size |
|---|---|
| `WebBuildFinal.data.br` | 23.1 MB |
| `WebBuildFinal.wasm.br` | 6.6 MB |
| `WebBuildFinal.framework.js.br` | 68 KB |
| `WebBuildFinal.loader.js` | 28 KB |
| **Total** | **~29 MB** |

### Controls

| Action | Keyboard / Mouse | Gamepad |
|---|---|---|
| Move | `A` / `D` | Left stick |
| Jump | `Space` | A / Cross |
| Dash | `Left Shift` | Right shoulder |
| Crouch / Slide | `S` | B / Circle |
| Attack | Left click | X / Square |
| Time warp | Hold right click | — |
| Absorb / Interact | `E` | — |
| Use stolen ability | `Q` | — |
| Pause | `Escape` | — |

Every binding is remappable in Settings, keyboard and gamepad separately.

### What is playable, start to end

Nine scenes in the build, forming a chapter progression:

- **Chapter 0 — Kingdom Town.** Prologue; the Forgetting. Story interactables, no combat.
- **Chapter 1 — Forbidden Library.** A two-lever light puzzle unseals the Scholar's desk
  and four journal pages.
- **Cave Hub.** The hub. Sealed chamber door, keyholes, arena portals.
- **Chapter 3 — Dead Forest (Arena I).** Five curated levels ending in **The Warden**.
- **Chapter 4 — Sunken Crypt (Arena II).** Five levels ending in **The Royal Guard**.

**Win / fail.** Fail is the player reaching 0 HP: the death state latches, control locks
and the end card appears. Win is clearing an arena's five levels and claiming its key.
`SpawnController` runs a round state machine — Idle / Intermission / Victory / GameOver —
with a live enemy counter, an intermission countdown between rounds and an `OnGameOver`
event. `RoundUI` carries the round number, remaining count and the centre banners.

**Endless mode.** Clearing an arena unlocks it for endless replay from the hub. Levels
continue past five, a boss returns every fifth level, and enemy count and stats climb
with the level. The furthest level is stored **per arena** and shown above that arena's
portal in the Cave Hub.

### Core systems

60 scripts, 32,119 lines. Most systems install themselves through
`RuntimeInitializeOnLoadMethod` rather than being wired per scene — 17 do — which is why
adding a scene needs no manual setup.

- **Controls and movement:** run with acceleration, jump with 0.10 s coyote time and a
  0.10 s input buffer, gravity-immune dash (roll grounded, dash airborne), crouch that
  becomes a slide above run speed, wall jump.
- **Combat:** two-hit melee string with a 0.32 s combo window, animation-driven hitboxes,
  damage / stun / knockback through one `DamageInfo` struct and an `IDamageable` interface.
- **Time warp:** three charges; hold right click to slow the world, mark an enemy, blink
  behind it for a critical. Kills refund charge.
- **Stolen abilities:** absorb a fallen enemy to take its signature move — Soldier Dash
  Slash, Slime Leap Slam, Rat Burrow Ambush, Bat Flight Swoop.

---

## 2. Visual Production Pass

### Rendering and lighting

The project renders sprites through the **3D Universal Renderer**, not the 2D renderer,
with unlit sprite materials. That rules out `Light2D` entirely, so atmosphere is built
from three things that work without lit materials:

1. **Per-scene grading.** `SceneAtmosphere` installs a Volume at priority 120 above each
   scene's own, with its own colour filter, contrast, saturation, exposure, vignette and
   bloom. The town is warm and hazy; the library is gold lamplight in a dim archive with
   a 0.42 vignette; the Cave Hub is cold and close; the Dead Forest is drained and foggy;
   the Sunken Crypt is green-blue with a 0.50 vignette and bloom at a 0.78 threshold.

2. **Aerial perspective.** Layered pixel-art backdrops read flat because the furthest
   hill is as saturated as the nearest wall. Each named depth layer is pushed toward the
   scene's haze colour by its distance and darkened slightly. This was the single largest
   improvement to the town's sense of space.

3. **Practical lights.** Braziers, gothic windows, chamber lights and portals get soft
   additive halos that breathe on two detuned sine waves, so firelight never pulses on a
   visible loop. Intensity is scaled per scene — a street brazier in daylight runs at
   0.28 of the value the same prop uses underground.

### VFX

`FXKit` is one pooled particle service — dust, sparks, embers, stretched motes, blink
shards and homing orbs — with textures generated in code rather than imported.

Impact is built in three layers so a hit reads instantly and clears instantly: a soft
flash at the contact point (0.085 s), fast white-hot specks (0.16 s), and chunkier debris
in the **victim's element colour** that arcs behind the enemy, lands on the floor and
fades (1.15 s). Element colour comes from `ElementColors.Of()`, so what flies off a fire
enemy differs from an ice one. Enemies also take a 0.035-unit lateral shudder for 0.09 s.

The teleport leaves a streak of stretched four-pointed shards along its path plus a faint
smoky afterimage of the player at the departure point that fades and sheds smoke.
Ability activation is a white-core flash, the ability's icon punching in above the head
with an overshoot, and a faint aura held in the ability's colour for as long as the power
runs.

Particle collision uses the built-in module against Ground and Wall only, at **High**
quality — the only setting that raycasts per particle; Medium and Low approximate the
world with cached planes and missed the floor entirely.

### Animation and camera

92 animation clips across 9 animator controllers. Seven enemy types share one behaviour
codebase and differ only by animator, sprites and Inspector values.

The camera pans on X/Y only, never rotates, and uses a dead zone with velocity
look-ahead so the player sits off dead-centre. Screen shake is **sample-and-hold**: the
offset snaps to a new random direction 34 times a second and holds there. A sine sweeps
smoothly through every position in between, which read as floaty; holding each position
makes the camera look struck. Successive steps are mirrored so the pair averages to zero
and shake can never leave the camera off the player.

### Type and UI

Six faces, assigned by role rather than by file, in one `GameFonts` class. Handwriting —
a distressed serif, the only face with true lowercase — carries the logo and headline
sizes only; below 30px it turns to mush, so a `ForSize()` helper enforces the rule in one
place. Strong, a high-contrast serif, carries buttons, prompts, parchment body and the
world signs. Every prompt line gets two shadows — a tight 1px for legibility over busy
pixel art and a wider 2px for depth — while parchment text gets none, since the page is
already high contrast.

Papers rise and fade rather than snapping on, and characters get blob shadows that
raycast to the floor and shrink with height, so a jump visibly leaves the ground.

---

## 3. Audio Production Pass

105 clips. Audio is event-driven from the systems that own the events rather than from
animation callbacks.

- **`PlayerAudio`** — footsteps, jump, soft and hard landing, air dash, ground roll,
  slide skid, wall jump, attack swings, hit connect, backstab crit, hurt, death, plus
  warp and absorb loops. A 4-voice pool prevents overlapping sounds cutting each other.
- **`EnemyAudio`** — patrol footsteps, marked-state ember crackle loop, both attack
  swings with exertion grunts, weapon impacts, take-hit, death cry, corpse ash decay.
- **`ProceduralSFX`** synthesises effects in code — modal metal resonators, formant vocal
  grunts, filtered noise sweeps, sub-bass impacts, granular ember crackle.

**Music.** `MusicManager` carries one looping bed per scene across loads and crossfades
between them. Walking between two scenes that share a track does not restart it. The
main menu has its own bed; rather than fight it, the scene bed ducks to silence whenever
a menu is up, and only part-way — to 0.55 — while a letter or conversation is open,
because reading should dip the music rather than kill it.

**Spatial audio.** Enemy sources run at `spatialBlend = 0.6`: positional enough to tell
which side a swing came from, without the volume collapsing at arena distances. Player
and UI audio are fully 2D, since those events are about the player rather than a point in
the world.

**Mixing.** Volume is managed by three buses in `GameSettings` — master, SFX and UI —
each exposed in Settings and persisted. **There is no AudioMixer asset**; levels are
applied per source in code. This works and is adjustable, but it means no bus-level
effects (compression, ducking, reverb zones) and is the clearest remaining gap in the
audio pass.

---

## 4. Performance & Optimization

### What was measured

Build composition was measured directly from the shipped artefact (table in §1). The
browser console was used to diagnose runtime failures in the hosted build.

**Honest limitation:** we did **not** capture a Unity Profiler trace of the WebGL build,
and no frame-time target was verified on declared hardware. The optimisation work below
was done by design and by reasoning about cost, not in response to profiler evidence.
This is the weakest part of the submission and the first thing we would fix given more
time — see the postmortem.

### Optimisations applied

Cost was controlled structurally rather than by late tuning:

- **Pooling throughout `FXKit`.** Particle systems, the sprite-animation player and the
  absorb orbs are allocated once and reused, so combat instantiates nothing per effect.
  Dot and shard textures are generated in code, so effects carry no texture memory.
- **No per-frame allocation in the hot path.** Physics probes use `NonAlloc` casts
  against pre-sized buffers.
- **Fixed 4-voice audio pool** rather than spawning an `AudioSource` per sound.
- **Enemy count flattens at 11** in endless runs. Past that the screen stops being
  readable, so difficulty escalates through stats instead — a readability decision that
  also caps per-frame AI and animation cost.
- **Streaming music.** The six beds import as Streaming / Vorbis at 0.7 quality rather
  than decompressing into memory; the short ability sting stays decompressed.
- **Runtime self-assembly.** Systems create themselves on demand, keeping scenes light
  and avoiding duplicated wiring across nine scenes.

### Known cost we chose not to pay down

Both videos exist twice — in `Resources/Video` for the Editor and desktop path, and in
`StreamingAssets` for WebGL. That is ~5.9 MB of the build that WebGL cannot decode and
will never use. Removing the Resources copies would shrink the download, at the cost of
the Editor preview path.

---

## 5. Bug Triage & Stability Log

Severity: **P1** blocks play · **P2** visible defect · **P3** polish.

| # | Issue | Sev | Status | Resolution |
|---|---|---|---|---|
| 1 | Menu portal video is a black screen in the hosted build | P2 | **Open — mitigated** | Unity Play's CDN returns 404 for `StreamingAssets/*`. Verified our `Build.zip` *does* contain the file, so the build is correct and the host is not serving it. Added the `errorReceived` handler the portal players never had, plus a 6 s deadline, so a dead video now reveals the live scene behind the menu instead of black. |
| 2 | Particle collision never worked | P2 | Fixed | Quality was `Medium`, which approximates the world with cached planes and missed the floor; only `High` raycasts per particle. Collision radius was also scaled to 0.35, letting fast debris tunnel. |
| 3 | Every generated particle drew as a white rectangle | P2 | Fixed | A material built in code from `URP/Particles/Unlit` never sampled its `_BaseMap`. Moved to `Sprites/Default` and `Legacy Shaders/Particles/Additive`, which sample `_MainTex` from a bare constructor. |
| 4 | Endless mode never engaged; arenas always ended at level 5 | P1 | Fixed | It was wired to `SpawnController`'s round counter, but the arenas run their own `BeginLevel()` loop against a `TotalLevels = 5` constant. Reworked in both arena controllers. |
| 5 | Return portal and next-level portal both lit in endless | P2 | Fixed | The exit was opened at the start of every endless level. It is now shut for the whole run; leaving is by death or quitting. |
| 6 | New game did not clear endless unlocks | P2 | Fixed | The reset lived in `ClearAllSaveData()`, which nothing calls. Moved to `StartRunFromFreshScene`. |
| 7 | Characters could stand on each other and fall forever | P2 | Fixed | `Physics.IgnoreLayerCollision` for Player↔Enemy and Enemy↔Enemy. |
| 8 | Screen shake drifted off the player | P2 | Fixed | Perlin noise is not zero-mean. Replaced with mirrored sample-and-hold plus a magnitude cap. |
| 9 | Ground friction cancelled movement | P1 | Fixed | Zero-friction `PhysicsMaterial` with Minimum combine. |
| 10 | Attack hit detection missed resting targets | P1 | Fixed | Trigger callbacks are unreliable against sleeping rigidbodies; replaced with explicit `OverlapBox` polling in `FixedUpdate`. |
| 11 | Title screen label and save badge overlapped | P3 | Fixed | Both owned the full button rect; each now owns a slice of the width. |
| 12 | Input System exceptions after rebinding | P2 | **Open** | `Map/Control/Binding index out of range` and `NullReferenceException` from `InputActionState`, consistent with rebinding actions while live. Does not block play; not yet traced to a specific call. |
| 13 | `BoxCollider does not support negative scale` warnings | P3 | **Open — accepted** | A consequence of mirroring `localScale.x` to face, which the custom sprite shader requires since it ignores `flipX`. Cosmetic log noise. |

### Stability gaps we are declaring honestly

- **Endless mode has not been played end to end.** The progression, boss cadence and
  record-keeping were verified by direct measurement of the scaling functions and the
  unlock path, not by a full playthrough past level 5.
- One `NullReferenceException` appeared after forcing the video-failure path by
  reflection mid-session. We believe it is an artefact of invoking it out of sequence,
  but it is not proven.

---

## 6. Final Presentation Package

### Demo plan (8 minutes)

1. **Open on the main menu** (0:30) — title treatment, settings, remappable controls.
2. **Kingdom Town** (1:00) — prologue beat; point out aerial perspective on the hill
   layers and character drop shadows as the depth pass.
3. **Forbidden Library** (1:30) — the two-lever puzzle, a journal page opening with the
   rise-and-fade animation, and the scene's gold grading against the cave's cold.
4. **Dead Forest** (3:00) — the core loop: combat, hit feedback, time warp into a
   teleport ambush, absorb a fallen enemy, then `Q` for the stolen ability. Finish on
   The Warden.
5. **Endless** (1:00) — re-enter the cleared arena, show the best-round badge above the
   portal and the boss cadence.
6. **Close** (1:00) — one slide on what we would do next.

**Driver:** one person on the build, one narrating. Rehearse once against the hosted
build, not the Editor — they differ (see issue 1).

### Fallback video

**Not yet recorded.** This is an outstanding deliverable. It must be captured from the
**hosted WebGL build**, not the Editor, so it matches what the audience will see — the
menu video difference makes an Editor capture misleading. Target 3–4 minutes following
the demo plan above.

### Repository cleanup

41 commits across `main`, `karrar` and `KaStar`, integrated through pull requests into
`main`. Remaining before the final tag:

- [ ] Record and link the fallback demo video
- [ ] README with controls, build steps and team roles
- [ ] Publish a release tag for the submitted build
- [ ] Commit the final-polish assets and scene changes still in the working tree
- [ ] Decide on the duplicated video assets (§4)

---

## 7. Team Postmortem

### What worked

**Self-bootstrapping systems.** Seventeen systems install themselves at runtime. Adding
a scene meant no wiring, and the music, atmosphere and endless layers were dropped across
nine scenes without editing a single one. This paid for itself repeatedly.

**Data-driven enemies.** Seven enemy types share one `Enemy` component and one behaviour
codebase; they differ by animator, sprites and Inspector values. Adding five enemies late
in the project cost art-pipeline time, not engineering time.

**Narrow seams.** `IDamageable`, `TimeController` as the single owner of `Time.timeScale`,
and `FXKit` as the only particle service meant new content extended the game instead of
rewriting it. Hitstop and the time warp compose correctly because exactly one thing owns
the clock.

### What failed

**We did not profile.** The optimisation work is defensible by reasoning but unproven by
measurement, and the rubric rightly asks for evidence. We should have captured a WebGL
profiler trace as soon as the first web build existed, not treated profiling as a final
step we ran out of time for.

**Silent failures cost us the most time.** Three separate bugs — particles drawing as
white rectangles, particle collision never firing, and the menu video — all failed
*quietly*. The particle material never sampled its texture and reported nothing. The
collision module silently did nothing at Medium quality. The video player had no
`errorReceived` handler, so a 404 looked identical to a design choice. Each took far
longer to find than to fix. The lesson is to wire the error path first.

**Wrong-layer assumptions.** Endless mode was built against `SpawnController`'s round
counter when the arenas drive their own level loop. It compiled, ran and did nothing
visible. Reading the thing you are extending before extending it would have saved a
whole iteration.

**Testing in the Editor is not testing the build.** The video bug only existed in WebGL,
because the Editor path loads a `VideoClip` that WebGL cannot decode. Anything
platform-specific needs to be checked on the platform.

### What next

1. **Profile the WebGL build** and publish a frame-time budget — the clearest gap.
2. **Resolve the hosted video**, either by moving the file to a host that serves it or
   by pointing the player at an external URL.
3. **Play endless to level 20+** and tune the curve against real play rather than the
   scaling functions alone.
4. **Add an AudioMixer** so SFX, music and UI are real buses with compression and ducking.
5. **Trace the Input System rebind exceptions** to a specific call and fix the root cause.
6. **Stable collider refactor** — the physics collider is animated per clip, which is
   fragile; one body collider with attack volumes as separate triggers would be sturdier.
