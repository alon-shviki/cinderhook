using System.Numerics;
using Cinderhook.Client.Game;
using Xunit.Abstractions;
using static Cinderhook.Tests.Scene;

namespace Cinderhook.Tests;

public class RunTests(ITestOutputHelper output)
{
    private static InputState Random(Random r, Engine e)
    {
        Vector2? aim = r.Next(2) == 0 ? e.Player.Pos + new Vector2(r.Next(-300, 301), r.Next(-300, 201)) : null;
        if (r.Next(20) == 0) aim = e.Player.Pos;
        return In(r.Next(-1, 2), r.Next(-1, 2), aim, r.Next(3) == 0, r.Next(2) == 0, r.Next(3) == 0, r.Next(4) == 0);
    }

    private static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

    [Fact]
    public void RandomInput_LongRuns_StayValid()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var e = new Engine(seed);
            var r = new Random(seed);
            var input = Random(r, e);
            var score = 0;
            for (var i = 0; i < 60_000 && !e.IsOver; i++)
            {
                if (i % 24 == 0) input = Random(r, e);
                if (seed % 2 == 0) e.Player.Hearts = 4;                     // keep half the runs alive
                if (seed % 4 == 0 && i % 3000 == 2999)                       // and push them up the tower
                {
                    var l = e.Ledges.Where(x => x.IsLanding && x.Floor == e.Floor && x.Y < e.Player.Pos.Y - 20).OrderByDescending(x => x.Y).FirstOrDefault();
                    if (l.Width > 0) e.Player.Pos = new(270, l.Y - 30);
                }
                e.Step(input);
                e.Events.Clear();
                var p = e.Player;
                var at = $"seed {seed} step {i}";
                Assert.True(Finite(p.Pos) && Finite(p.Vel) && float.IsFinite(e.LavaY), at + " player NaN");
                Assert.True(p.Pos.X >= 9.9f && p.Pos.X <= 530.1f, at + $" x {p.Pos.X}");
                Assert.True(p.Vel.Length() < 1800, at + $" speed {p.Vel}");
                Assert.True(p.Hearts is >= 0 and <= 4 && p.Ammo is >= 0 and <= 6, at + " hearts/ammo");
                Assert.True(e.Enemies.All(x => Finite(x.Pos) && Finite(x.Vel)), at + " enemy NaN");
                Assert.True(e.Bullets.All(x => Finite(x.Pos)) && e.Bullets.Count < 50, at + " bullets");
                Assert.True(e.Score >= score, at + " score");
                Assert.True(e.Ledges.Any(l => l.Floor > e.Floor), at + " no floor generated above the current one");
                score = e.Score;
            }
        }
    }

    [Fact]
    public void SameSeedSameInput_SameRun()
    {
        (Vector2, int, float, int) Play()
        {
            var e = new Engine(7);
            var r = new Random(7);
            for (var i = 0; i < 5000; i++) e.Step(Random(r, e));
            return (e.Player.Pos, e.Score, e.LavaY, e.Enemies.Count);
        }
        Assert.Equal(Play(), Play());
    }

    /// <summary>Not a rule check: prints how runs go for a few kinds of player.</summary>
    [Theory]
    [InlineData("idle", 0f, false)]
    [InlineData("slow climber", 1.2f, false)]
    [InlineData("quick climber", 0.1f, false)]
    [InlineData("slow shooter", 1.2f, true)]
    [InlineData("quick shooter", 0.1f, true)]
    public void Feel_Report(string who, float think, bool shoot)
    {
        var rows = new List<(float Time, int Floor, float FirstHurt, int Score)>();
        int lava = 0, contact = 0;
        for (var seed = 0; seed < 50; seed++)
        {
            var e = new Engine(seed);
            var bot = new ClimbBot(think, shoot);
            var steps = 0;
            var first = -1f;
            while (!e.IsOver && steps < Steps(600))
            {
                e.Step(who == "idle" ? default : bot.Next(e));
                steps++;
                var bounced = e.Events.Any(x => x.Type == GameEventType.LavaBounce);
                if (e.Events.Any(x => x.Type == GameEventType.Hurt) || bounced)
                {
                    if (first < 0) first = steps * Dt;
                    if (bounced) lava++; else contact++;
                }
                e.Events.Clear();
            }
            rows.Add((steps * Dt, e.Floor, first, e.Score));
        }
        var t = rows.Select(x => x.Time).Order().ToList();
        output.WriteLine($"FEEL {who}: time median {t[25]:F0}s (min {t[0]:F0}, max {t[^1]:F0}); floor avg {rows.Average(x => x.Floor):F1} max {rows.Max(x => x.Floor)}; " +
            $"first hit {rows.Average(x => x.FirstHurt):F0}s; hits per run lava {lava / 50f:F1} enemy {contact / 50f:F1}; score {rows.Average(x => x.Score):F0}");
    }

    /// <summary>Keyboard only (no Aim): from the best spot, which ring would a press grab?</summary>
    [Fact]
    public void KeyboardPlayer_CanTargetTheNextAnchor()
    {
        int total = 0, neutral = 0, any = 0, own = 0;
        for (var seed = 0; seed < 100; seed++)
        {
            var e = Calm(seed);
            e.GenerateUpTo(4);
            for (var i = 0; i < 33; i++)
            {
                Ledge here = e.Ledges[i], next = e.Ledges[i + 1];
                var x = Math.Clamp(next.Anchor.X, here.X + 10, here.X + here.Width - 10);
                var hit = new bool[3];
                for (var m = -1; m <= 1; m++)
                {
                    e.Player.Pos = new(x, here.Y - HalfH);
                    e.Player.Vel = default;
                    e.Enemies.Clear();
                    e.LavaY = 1e7f;
                    e.Step(In(m));
                    hit[m + 1] = e.HookTarget == next.Anchor;
                    if (m == 0 && i > 0 && e.HookTarget == here.Anchor) own++;
                }
                total++;
                if (hit[1]) neutral++;
                if (hit[0] || hit[1] || hit[2]) any++;
            }
        }
        var report = $"KEYS next anchor targeted: standing {100f * neutral / total:F0}%, with some direction {100f * any / total:F0}%, own ledge's ring instead {100f * own / total:F0}%";
        output.WriteLine(report);
        Assert.True(any >= total * 0.9f, report);
    }
}
