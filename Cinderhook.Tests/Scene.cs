using System.Numerics;
using Cinderhook.Client.Game;

namespace Cinderhook.Tests;

internal static class Scene
{
    public const float Dt = Engine.Dt, HalfH = 16;

    public static InputState In(float x = 0, float y = 0, Vector2? aim = null,
        bool jump = false, bool hook = false, bool shoot = false, bool kick = false) =>
        new(new(x, y), aim, jump, hook, shoot, kick);

    /// <summary>Steps n times with a held input and returns the events raised.</summary>
    public static List<GameEvent> Run(this Engine e, int steps, InputState input = default)
    {
        var events = new List<GameEvent>();
        for (var i = 0; i < steps; i++)
        {
            e.Step(input);
            events.AddRange(e.Events);
            e.Events.Clear();
        }
        return events;
    }

    public static int Steps(float seconds) => (int)MathF.Round(seconds / Dt);

    /// <summary>No enemies, lava far away.</summary>
    public static Engine Calm(int seed = 1)
    {
        var e = new Engine(seed);
        e.Enemies.Clear();
        e.LavaY = 1e7f;
        e.Run(10);
        return e;
    }

    public static void StandOn(this Engine e, Ledge l, float? x = null)
    {
        e.Player.Pos = new(x ?? l.X + l.Width / 2, l.Y - HalfH);
        e.Player.Vel = default;
        e.Run(5);
    }

    /// <summary>Puts the player in open air, away from any floor.</summary>
    public static void Lift(this Engine e, float above = 40)
    {
        e.Player.Pos -= new Vector2(0, above);
        e.Player.Vel = default;
        e.Run(1);
    }

    public static Ledge? NextAbove(this Engine e, float y) =>
        e.Ledges.Where(l => l.Y < y - 1).Cast<Ledge?>().MaxBy(l => l!.Value.Y);

    public static Ledge? Under(this Engine e) =>
        e.Ledges.Where(l => MathF.Abs(l.Y - (e.Player.Pos.Y + HalfH)) < 2 &&
            e.Player.Pos.X + 10 > l.X && e.Player.Pos.X - 10 < l.X + l.Width).Cast<Ledge?>().FirstOrDefault();
}
