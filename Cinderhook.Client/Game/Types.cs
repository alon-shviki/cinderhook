using System.Numerics;

namespace Cinderhook.Client.Game;

public readonly record struct InputState(
    Vector2 Move,     // x: -1 left, 1 right. y: -1 up (reel in), 1 down
    Vector2? Aim,     // mouse world position; null for keyboard/touch
    bool Jump, bool Hook, bool Shoot, bool Kick);   // held state; the engine finds presses and releases

public readonly record struct Ledge(float X, float Y, float Width, int Floor, bool IsLanding, Vector2 Anchor);

public sealed class Player
{
    public Vector2 Pos, Vel;
    public int Facing = 1;      // -1 or 1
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
    internal int Dir;       // crawler heading
    internal float Safe;    // seconds it cannot hurt the player after being kicked
}

public sealed class Bullet { public Vector2 Pos, Vel; public float Life; }

public enum GameEventType
{
    Jumped, Landed, Hooked, Released, Shot, Kicked, KickHit, EnemyHit, EnemyKilled,
    Hurt, LavaBounce, FloorCleared, Reloaded, GameOver
}
// Value: EnemyKilled = points; FloorCleared = new floor number; otherwise 0.
public readonly record struct GameEvent(GameEventType Type, Vector2 Pos, int Value);
