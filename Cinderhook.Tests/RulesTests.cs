using System.Numerics;
using Cinderhook.Client.Game;
using static Cinderhook.Tests.Scene;

namespace Cinderhook.Tests;

public class RulesTests
{
    [Fact]
    public void NewRun_StartsOnTheStartLedge()
    {
        var e = new Engine(1);
        e.Run(5);
        var p = e.Player;
        Assert.True(p.Grounded);
        Assert.Equal(-HalfH, p.Pos.Y, 0.5f);
        Assert.Equal((4, 6, 1, 1, 0), (p.Hearts, p.Ammo, e.Floor, e.Combo, e.Kills));
        Assert.False(e.IsOver);
    }

    [Theory]
    [InlineData(0.07f, true)]
    [InlineData(0.14f, false)]
    public void CoyoteTime(float after, bool jumps)
    {
        var e = Calm();
        var l = e.Ledges[1];
        e.StandOn(l);
        var dir = l.X + l.Width / 2 < 270 ? 1 : -1; // towards the edge that is not on a wall
        for (var i = 0; i < 300 && e.Player.Grounded; i++) e.Step(In(dir));
        Assert.False(e.Player.Grounded);
        e.Run(Steps(after), In(dir));
        e.Step(In(dir, jump: true));
        Assert.Equal(jumps, e.Player.Vel.Y < -500);
    }

    [Theory]
    [InlineData(0.08f, true)]
    [InlineData(0.17f, false)]
    public void JumpBuffer(float before, bool jumps)
    {
        int Fall(Engine e)
        {
            e.StandOn(e.Ledges[0], e.Ledges[1].X > 100 ? 20 : 520);
            e.Lift(150);
            var n = 0;
            while (!e.Player.Grounded && n < 200) { e.Step(default); n++; }
            return n;
        }
        var landsAt = Fall(Calm());

        var e = Calm();
        e.StandOn(e.Ledges[0], e.Ledges[1].X > 100 ? 20 : 520);
        e.Lift(150);
        e.Run(landsAt - Steps(before));
        var events = e.Run(Steps(before) + 4, In(jump: true));
        Assert.Equal(jumps, events.Any(x => x.Type == GameEventType.Jumped));
    }

    [Fact]
    public void Jump_Height_IsShorterWhenReleasedEarly()
    {
        float Height(int held)
        {
            var e = Calm();
            var top = e.Player.Pos.Y;
            for (var i = 0; i < 150; i++)
            {
                e.Step(In(jump: i < held));
                top = MathF.Min(top, e.Player.Pos.Y);
            }
            return -HalfH - top;
        }
        Assert.InRange(Height(150), 105, 118);
        Assert.InRange(Height(5), 20, 75);
    }

    [Fact]
    public void Rope_NeverLongerThanItsLength_AndNeverExplodes()
    {
        for (var seed = 0; seed < 100; seed++)
        {
            var e = Calm(seed);
            var r = new Random(seed);
            var move = Vector2.Zero;
            var hooked = 0;
            var next = e.NextAbove(0)!.Value;
            for (var i = 0; i < Steps(60); i++)
            {
                if (i % 40 == 0) move = new(r.Next(-1, 2), r.Next(-1, 2));
                if (i % 400 == 0) next = e.Ledges[1 + r.Next(10)];
                if (i % 400 == 0) e.Player.Pos = next.Anchor + new Vector2(r.Next(-200, 200), r.Next(0, 200));
                e.Player.Pos = new(Math.Clamp(e.Player.Pos.X, 10, 530), e.Player.Pos.Y);
                e.Enemies.Clear();
                e.LavaY = 1e7f;
                e.Step(In(move.X, move.Y, next.Anchor, jump: r.Next(300) == 0, hook: i % 400 is > 0 and < 390));
                e.Events.Clear();
                var p = e.Player;
                Assert.True(p.Vel.Length() < 1500, $"seed {seed} step {i} speed {p.Vel}");
                Assert.InRange(p.Pos.X, 9.9f, 530.1f);
                if (p.HookedTo is not { } ring) continue;
                hooked++;
                Assert.False(p.Grounded);
                Assert.InRange(p.RopeLength, 39.9f, 300.1f);
                var d = Vector2.Distance(p.Pos, ring);
                Assert.True(d <= p.RopeLength + 0.5f, $"seed {seed} step {i}: {d} > rope {p.RopeLength}");
            }
            Assert.True(hooked > 1000, $"seed {seed} hooked only {hooked}");
        }
    }

    [Fact]
    public void LavaBounce_HurtsLaunchesRefillsAndPauses()
    {
        var e = Calm();
        e.Player.Ammo = 0;
        e.LavaY = e.Player.Pos.Y + HalfH - 1;
        var events = e.Run(1);
        Assert.Contains(events, x => x.Type == GameEventType.LavaBounce);
        Assert.Equal((3, 6), (e.Player.Hearts, e.Player.Ammo));
        Assert.InRange(e.Player.Vel.Y, -1110, -1050);
        var lava = e.LavaY;
        e.Run(Steps(e.HitStop + 1.3f));
        Assert.Equal(lava, e.LavaY, 0.5f);
        Assert.InRange(-HalfH - e.Player.Pos.Y, -20, 500);
    }

    [Fact]
    public void LavaBounce_WhileInvulnerable_CostsNothing()
    {
        var e = Calm();
        e.Player.Invuln = 1;
        e.LavaY = e.Player.Pos.Y + HalfH - 1;
        e.Run(1);
        Assert.Equal(4, e.Player.Hearts);
        Assert.True(e.Player.Vel.Y < -1000);
    }

    [Theory]
    [InlineData(100, 28)]
    [InlineData(900, 84)]
    public void Lava_WaitsThenRises_FasterWhenFarBelow(float below, float speed)
    {
        var e = new Engine(1);
        e.Enemies.Clear();
        Assert.Equal(320, e.LavaY);
        e.LavaY = below;
        e.Run(Steps(3.9f));
        Assert.Equal(below, e.LavaY, 0.01f);
        e.Run(Steps(0.2f));
        var from = e.LavaY;
        e.Run(Steps(1));
        Assert.Equal(speed, from - e.LavaY, 1.5f);
    }

    [Fact]
    public void Landing_HealsRaisesFloorAndPushesLavaDown()
    {
        var e = Calm();
        var landing = e.Ledges.First(l => l.IsLanding && l.Y < 0);
        e.Player.Hearts = 2;
        e.LavaY = landing.Y + 200;
        e.Player.Pos = new(270, landing.Y - HalfH - 5);
        var events = e.Run(Steps(0.3f));
        Assert.Equal((3, 2), (e.Player.Hearts, e.Floor));
        Assert.Contains(events, x => x.Type == GameEventType.FloorCleared && x.Value == 2);
        Assert.InRange(e.LavaY, landing.Y + 470, landing.Y + 501);
        Assert.True(e.Score >= 500);
        Assert.Contains(e.Ledges, l => l.Floor > e.Floor || l.Y < landing.Y - 800);
    }

    [Fact]
    public void Kills_InTheAirBuildCombo_LandingResetsIt()
    {
        var e = Calm();
        e.Lift(400);
        for (var k = 1; k <= 3; k++)
        {
            e.Enemies.Clear();
            e.Player.Vel = default;
            var at = e.Player.Pos + new Vector2(60, 0);
            e.Enemies.Add(new Enemy { Kind = EnemyKind.Wisp, Pos = at, Hp = 1 });
            var events = e.Run(Steps(0.2f), In(aim: at, shoot: true));
            Assert.Contains(events, x => x.Type == GameEventType.EnemyKilled && x.Value >= 100);
            Assert.Equal(k + 1, e.Combo);
        }
        e.Run(Steps(3));
        Assert.True(e.Player.Grounded);
        Assert.Equal(1, e.Combo);
        Assert.Equal(3, e.Kills);
    }

    [Fact]
    public void Contact_CostsOneHeart_ThenInvulnerable()
    {
        var e = Calm();
        e.Enemies.Add(new Enemy { Kind = EnemyKind.Wisp, Pos = e.Player.Pos, Hp = 1 });
        e.Step(default);
        Assert.Equal(3, e.Player.Hearts);
        Assert.InRange(e.Player.Invuln, 1.1f, 1.2f);
        Assert.InRange(e.HitStop, 0.1f, 0.12f);
        e.Run(Steps(0.5f));
        Assert.Equal(3, e.Player.Hearts);
    }

    [Fact]
    public void LosingAllHearts_EndsTheRun()
    {
        var e = Calm();
        e.Player.Hearts = 1;
        e.LavaY = e.Player.Pos.Y + HalfH - 1;
        var events = e.Run(Steps(0.5f));
        Assert.True(e.IsOver);
        Assert.Single(events, x => x.Type == GameEventType.GameOver);
        var at = e.Player.Pos;
        e.Run(10, In(1, jump: true));
        Assert.Equal(at, e.Player.Pos);
    }

    [Fact]
    public void Gun_SixShotsThenReload()
    {
        var e = Calm();
        var events = e.Run(Steps(0.95f), In(shoot: true));
        Assert.Equal(6, events.Count(x => x.Type == GameEventType.Shot));
        events = e.Run(Steps(1.2f), In(shoot: true));
        Assert.Contains(events, x => x.Type == GameEventType.Reloaded);
        Assert.Contains(events, x => x.Type == GameEventType.Shot);
    }

    [Fact]
    public void AirKick_Damages_Bounces_Refills()
    {
        var e = Calm();
        e.Lift(300);
        e.Player.Facing = 1;
        e.Player.Ammo = 1;
        var foe = new Enemy { Kind = EnemyKind.Crawler, Pos = e.Player.Pos + new Vector2(25, 0), Hp = 2 };
        e.Enemies.Add(foe);
        var events = e.Run(2, In(kick: true));
        Assert.Contains(events, x => x.Type == GameEventType.KickHit);
        Assert.True(foe.Hp <= 0);
        Assert.Equal((4, 6), (e.Player.Hearts, e.Player.Ammo));
        e.Run(Steps(e.HitStop) + 1);
        Assert.InRange(e.Player.Vel.Y, -525, -450);
    }

    [Fact]
    public void Dive_GoesDown_AndEndsOnLanding()
    {
        var e = Calm();
        e.Lift(300);
        e.Step(In(y: 1, kick: true));
        Assert.True(e.Player.Diving);
        Assert.InRange(e.Player.Vel.Y, 690, 901);
        e.Run(Steps(1));
        Assert.False(e.Player.Diving);
        Assert.True(e.Player.Grounded);
    }

    [Fact]
    public void Tower_ContinuesAbove_APlayerWhoSwingsPastLandings()
    {
        var e = Calm();
        var top = e.Ledges.Where(l => l.IsLanding).Min(l => l.Y);
        e.Player.Pos = new(270, top - 200); // swung past without ever standing on a landing
        e.Player.Vel = new(0, -500);
        e.Step(default);
        Assert.Contains(e.Ledges, l => l.Y < e.Player.Pos.Y - 200);
    }
}
