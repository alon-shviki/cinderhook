using System.Numerics;
using static Cinderhook.Client.Game.Tuning;

namespace Cinderhook.Client.Game;

// The run loop and the player. Level generation and enemies are in World.cs.
public sealed partial class Engine
{
    public const float Dt = 1f / 120, Width = 540, ViewHeight = 720;

    readonly Random _rng;
    InputState _prev;
    bool _jumpPress, _hookPress, _shootPress, _kickPress;   // presses waiting out a hit-stop
    float _coyote, _jumpBuffer, _hookBuffer, _kickBuffer, _fireCooldown, _kickCooldown;
    float _lavaWait = LavaWait, _bestHeight, _time;
    bool _canCut, _autoReel;
    readonly HashSet<Enemy> _kicked = new();    // already hit by the current kick

    public Player Player { get; } = new()
    {
        Pos = new(Width / 2, -PlayerH / 2),
        Grounded = true,
        Hearts = MaxHearts,
        Ammo = MaxAmmo,
    };
    public List<Ledge> Ledges { get; } = new();
    public List<Vector2> Rings { get; } = new();
    public List<Enemy> Enemies { get; } = new();
    public List<Bullet> Bullets { get; } = new();
    public Vector2? HookTarget { get; private set; }
    public float LavaY { get; set; } = LavaStart;
    public float HitStop { get; private set; }
    public int Score { get; private set; }
    public int Kills { get; private set; }
    public int Floor { get; private set; } = 1;
    public int Combo { get; private set; } = 1;
    public bool IsOver { get; private set; }
    public List<GameEvent> Events { get; } = new();

    public Engine(int seed)
    {
        _rng = new Random(seed);
        Ledges.Add(new Ledge(0, 0, Width, 1, false, new Vector2(Width / 2, -AnchorAbove)));
        GenerateUpTo(Floor + 1);
        HookTarget = ChooseRing(default);
    }

    public void Step(in InputState input)
    {
        if (IsOver) return;

        _jumpPress |= input.Jump && !_prev.Jump;
        _hookPress |= input.Hook && !_prev.Hook;
        _shootPress |= input.Shoot && !_prev.Shoot;
        _kickPress |= input.Kick && !_prev.Kick;
        _prev = input;
        if (HitStop > 0) { HitStop = Math.Max(0, HitStop - Dt); return; }

        TickTimers();
        var move = Vector2.Clamp(input.Move, -Vector2.One, Vector2.One);
        if (move.X != 0) Player.Facing = Math.Sign(move.X);

        Grapple(input, move);
        Jump(move);
        Kick(move);
        MovePlayer(input, move);
        ResolveKick();
        Land();
        ClearPassedLandings();
        Shoot(input);
        MoveBullets();
        UpdateEnemies();
        UpdateLava();
        ScoreHeight();
        GenerateUpTo(Floor + 1);
        Cull();
        HookTarget = ChooseRing(input);
        _jumpPress = _hookPress = _shootPress = _kickPress = false;
    }

    void TickTimers()
    {
        var p = Player;
        _time += Dt;
        _coyote -= Dt;
        _jumpBuffer -= Dt;
        _hookBuffer -= Dt;
        _kickBuffer -= Dt;
        _fireCooldown -= Dt;
        _kickCooldown -= Dt;
        p.Invuln = Math.Max(0, p.Invuln - Dt);
        if (!p.Diving) p.KickTime = Math.Max(0, p.KickTime - Dt);
        if (p.ReloadTime > 0 && (p.ReloadTime -= Dt) <= 0) Refill();
    }

    // --- grapple ---

    Vector2? ChooseRing(in InputState input)
    {
        var pos = Player.Pos;
        Vector2? best = null;
        if (input.Aim is { } aim)
        {
            // Pointing right at a ring picks it, even with another ring further along the same line.
            foreach (var ring in Rings)
                if (Vector2.Distance(aim, ring) <= AimSnap && Vector2.Distance(pos, ring) <= HookRange) return ring;

            var dir = Toward(pos, aim);
            var bestDot = MathF.Cos(AimCone * MathF.PI / 180);
            foreach (var ring in Rings)
            {
                if (Vector2.Distance(pos, ring) > HookRange) continue;
                var dot = Vector2.Dot(dir, Toward(pos, ring));
                if (dot >= bestDot) (best, bestDot) = (ring, dot);
            }
            return best;
        }

        // Standing with no direction held means "up": the next ledge's anchor. Never this ledge's own ring.
        var feet = pos.Y + PlayerH / 2;
        var standing = !Player.Grounded ? -1 : Ledges.FindIndex(l => MathF.Abs(l.Y - feet) < 1
            && pos.X + PlayerW / 2 > l.X && pos.X - PlayerW / 2 < l.X + l.Width);
        Vector2? own = standing < 0 ? null : Ledges[standing].Anchor;
        if (input.Move.X == 0 && standing >= 0 && standing + 1 < Ledges.Count
            && Vector2.Distance(pos, Ledges[standing + 1].Anchor) <= HookRange)
            return Ledges[standing + 1].Anchor;

        var want = pos + new Vector2(KeyAimSide * Math.Clamp(input.Move.X, -1, 1), -KeyAimUp);
        var bestAbove = false;
        var bestDist = float.MaxValue;
        foreach (var ring in Rings)
        {
            if (ring == own || Vector2.Distance(pos, ring) > HookRange) continue;
            var above = ring.Y <= pos.Y - KeyRingAbove;
            var dist = Vector2.DistanceSquared(want, ring);
            if (above == bestAbove ? dist < bestDist : above) (best, bestAbove, bestDist) = (ring, above, dist);
        }
        return best;
    }

    void Grapple(in InputState input, Vector2 move)
    {
        var p = Player;
        if (_hookPress) _hookBuffer = BufferTime;
        if (p.HookedTo != null && !input.Hook && !_hookPress)
        {
            p.HookedTo = null;
            Emit(GameEventType.Released, p.Pos);
        }
        // A slightly early press still catches the ring as it comes into range.
        if (p.HookedTo == null && _hookBuffer > 0 && (input.Hook || _hookPress) && ChooseRing(input) is { } ring)
        {
            p.HookedTo = ring;
            p.RopeLength = Math.Clamp(Vector2.Distance(p.Pos, ring), RopeMin, RopeMax);
            p.Grounded = false;
            p.Diving = false;
            _autoReel = true;
            _canCut = false;
            _hookBuffer = _coyote = 0;
            Emit(GameEventType.Hooked, ring);
        }
    }

    // --- movement ---

    void Jump(Vector2 move)
    {
        var p = Player;
        if (_jumpPress) _jumpBuffer = BufferTime;

        if (p.HookedTo != null)
        {
            if (!_jumpPress) return;
            p.HookedTo = null;
            p.Vel = new Vector2(p.Vel.X * RopeJumpBoost, Math.Min(p.Vel.Y + RopeJumpAdd, RopeJumpMin));
            _jumpBuffer = 0;
            _canCut = false;    // a tap off the rope gets the full hop
            Emit(GameEventType.Jumped, p.Pos);
            return;
        }

        if (_jumpBuffer <= 0 || _coyote <= 0) return;
        _jumpBuffer = _coyote = 0;
        if (move.Y > 0.5f && p.Grounded)
        {
            p.Pos.Y += 1;       // feet now below the top, so the ledge no longer catches
            p.Grounded = false;
            return;
        }
        p.Vel.Y = JumpVel;
        p.Grounded = false;
        _canCut = true;
        Emit(GameEventType.Jumped, p.Pos);
    }

    void MovePlayer(in InputState input, Vector2 move)
    {
        var p = Player;
        var ix = move.X;
        var reelSpeed = 0f;

        if (p.HookedTo != null)
        {
            p.Vel.X += ix * Pump * Dt;
            p.Vel.Y += GravityUp * Dt;
            var before = p.RopeLength;
            if (move.Y > 0.5f) { _autoReel = false; p.RopeLength += PayOut * Dt; }
            else if (move.Y < -0.5f) p.RopeLength -= ReelUp * Dt;
            else if (_autoReel) p.RopeLength -= AutoReel * Dt;
            p.RopeLength = Math.Clamp(p.RopeLength, RopeMin, RopeMax);
            if (p.RopeLength < before) reelSpeed = (before - p.RopeLength) / Dt;
            if (p.RopeLength <= RopeMin && ix == 0) p.Vel *= MathF.Exp(-SettleDamping * Dt);
            if (p.Vel.Length() > MaxSpeed) p.Vel = Vector2.Normalize(p.Vel) * MaxSpeed;
        }
        else
        {
            if (p.Grounded)
                p.Vel.X = Approach(p.Vel.X, ix * RunSpeed, (ix != 0 ? GroundAccel : GroundDecel) * Dt);
            else if (ix == 0)
                p.Vel.X = Approach(p.Vel.X, 0, AirDecel * Dt);
            else if (p.Vel.X * Math.Sign(ix) <= RunSpeed)     // swing speed is kept while you hold into it
                p.Vel.X = Approach(p.Vel.X, ix * RunSpeed, AirAccel * Dt);

            if (_canCut && !input.Jump && p.Vel.Y < JumpCutBelow) { p.Vel.Y *= JumpCut; _canCut = false; }
            p.Vel.Y = Math.Min(MaxFall, p.Vel.Y + (p.Vel.Y < 0 ? GravityUp : GravityDown) * Dt);
            p.Vel.X = Math.Clamp(p.Vel.X, -MaxSpeed, MaxSpeed);
        }

        p.Pos += p.Vel * Dt;

        if (p.HookedTo is { } ring)
        {
            var d = p.Pos - ring;
            var r = d.Length();
            if (r >= p.RopeLength - 0.01f && r > 0)
            {
                var n = d / r;
                p.Pos = ring + n * p.RopeLength;
                var outward = Vector2.Dot(p.Vel, n);
                // Taut: no outward speed, and while reeling at least the reel speed inward.
                var limit = -reelSpeed;
                if (outward > limit) p.Vel -= n * (outward - limit);
            }
        }

        var x = Math.Clamp(p.Pos.X, PlayerW / 2, Width - PlayerW / 2);
        if (x != p.Pos.X) { p.Pos.X = x; p.Vel.X *= -WallBounce; }
    }

    // Ledges are one-way: only feet that were above the top and are now at or below it land.
    void Land()
    {
        var p = Player;
        var wasGrounded = p.Grounded;
        p.Grounded = false;
        if (p.HookedTo != null || p.Vel.Y < 0) return;

        var feet = p.Pos.Y + PlayerH / 2;
        var previous = feet - p.Vel.Y * Dt;
        Ledge? hit = null;
        foreach (var l in Ledges)
            if (previous <= l.Y + 0.5f && feet >= l.Y && p.Pos.X + PlayerW / 2 > l.X && p.Pos.X - PlayerW / 2 < l.X + l.Width
                && (hit == null || l.Y < hit.Value.Y))
                hit = l;
        if (hit is not { } ledge) return;

        p.Pos.Y = ledge.Y - PlayerH / 2;
        p.Vel.Y = 0;
        p.Grounded = true;
        _coyote = CoyoteTime;
        _canCut = false;
        if (!wasGrounded)
        {
            Emit(GameEventType.Landed, new Vector2(p.Pos.X, ledge.Y));
            if (p.Diving) { p.Diving = false; p.KickTime = 0; }
            Combo = 1;
            Refill();
        }
    }

    // Standing on a landing and swinging over it both count.
    void ClearPassedLandings()
    {
        var feet = Player.Pos.Y + PlayerH / 2;
        for (var i = 0; i < Ledges.Count; i++)
            if (Ledges[i] is { IsLanding: true } l && l.Floor >= Floor && feet <= l.Y) ClearFloor(l);
    }

    void ClearFloor(Ledge landing)
    {
        Score += FloorPoints * landing.Floor;
        Floor = landing.Floor + 1;
        Player.Hearts = Math.Min(MaxHearts, Player.Hearts + 1);
        LavaY = Math.Max(LavaY, landing.Y + LandingLavaGap);
        Emit(GameEventType.FloorCleared, Player.Pos, Floor);
    }

    // --- combat ---

    void Kick(Vector2 move)
    {
        var p = Player;
        if (_kickPress) _kickBuffer = BufferTime;
        if (_kickBuffer <= 0 || _kickCooldown > 0 || p.Diving) return;

        _kickBuffer = 0;
        _kickCooldown = KickCooldown;
        p.KickTime = KickActive;
        _kicked.Clear();
        if (!p.Grounded)
        {
            if (move.Y > 0.5f)
            {
                p.Diving = true;
                p.HookedTo = null;
                p.Vel.Y = DiveSpeed;
                _canCut = false;
            }
            else p.Vel.X += KickBoost * p.Facing;
        }
        Emit(GameEventType.Kicked, p.Pos);
    }

    void ResolveKick()
    {
        var p = Player;
        if (p.KickTime <= 0) return;

        var centre = p.Diving
            ? p.Pos + new Vector2(0, (PlayerH + KickH) / 2)
            : p.Pos + new Vector2(p.Facing * (PlayerW + KickW) / 2, 0);
        var damage = p.Vel.Length() > KickFastSpeed ? KickFastDamage : KickDamage;
        var dive = p.Diving;
        var hit = false;
        foreach (var e in Enemies.ToArray())
        {
            if (!Overlap(centre, new Vector2(KickW, KickH), e.Pos, SizeOf(e)) || !_kicked.Add(e)) continue;
            hit = true;
            var away = dive ? (e.Pos.X >= p.Pos.X ? 1 : -1) : p.Facing;
            e.Vel = new Vector2(away * KickKnockback, 0);
            e.State = EnemyState.Recover;
            e.Timer = StaggerTime;
            e.Safe = KickSafeTime;
            Stop(StopKickHit);
            Emit(GameEventType.KickHit, e.Pos);
            Damage(e, damage);
        }
        if (!hit) return;

        p.Vel.Y = KickBounce;
        p.Grounded = false;
        _coyote = 0;
        _canCut = false;
        if (dive) { p.Diving = false; p.KickTime = 0; }
        Refill();
    }

    void Shoot(in InputState input)
    {
        var p = Player;
        if (!(input.Shoot || _shootPress) || _fireCooldown > 0 || p.ReloadTime > 0 || p.Ammo <= 0) return;

        Vector2 dir;
        if (input.Aim is { } aim) dir = Toward(p.Pos, aim);
        else
        {
            var target = Enemies.Where(e => Vector2.Distance(e.Pos, p.Pos) <= AutoAimRange)
                .MinBy(e => Vector2.DistanceSquared(e.Pos, p.Pos));
            dir = target != null ? Toward(p.Pos, target.Pos) : new Vector2(p.Facing, 0);
        }
        if (dir.X != 0) p.Facing = Math.Sign(dir.X);

        Bullets.Add(new Bullet { Pos = p.Pos, Vel = dir * BulletSpeed, Life = BulletLife });
        _fireCooldown = FireDelay;
        if (--p.Ammo == 0) p.ReloadTime = ReloadTime;
        if (dir.Y > DownShotAim && !p.Grounded) { p.Vel.Y = Math.Min(p.Vel.Y, 0) - DownShotLift; _canCut = false; }
        Emit(GameEventType.Shot, p.Pos);
    }

    void Refill()
    {
        var p = Player;
        p.ReloadTime = 0;
        if (p.Ammo == MaxAmmo) return;
        p.Ammo = MaxAmmo;
        Emit(GameEventType.Reloaded, p.Pos);
    }

    void MoveBullets()
    {
        for (var i = Bullets.Count - 1; i >= 0; i--)
        {
            var b = Bullets[i];
            b.Pos += b.Vel * Dt;
            b.Life -= Dt;
            var target = Enemies.Find(e => Overlap(b.Pos, new Vector2(BulletRadius * 2), e.Pos, SizeOf(e)));
            if (target != null) Damage(target, 1);
            if (target != null || b.Life <= 0) Bullets.RemoveAt(i);
        }
    }

    void Damage(Enemy e, int amount)
    {
        e.Hp -= amount;
        e.Flash = FlashTime;
        if (e.Hp > 0) { Emit(GameEventType.EnemyHit, e.Pos); return; }

        Enemies.Remove(e);
        var points = KillPoints * Combo;
        if (!Player.Grounded) Combo = Math.Min(MaxCombo, Combo + 1);
        Kills++;
        Score += points;
        Stop(StopKill);
        Emit(GameEventType.EnemyKilled, e.Pos, points);
    }

    void Hurt(Vector2 from)
    {
        var p = Player;
        p.Vel = new Vector2(p.Pos.X >= from.X ? HurtVx : -HurtVx, HurtVy);
        p.Grounded = false;
        _coyote = 0;
        Emit(GameEventType.Hurt, p.Pos);
        LoseHeart();
    }

    void LoseHeart()
    {
        var p = Player;
        p.Invuln = InvulnTime;
        Stop(StopHurt);
        if (--p.Hearts > 0) return;
        IsOver = true;
        Emit(GameEventType.GameOver, p.Pos);
    }

    void UpdateLava()
    {
        if (IsOver) return;
        var p = Player;
        if (_lavaWait > 0) _lavaWait -= Dt;
        else
        {
            var speed = Math.Min(LavaMaxSpeed, LavaSpeed + LavaSpeedPerFloor * (Floor - 1));
            if (LavaY - p.Pos.Y > LavaFarDistance) speed *= LavaCatchUp;
            LavaY -= speed * Dt;
        }

        // The velocity check stops a second bounce while still climbing out.
        if (p.Pos.Y + PlayerH / 2 < LavaY || p.Vel.Y < LavaLaunch / 2) return;
        p.Vel.Y = LavaLaunch;
        p.HookedTo = null;
        p.Diving = false;
        p.Grounded = false;
        _canCut = false;
        _coyote = 0;
        _lavaWait = LavaPause;
        Refill();
        Emit(GameEventType.LavaBounce, new Vector2(p.Pos.X, LavaY));
        if (p.Invuln <= 0) LoseHeart();
    }

    void ScoreHeight()
    {
        var height = -PlayerH / 2 - Player.Pos.Y;
        if (height <= _bestHeight) return;
        Score += (int)(height / PixelsPerPoint) - (int)(_bestHeight / PixelsPerPoint);
        _bestHeight = height;
    }

    // --- helpers ---

    void Stop(float seconds) => HitStop = Math.Max(HitStop, seconds);

    void Emit(GameEventType type, Vector2 pos, int value = 0) => Events.Add(new GameEvent(type, pos, value));

    static float Approach(float v, float target, float step) =>
        v < target ? Math.Min(v + step, target) : Math.Max(v - step, target);

    static Vector2 Toward(Vector2 from, Vector2 to) =>
        from == to ? -Vector2.UnitY : Vector2.Normalize(to - from);

    static bool Overlap(Vector2 a, Vector2 aSize, Vector2 b, Vector2 bSize) =>
        MathF.Abs(a.X - b.X) * 2 < aSize.X + bSize.X && MathF.Abs(a.Y - b.Y) * 2 < aSize.Y + bSize.Y;
}
