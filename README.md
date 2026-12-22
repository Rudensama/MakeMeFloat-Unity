# Make Me Float

Two balloon characters tied by a hose. Co-op physics platformer.
Unity 6000.6 · URP · Input System.

## Layout

```
Assets/_Game/Scripts/
  Runtime/            MakeMeFloat.asmdef (everything the game needs)
    Character/        hub + movement modules, BalloonContracts (small interfaces)
    Abilities/        BalloonInflation (float partner), BalloonGrab
    Combat/           weapons, their actions, projectiles, hits, practice dummy + cannon
    Pair/             BalloonTube (rope), HoseRenderer, PairRespawn
    Visual/           rig, ragdoll limbs (+ arm pose, knot flap), gait, face, eyes, breathing, skin, dust, ground marker
    Input/            LocalBalloonInput (keyboard + gamepads)
    Camera/           CoopCameraRig
    Level/            GrabPoint, MovingPlatform, LevelSettings
  Debug/              BalloonTestHarness (overlay, test-only)
  Editor/             prefab + test scene builders
Assets/_Game/Prefabs/ Characters (Balloon_P1, Balloon_P2, BalloonPair), Combat, Level, System
```

## How a character works

`BalloonCharacter` is the hub. It owns the rigidbodies, the partner link and the input.
It does no movement itself. Each feature is its own component (`BalloonModule`).
A module registers a physics step, and the hub runs the steps in a fixed order every `FixedUpdate`:

| Order | Step | Component |
|---|---|---|
| 100 | jump state | `BalloonJump` |
| 110 | gravity, terminal fall | `BalloonGravity` |
| 200 | ground probe, coyote | `BalloonGroundSensor` |
| 300 | steer direction | `BalloonLocomotion` |
| 400 | turn to face | `BalloonFacing` |
| 500 | move, tow, walls/steps | `BalloonLocomotion` + `BalloonObstacles` |
| 600 | brace (resist drag) | `BalloonBrace` |
| 700 | jump launch | `BalloonJump` |
| 1000 | abilities | `BalloonInflation` |

Order numbers live in `BalloonSteps`. Remove a module and its feature is gone; the rest keeps working.
Each module's tuning lives on that module, not on the hub.

Visual components only read state. They never drive movement.
Simple ones (rig, gait, breathing, arm pose, knot flap) read the character through `IBalloonState` only.

**Components don't write into each other.** Each one asks for what it needs through a small interface
(`BalloonContracts.cs`). Any component on the character can implement one and is picked up automatically:

| Interface | Implemented by | Read by |
|---|---|---|
| `IFaceTargetSource` | `BalloonGrab` | `BalloonFacing` |
| `IAirJumpSource` | `BalloonGrab` | `BalloonJump` |
| `IGravityModifier` | `BalloonJump` | `BalloonGravity` |
| `IHandTargetSource` | `BalloonGrab`, `BalloonWielder` | `BalloonArmPose` |
| `IArmReachSource` | `BalloonArmPose` | `BalloonGrab` |
| `IHeadOffsetSource` | `BalloonBreathing` | `BalloonVisualRig` |
| `IBodyPoseSource` | `BalloonActionPose` | `BalloonVisualRig`, `BalloonRagdoll`, `BalloonWielder` |
| `IBalloonState` | `BalloonCharacter` | visuals |

Example: a wind zone that makes you heavier is one component implementing `IGravityModifier`.

## Hook up

**Input.** Call `character.SetInput(BalloonInput)` once per frame. Use any source: local devices, AI, network.
`LocalBalloonInput` is the local version. Swap it out for your own.
Presses are latched until a module uses them, so frame-rate doesn't matter.

**Events** for audio, VFX, UI:

| Component | Event |
|---|---|
| `BalloonJump` | `Jumped` |
| `BalloonGroundSensor` | `Landed(fallSpeed)` |
| `BalloonInflation` | `StateChanged(state)` |
| `BalloonGrab` | `Grabbed(point)`, `Released(point)` |
| `BalloonWielder` | `PickedUp`, `Dropped`, `Refused` (can't use it), `Jolted` (hit, block, cast) |
| `BalloonHitReaction`, `HitTarget` | `WasHit(hit)`; `HitTarget` also `Defeated(hit)` |
| `PairRespawn` | `Respawned` |

**Read state** from the hub: `IsGrounded`, `IsFloating`, `MoveSpeed`, `Center`, `FeetY`,
or from a module directly: `character.Jump.IsRising`, `character.Locomotion.IsBeingTowed`.

**New ability:** derive from `BalloonModule`, override `Register` → `Step(on, order, Run)`,
add it to the prefab. Read a button with `Character.ConsumePress(BalloonButtons.X)`.

**Level props:** add `GrabPoint` to anything grabbable. `MovingPlatform` carries characters.
Put one `LevelSettings` per scene (side-on vs 3D camera and movement).

## Combat

`BalloonWielder` carries one weapon at a time. Anyone can pick up and carry any weapon; `canUse` says which kinds work.

| Kind | Weapons | Used by |
|---|---|---|
| `Tool` | pickaxe, hammer | both |
| `Combat` | sword, shield (hold) | Gus |
| `Magic` | wand (fireball), staff (bubble) | Poe |

**Swings:** tools and the sword do a 3-hit combo (`MeleeAction.swings`). Press again to go on; the third is the finisher (more damage and knockback).
**Body motion:** each action says what the whole body does (`windUpBody`, `strikeBody`, `castBody`, ...); `BalloonActionPose`
springs the torso, head and feet to it on top of the movement. Its `strength` scales everything (0 = off). Look only, except that the held weapon moves with the torso.

**New weapon:** `Weapon` + one `WeaponAction` (`MeleeAction`, `ShieldAction`, `FireballAction`, `BubbleAction`, or your own).
Grip at the origin, Y along the weapon, Z on the side that hits.
**New enemy / breakable:** implement `IHittable`, or use `HitTarget` for health.
Characters are knocked back by hits (`BalloonHitReaction`); they have no health. The pair can't hurt each other.

## Prefabs

Scenes hold prefab instances only. Nothing is spawned at runtime.
Use `BalloonPair` (P1 + P2 + hose + respawn), plus `CoopCamera`.
Tune in `Balloon_P1` / `Balloon_P2`. `BalloonPair` picks the changes up.

Menu **Make Me Float**:
- *Rebuild All Prefabs (overwrite)*: regenerates everything from code defaults. This wipes inspector tuning.
- *Build … Test Scene*: the edge-case / high-angle / side-on test levels.
- *Add Grab Station / Add Combat Station To Open Scene*.
- *Reset Weapon Motion (overwrite)*: puts the swings and body motion of all weapons back to the code defaults.

## Copy to another project

1. Copy `Assets/_Game` (keep the `.meta` files).
2. Install the **Input System** package.
3. Add the layer **BalloonLimb** (any free slot). Collisions are set up at runtime; nothing else needed.
4. Optional: delete `Scripts/Debug` and `Scripts/Editor` if you don't want the test tools.

## Controls (LocalBalloonInput)

| | P1 keys | P2 keys | Gamepad |
|---|---|---|---|
| Move | WASD | Arrows | Left stick / d-pad |
| Jump (hold = higher) | Space | Right Ctrl | South |
| Float partner | V | I | West / RB |
| Brace | Left Shift | Right Shift | LT / LB |
| Grab / let go, pick up / drop weapon | B | O | RT / East |
| Use weapon (hold = shield up) | N | P | North |

Two pads give one pad each. Keyboard halves always work.

## Known limits

- Limb collisions are ignored only against bodies that exist at `Start`. Rigidbodies spawned later can hit the limbs.
- The rope doesn't collide with its own characters (by design).
- The sign/debug text uses legacy `TextMesh`.
