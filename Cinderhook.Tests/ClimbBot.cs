using System.Numerics;
using Cinderhook.Client.Game;
using static Cinderhook.Tests.Scene;

namespace Cinderhook.Tests;

/// <summary>Walk under the next anchor, hook it, reel until settled, let go. Optionally shoots.</summary>
internal sealed class ClimbBot(float think = 0, bool shoot = false)
{
    private float _wait, _held;
    private Vector2? _anchor;

    public InputState Next(Engine e)
    {
        var p = e.Player;
        var fire = shoot && e.Enemies.Any(x => Vector2.Distance(x.Pos, p.Pos) < 260);

        if (_anchor is { } a)
        {
            _held += Dt;
            var settled = p.HookedTo != null && p.Vel.Length() < 40 && Vector2.Distance(p.Pos, a + new Vector2(0, 40)) < 2;
            // give up if the press did not attach, we were knocked off, or it never settles
            if (settled || _held > 4 || (_held > 0.1f && p.HookedTo == null)) { _anchor = null; _wait = 0; return In(shoot: fire); }
            return In(aim: a, hook: true, shoot: fire);
        }

        if (p.Grounded && e.Under() is { } here && e.NextAbove(here.Y) is { } next)
        {
            var x = Math.Clamp(next.Anchor.X, here.X + 4, here.X + here.Width - 4);
            var dx = x - p.Pos.X;
            if (MathF.Abs(dx) > p.Vel.X * p.Vel.X / 6000 + 3) return In(MathF.Sign(dx), shoot: fire);
            if ((_wait += Dt) < think || MathF.Abs(p.Vel.X) > 20) return In(shoot: fire);
            return Grab(next.Anchor, fire);
        }

        // in the air without a rope: grab the highest anchor in reach
        if (!p.Grounded && p.HookedTo == null && p.Vel.Y > -100 && !LedgeJustBelow(e))
        {
            // highest anchor in reach whose ledge is clear of the lava (it may be below us after a big launch)
            var reach = e.Ledges.Where(l => l.Y < e.LavaY - 50 && Vector2.Distance(l.Anchor, p.Pos) < 295)
                .Cast<Ledge?>().MinBy(l => l!.Value.Y);
            if (reach is { } r && (_wait += Dt) >= think / 3) return Grab(r.Anchor, fire);
        }
        // steer towards the nearest safe anchor while airborne
        var drift = 0f;
        if (!p.Grounded && !LedgeJustBelow(e) &&
            e.Ledges.Where(l => l.Y < e.LavaY - 50).Cast<Ledge?>()
                .MinBy(l => Vector2.DistanceSquared(l!.Value.Anchor, p.Pos)) is { } near)
            drift = MathF.Sign(near.Anchor.X - p.Pos.X);
        return In(drift, shoot: fire);
    }

    private static bool LedgeJustBelow(Engine e)
    {
        var feet = e.Player.Pos.Y + HalfH;
        return e.Ledges.Any(l => l.Y >= feet - 1 && l.Y < feet + 80 && e.Player.Pos.X + 10 > l.X && e.Player.Pos.X - 10 < l.X + l.Width);
    }

    private InputState Grab(Vector2 anchor, bool fire)
    {
        _anchor = anchor;
        _held = 0;
        return In(aim: anchor, hook: true, shoot: fire);
    }
}
