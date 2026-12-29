using System.Numerics;
using static Cinderhook.Client.Game.Tuning;

namespace Cinderhook.Client.Game;

// Level generation and enemy behaviour.
public sealed partial class Engine
{
    int _builtFloor;

    public void GenerateUpTo(int floor)
    {
        while (_builtFloor < floor) BuildFloor(++_builtFloor);
    }

    // Climb guarantee: every anchor ring is in range of the ledge below and hangs over its own ledge.
    void BuildFloor(int floor)
    {
        var route = new List<Ledge>(LedgesPerFloor);
        var prev = Ledges[^1];
        for (var i = 0; i <= LedgesPerFloor; i++)
        {
            var landing = i == LedgesPerFloor;
            var rise = Between(MinRise, MaxRise);
            var width = landing ? Width : Between(MinLedgeW, MaxLedgeW);
            var y = prev.Y - rise;
            var vertical = rise + AnchorAbove - PlayerH / 2;
            var reach = MathF.Sqrt(AnchorReach * AnchorReach - vertical * vertical);
            var ax = Between(Math.Max(RingMinX, prev.X - reach), Math.Min(RingMaxX, prev.X + prev.Width + reach));
            var x = Between(Math.Max(0, ax + AnchorInset - width), Math.Min(Width - width, ax - AnchorInset));
            var ledge = new Ledge(x, y, width, floor, landing, new Vector2(ax, y - AnchorAbove));
            Ledges.Add(ledge);
            Rings.Add(ledge.Anchor);
            if (_rng.NextSingle() < BonusRingChance)
                Rings.Add(new Vector2(Between(RingMinX, RingMaxX), Between(y, prev.Y)));
            if (!landing) route.Add(ledge);
            prev = ledge;
        }
        SpawnEnemies(floor, route);
    }

    void SpawnEnemies(int floor, List<Ledge> route)
    {
        route.RemoveRange(0, floor == 1 ? FirstFloorSafeLedges : 0);

        // Crawlers only go where there is room beside the spot a climber drops onto.
        var free = route.FindAll(l => WideSide(l).Max - WideSide(l).Min >= 0);
        var crawlers = Math.Min(MaxCrawlers, Crawlers + floor - 1);
        for (var i = 0; i < crawlers && free.Count > 0; i++)
        {
            var k = _rng.Next(free.Count);
            var l = free[k];
            free.RemoveAt(k);
            var (min, max) = WideSide(l);
            var x = Between(min, max);
            Enemies.Add(new Enemy
            {
                Kind = EnemyKind.Crawler,
                Hp = CrawlerHp,
                Pos = new(x, l.Y - CrawlerH / 2),
                Dir = _rng.Next(2) * 2 - 1,
            });
        }

        var wisps = Math.Min(MaxWisps, Wisps + floor - 1);
        for (var i = 0; i < wisps; i++)
        {
            var l = route[_rng.Next(route.Count)];
            Enemies.Add(new Enemy
            {
                Kind = EnemyKind.Wisp,
                Hp = WispHp,
                Pos = new(Between(RingMinX, RingMaxX), l.Y - Between(40, 80)),
            });
        }
    }

    // Crawler positions on the roomier side of the anchor, clear of the drop spot.
    static (float Min, float Max) WideSide(Ledge l) =>
        l.Anchor.X - l.X < l.X + l.Width - l.Anchor.X
            ? (l.Anchor.X + DropClearance, l.X + l.Width - CrawlerW / 2)
            : (l.X + CrawlerW / 2, l.Anchor.X - DropClearance);

    float Between(float min, float max) => min + _rng.NextSingle() * (max - min);

    // Drops what the lava has long since swallowed.
    void Cull()
    {
        var limit = LavaY + CullBelowLava;
        if (Ledges.Count > 1 && Ledges[0].Y > limit) Ledges.RemoveAt(0);
        Rings.RemoveAll(r => r.Y > limit);
        Enemies.RemoveAll(e => e.Pos.Y > limit);
    }

    static Vector2 SizeOf(Enemy e) =>
        e.Kind == EnemyKind.Crawler ? new(CrawlerW, CrawlerH) : new(WispSize);

    void UpdateEnemies()
    {
        var p = Player;
        foreach (var e in Enemies)
        {
            if (MathF.Abs(e.Pos.Y - p.Pos.Y) > FreezeDistance) continue;
            e.Flash = Math.Max(0, e.Flash - Dt);
            e.Safe = Math.Max(0, e.Safe - Dt);
            if (e.State != EnemyState.Idle) e.Timer -= Dt;

            if (e.Kind == EnemyKind.Crawler) Crawl(e);
            else Fly(e);

            if (IsOver || p.Invuln > 0 || e.Safe > 0 || (p.KickTime > 0 && _kicked.Contains(e))) continue;
            if (Overlap(p.Pos, new Vector2(PlayerW, PlayerH), e.Pos, SizeOf(e)))
            {
                p.HookedTo = null;
                p.Diving = false;
                p.KickTime = 0;
                _canCut = false;
                Hurt(e.Pos);
            }
        }
    }

    void Crawl(Enemy e)
    {
        var index = Ledges.FindIndex(l => MathF.Abs(l.Y - (e.Pos.Y + CrawlerH / 2)) < 4
            && e.Pos.X >= l.X && e.Pos.X <= l.X + l.Width);
        if (index < 0) return;
        var ledge = Ledges[index];
        if (e.Dir == 0) e.Dir = 1;

        var p = Player;
        var seen = MathF.Abs(p.Pos.Y + PlayerH / 2 - ledge.Y) <= 4 && MathF.Abs(p.Pos.X - e.Pos.X) <= CrawlerSight
            && p.Pos.X + PlayerW / 2 > ledge.X && p.Pos.X - PlayerW / 2 < ledge.X + ledge.Width;

        switch (e.State)
        {
            case EnemyState.Idle when seen:
                e.Dir = p.Pos.X >= e.Pos.X ? 1 : -1;    // locked now, so the charge can be dodged
                Enter(e, EnemyState.Windup, Windup(CrawlerWindup));
                e.Vel = Vector2.Zero;
                break;
            case EnemyState.Idle:
                if (MathF.Abs(e.Pos.X - ledge.Anchor.X) < DropClearance) e.Dir = e.Pos.X >= ledge.Anchor.X ? 1 : -1;
                e.Vel = new Vector2(e.Dir * PatrolSpeed, 0);
                break;
            case EnemyState.Windup when e.Timer <= 0:
                Enter(e, EnemyState.Attack, ChargeTime);
                e.Vel = new Vector2(e.Dir * ChargeSpeed, 0);
                break;
            case EnemyState.Attack when e.Timer <= 0:
                Enter(e, EnemyState.Recover, CrawlerRecover);
                e.Vel = Vector2.Zero;
                break;
            case EnemyState.Recover:
                e.Vel *= MathF.Exp(-KnockbackDrag * Dt);
                if (e.Timer <= 0) e.State = EnemyState.Idle;
                break;
        }

        var x = e.Pos.X + e.Vel.X * Dt;
        var inside = Math.Clamp(x, ledge.X + CrawlerW / 2, ledge.X + ledge.Width - CrawlerW / 2);
        if (inside != x && e.State == EnemyState.Idle) e.Dir = -e.Dir;
        e.Pos = new Vector2(inside, ledge.Y - CrawlerH / 2);
    }

    void Fly(Enemy e)
    {
        var to = Player.Pos - e.Pos;
        var dist = to.Length();

        switch (e.State)
        {
            case EnemyState.Idle when dist <= WispStrike:
                Enter(e, EnemyState.Windup, Windup(WispWindup));
                e.Vel = Vector2.Zero;
                break;
            case EnemyState.Idle:
                // Bob in place, phase taken from x so wisps do not move in step.
                e.Vel = dist <= WispSight
                    ? Toward(e.Pos, Player.Pos) * WispDrift
                    : new Vector2(0, MathF.Sin(_time * 3 + e.Pos.X) * WispBob);
                break;
            case EnemyState.Windup when e.Timer <= 0:
                Enter(e, EnemyState.Attack, DashTime);
                e.Vel = Toward(e.Pos, Player.Pos) * (Floor == 1 ? FirstFloorDashSpeed : DashSpeed);
                break;
            case EnemyState.Attack when e.Timer <= 0:
                Enter(e, EnemyState.Recover, WispRecover);
                break;
            case EnemyState.Recover:
                e.Vel *= MathF.Exp(-KnockbackDrag * Dt);
                if (e.Timer <= 0) e.State = EnemyState.Idle;
                break;
        }

        e.Pos += e.Vel * Dt;
        e.Pos.X = Math.Clamp(e.Pos.X, WispSize / 2, Width - WispSize / 2);
    }

    // Floor 1 telegraphs longer so a new player can read it.
    float Windup(float time) => Floor == 1 ? time + FirstFloorExtraWindup : time;

    static void Enter(Enemy e, EnemyState state, float time)
    {
        e.State = state;
        e.Timer = time;
    }
}
