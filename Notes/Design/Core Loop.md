# Core Loop (M1)

Hook a ring → swing and reel up → land, fight → reach the floor's wide landing → next floor, faster lava. Run ends at 0 hearts.

Units are pixels and seconds. y grows downward, so climbing goes negative. World width 540, view 540 x 720. All numbers are constants in `Game/Tuning.cs`.

## World
- **Ledges** are one-way: pass up through them, stand on top. Nothing blocks the hook.
- **Walls** at x=0 and x=540 are solid; hitting one keeps -0.3 x of vx.
- **Rings** are the only things the hook grabs.

## Movement
Player box 20 x 32, `Pos` is its centre.

| Rule | Value |
|---|---|
| Run speed | 240 |
| Ground accel / stop decel | 2400 / 3000 |
| Air accel / no-input decel | 1400 / 200 |
| Gravity rising / falling | 1600 / 2100 |
| Max fall | 900 |
| Jump velocity | -600 (about 112 high) |
| Jump released while vy < -200 | vy x 0.5, once |
| Coyote time | 0.10 |
| Jump buffer | 0.12 |
| Down + Jump on a ledge | drop through |

Air speed above 240 (from a swing) is kept: holding that direction never slows you, only no input or the opposite input does.

## Grapple
- Range 300. Press and hold to stay attached, let go to release (velocity kept). Attach is instant.
- **Ring choice:** with `Aim`, a ring within 16 of the aim point, else the ring with the smallest angle to it, within 35 degrees. Without: standing with no direction held picks the next ledge's anchor (if in range); otherwise, among rings at least 20 above the player, the one closest to `(Pos.X + 150*Move.X, Pos.Y - 220)`; if none is above, the closest to that point. The ledge you stand on never offers its own ring. The current choice is exposed so it can be highlighted before pressing.
- Rope starts at the current distance. It **auto-reels** at 220/s; Up reels at 450/s; Down pays out at 250/s (and stops auto-reel). Length 40..300.
- Rope constraint: after integrating, if farther than the length, move back onto the circle and remove outward velocity. While reeling and taut, inward speed is at least the reel speed.
- Left/Right pump the swing: 900 accel. Gravity 1600. Speed cap 900.
- At length 40 with no Left/Right: velocity x exp(-4*dt), so you settle.
- **Jump while attached:** release, vy = min(vy - 300, -480), vx x 1.1. Holding the hook does not re-attach; press again.
- While attached you never land on ledges and are not grounded.

## Gun
- 6 shots, 0.16 apart (hold to fire). Bullet speed 900, life 0.45, damage 1.
- Aim: `Aim` if given, else nearest enemy within 360, else facing.
- Firing downward (aim y > 0.5) in the air: vy = min(vy, 0) - 90. A short hover.
- Empty: reloads in 1.0. Landing or a kick hit refills at once.

## Kick
- Active 0.18, cooldown 0.35. Hitbox 36 x 30 in front.
- In the air adds 260 in the facing direction. **Down + kick** in the air is a dive: vy = 700, hitbox below, active until landing or a hit (detaches the hook).
- Hit: 2 damage (4 if speed was over 450), enemy knocked back 400, player bounces vy = -520, gun refilled. One hit per enemy per kick. The player cannot be hurt by the enemy being kicked.

## Feel (hit-stop, in the engine)
Kick hit 0.07 · kill 0.05 · player hurt 0.12 (take the longest, never add). Screen shake is drawn by the frontend: hurt 8 px, kick kill 6, shot kill 3, lava 10, dive landing 4; decays in 0.25.

## Health
4 hearts. Damage: 1 heart, 1.2 invulnerable, knocked 250 sideways and -300 up, hook detached.

## Enemies (M1)
- **Crawler** 24 x 18, 2 HP. Patrols its ledge at 50. Player on the same ledge (feet within 4 of its top) within 140: winds up 0.35, charges at 150, stays on the ledge. Touching hurts.
- **Wisp** 22 x 22, 1 HP, flies. Hovers. Within 260 drifts closer at 70. Within 120 winds up 0.5 (stops, flashes), dashes 380 for 0.35, recovers 0.8. Touching hurts.
- Per floor: 2 Crawlers and 1 Wisp, +1 each per floor, caps 8 and 6. Enemies more than 600 from the player vertically are frozen.
- **Floor 1 is gentle:** no enemies on the first four ledges, windups 0.3 longer, Wisps dash at 260.
- **Fair landings:** Crawlers keep at least 50 from their ledge's anchor x (where a climber drops in) while patrolling; ledges without that room get none. They still charge through it.

## Lava
- Starts at y=320, waits 4 s.
- Speed min(28 + 8*(floor-1), 90). Three times that while more than 650 below the player.
- Feet touching it: -1 heart (none if invulnerable), launched vy = -1100 (about 380 high), hook detached, gun refilled, lava pauses 1.5.
- Reaching a landing (standing on it or passing above it): heal 1, floor + 1, LavaY = max(LavaY, landing.Y + 500).

## Floors and the climb guarantee
Start ledge: full width at y=0. Each floor is 10 route ledges then a full-width landing. Every ledge above the start has an **anchor ring** at `Y - 90`.

For each ledge after `prev`:
1. `dy = prev.Y - Y`, random 80..170. Width 100..180 (landing 540).
2. `hmax = sqrt(270^2 - (dy + 74)^2)` (270 = 0.9 x range; 74 = 90 minus half the player).
3. Anchor x: random in `[max(40, prev.Left - hmax), min(500, prev.Right + hmax)]`.
4. Ledge x: random so the anchor is at least 20 inside both ends and the ledge stays within 0..540.

Why it is always climbable: from the closest point on `prev` the anchor is within range; reeling to 40 leaves your feet 34 above the new ledge; releasing drops you onto it. No geometry can block this.

30% of steps also get one bonus ring (anywhere between the two ledges, x 40..500) for swinging lines.

## Score
- 1 point per 10 px of new highest height.
- Kill: 100 x combo. Combo starts at 1, +1 per kill made while airborne (cap 8), back to 1 on landing. A lava launch does not reset it.
- Floor cleared: 500 x the floor just cleared.
