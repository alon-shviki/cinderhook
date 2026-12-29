using System.Numerics;
using Cinderhook.Client.Game;
using Xunit.Abstractions;
using static Cinderhook.Tests.Scene;

namespace Cinderhook.Tests;

public class ClimbTests(ITestOutputHelper output)
{
    private const int Floors = 5;

    [Fact]
    public void Generation_SatisfiesTheClimbConstraints()
    {
        for (var seed = 0; seed < 1000; seed++)
        {
            var e = new Engine(seed);
            e.GenerateUpTo(Floors + 1);
            var ledges = e.Ledges;
            Assert.Equal((0f, 0f, Engine.Width), (ledges[0].X, ledges[0].Y, ledges[0].Width));
            Assert.True(ledges.Count >= 1 + 11 * Floors, $"seed {seed}: {ledges.Count} ledges");

            for (var i = 1; i <= 11 * Floors; i++)
            {
                Ledge prev = ledges[i - 1], l = ledges[i];
                var at = $"seed {seed} ledge {i} {l}";
                var dy = prev.Y - l.Y;
                Assert.True(dy >= 79.9f && dy <= 170.1f, at + $" dy {dy}");
                Assert.True(l.IsLanding == (i % 11 == 0), at + " landing");
                if (l.IsLanding) Assert.True(l.Width == 540, at);
                else Assert.True(l.Width >= 99.9f && l.Width <= 180.1f, at);
                Assert.True(l.X >= -0.1f && l.X + l.Width <= 540.1f, at + " outside world");
                Assert.True(MathF.Abs(l.Anchor.Y - (l.Y - 90)) < 0.1f, at + " anchor y");
                Assert.True(l.Anchor.X >= l.X + 19.9f && l.Anchor.X <= l.X + l.Width - 19.9f, at + " anchor x");
                Assert.True(e.Rings.Contains(l.Anchor), at + " anchor not a ring");
                var hmax = MathF.Sqrt(270 * 270 - (dy + 74) * (dy + 74));
                Assert.True(l.Anchor.X >= MathF.Max(40, prev.X - hmax) - 0.1f &&
                            l.Anchor.X <= MathF.Min(500, prev.X + prev.Width + hmax) + 0.1f, at + " out of reach");
            }
        }
    }

    [Fact]
    public void Bot_ClimbsEveryLedge()
    {
        var failures = new List<string>();
        float slowest = 0, total = 0;
        var count = 0;
        for (var seed = 0; seed < 200; seed++)
        {
            var e = Calm(seed);
            e.GenerateUpTo(Floors + 1);
            var bot = new ClimbBot();
            var target = e.NextAbove(0)!.Value;
            for (int i = 1, steps = 0; i <= 11 * Floors;)
            {
                e.Enemies.Clear();
                e.LavaY = 1e7f;
                e.Step(bot.Next(e));
                e.Events.Clear();
                steps++;
                if (e.Player.Grounded && e.Under() is { } on && on.Y <= target.Y + 1)
                {
                    slowest = MathF.Max(slowest, steps * Dt);
                    total += steps * Dt;
                    count++;
                    steps = 0;
                    if (++i <= 11 * Floors) target = e.NextAbove(on.Y)!.Value;
                }
                else if (steps > Steps(8))
                {
                    failures.Add($"seed {seed} ledge {i} {target} player {e.Player.Pos}");
                    break;
                }
            }
        }
        output.WriteLine($"CLIMB ledges {count}, avg {total / count:F2}s, slowest {slowest:F2}s, stuck seeds {failures.Count}");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(10)));
    }

    [Fact]
    public void LavaBounce_AlwaysLeavesAWayBackUp()
    {
        var failures = new List<string>();
        for (var seed = 0; seed < 200; seed++)
        {
            var e = Calm(seed);
            var r = new Random(seed);
            var ledge = e.Ledges[r.Next(1, 11)];
            var y = ledge.Y + r.Next(0, 80);
            e.Player.Pos = new(r.Next(10, 531), y - HalfH - 1);
            e.Player.Vel = new(0, 400);
            e.LavaY = y;
            var bot = new ClimbBot();
            var bounces = 0;
            var safe = false;
            for (var i = 0; i < Steps(6) && !safe; i++)
            {
                e.Enemies.Clear();
                e.Step(bot.Next(e));
                bounces += e.Events.Count(x => x.Type == GameEventType.LavaBounce);
                e.Events.Clear();
                safe = e.Player.Grounded && e.Player.Pos.Y + HalfH < e.LavaY - 50;
            }
            if (!safe || bounces != 1) failures.Add($"seed {seed} from {ledge} bounces {bounces} at {e.Player.Pos}");
        }
        Assert.True(failures.Count == 0, $"{failures.Count}/200\n" + string.Join('\n', failures.Take(10)));
    }
}
