# Architecture and Contract

Blazor WASM (.NET 10), client-only, patterned on [Iron Crypt](../../../iron-crypt). No asset files, no new libraries. Sound is synthesised with WebAudio. Rules: [[Design/Core Loop]].

## Layout and owners

| Path | Owner |
|---|---|
| `Cinderhook.Client/Game/` | engine |
| `Cinderhook.Client/` everything else (`Pages/Game.razor`, `wwwroot/`, csproj, Dockerfile), root `nginx.conf` | frontend |
| `Cinderhook.Tests/` (xunit, references the client) | tester |

Namespaces: `Cinderhook.Client.Game`, `Cinderhook.Client.Pages`, `Cinderhook.Tests`. `dotnet run` port 5312.

## Engine API (`Cinderhook.Client.Game`)

Headless: no interop, DOM, Blazor or clock. Randomness only from the seed. `System.Numerics.Vector2`.

```csharp
public readonly record struct InputState(
    Vector2 Move,     // x: -1 left, 1 right. y: -1 up (reel in), 1 down
    Vector2? Aim,     // mouse world position; null for keyboard/touch
    bool Jump, bool Hook, bool Shoot, bool Kick);   // held state; the engine finds presses and releases

public readonly record struct Ledge(float X, float Y, float Width, int Floor, bool IsLanding, Vector2 Anchor);
// X = left edge, Y = top. Floor = the floor it belongs to. Anchor is also in Rings (unused on the start ledge).

public sealed class Player
{
    public Vector2 Pos, Vel;
    public int Facing;          // -1 or 1
    public bool Grounded;
    public Vector2? HookedTo;   // ring position while attached
    public float RopeLength;
    public int Hearts, Ammo;
    public float Invuln, KickTime, ReloadTime;  // seconds left
    public bool Diving;
}

public enum EnemyKind { Crawler, Wisp }
public enum EnemyState { Idle, Windup, Attack, Recover }

public sealed class Enemy
{
    public EnemyKind Kind;
    public Vector2 Pos, Vel;
    public int Hp;
    public EnemyState State;
    public float Timer;     // seconds left in State
    public float Flash;     // seconds left of hit flash
}

public sealed class Bullet { public Vector2 Pos, Vel; public float Life; }

public enum GameEventType
{
    Jumped, Landed, Hooked, Released, Shot, Kicked, KickHit, EnemyHit, EnemyKilled,
    Hurt, LavaBounce, FloorCleared, Reloaded, GameOver
}
// Value: EnemyKilled = points; FloorCleared = new floor number; otherwise 0.
public readonly record struct GameEvent(GameEventType Type, Vector2 Pos, int Value);

public sealed class Engine
{
    public const float Dt = 1f / 120, Width = 540, ViewHeight = 720;

    public Engine(int seed);                 // new run; player stands on the start ledge
    public void Step(in InputState input);   // advances exactly Dt; no-op when IsOver

    public Player Player { get; }
    public List<Ledge> Ledges { get; }       // bottom to top; ones far below the lava may be removed
    public List<Vector2> Rings { get; }
    public List<Enemy> Enemies { get; }
    public List<Bullet> Bullets { get; }
    public Vector2? HookTarget { get; }      // ring a press would grab now
    public float LavaY { get; set; }
    public float HitStop { get; }            // seconds left; Step only counts it down
    public int Score { get; }
    public int Kills { get; }
    public int Floor { get; }                // starts at 1
    public int Combo { get; }                // starts at 1
    public bool IsOver { get; }
    public List<GameEvent> Events { get; }   // Step appends; the caller reads and clears

    public void GenerateUpTo(int floor);     // builds floors in advance (tests); Step calls it as needed
}
```

Public lists and fields let tests arrange scenes; the UI only reads (except clearing `Events`). The engine keeps at least one floor generated above the current one. During hit-stop, presses are remembered and act when it ends.

## Who draws

- **JS canvas** (`wwwroot/js/gameInterop.js`, 2D context): everything in the world, plus camera, shake, particles and sound. Logical view 540 x 720 scaled to fit, sharp on high-DPI.
- **Blazor** (`Pages/Game.razor`): menu, HUD (hearts, ammo, floor, score, combo), pause, game over, leaderboard, touch buttons.
- **Loop:** `requestAnimationFrame` → `[JSInvokable]` tick with elapsed seconds and input → C# runs `Step` for each whole `Dt` in an accumulator (cap 0.05 s per frame) → returns one flat `float[]` snapshot and the drained events. The format is private to the frontend. A button pressed and released between frames must still reach one `Step` as held.
- **Camera:** y follows `Player.Pos.Y` (player at 60% of the view height), smoothed, never showing less than the player; presentation only.
- **M1 sfx:** jump, hook, shot, kick hit, kill, hurt, lava, floor cleared. Mute toggle in `localStorage["ch_muted"]`. Start audio on the first user gesture.

## Input

| Action | Keys | Mouse | Touch | Alternates |
|---|---|---|---|---|
| Move | A D | | left pad | arrows |
| Reel up / down | W S | | left pad | arrows |
| Jump | Space | | button | |
| Hook (hold) | Shift | right (hold) | button | K |
| Shoot (hold) | Q | left (hold) | button | J |
| Kick (down + kick dives) | F, E | | button | L |
| Pause | P, Esc | | button | |

The main scheme is left hand on WASD, right hand on the mouse. Shift and Q cover touchpads that make holding a click awkward.

`Aim` is set only while a mouse button is held or the mouse moved in the last 2 s. Mouse buttons work anywhere on the page during play. Suppress the context menu. Multi-touch must work (hold pad + hook + shoot). Release everything on blur; pause when hidden. Touch buttons show only on touch devices and hide again when a mouse is used.

Controls are listed on the menu, the pause screen and (wide desktop) beside the tower. Floor 1 shows one-line hints, each cleared by doing what it asks.

## Tests must cover

- Climb guarantee, static: many seeds, 5 floors, every ledge satisfies the constraints in [[Design/Core Loop]].
- Climb guarantee, bot: enemies cleared, `LavaY` far below. Stand on a ledge, walk to the point nearest the next anchor, aim at it, hold Hook until settled, release, assert landed on the next ledge.
- Coyote time, jump buffer, rope never longer than its length, combo, lava bounce.

## Score and portal

Same contract as every game (portal `Tech/Architecture.md`).

- `POST api/scores` `{ Value = Score, Kills = Kills, Level = Floor }`, `Authorization: Bearer <localStorage["jwt"]>`, once per run at game over; guests are not submitted.
- `GET api/leaderboard`, `GET api/scores/me`.
- Game slug `cinderhook`; `nginx.conf` proxies the three paths to `portal-auth:5001`.
- `index.html` keeps the literal `<base href="/"` and picks up `#portal_token=` like Iron Crypt.
- Local best in `localStorage["ch_highscore"]`.
