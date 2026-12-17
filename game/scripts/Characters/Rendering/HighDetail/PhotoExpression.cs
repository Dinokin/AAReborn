using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

// DEVIATION: AA2U selects only the shape. Photo Mode also selects an opening so shapes with identical endpoints are visible.
internal readonly record struct PhotoExpression(string Caption, int Opening = 4)
{
    internal const int BrowExpressionCount = 7;
    internal static readonly PhotoExpression[] EyeExpressions = [new("u_u", 9), new("n_n", 0), new("^_^", 0), new("-_-", 0), new("o_u", 9), new("u_o", 9), new("o_n", 9), new("n_o", 9)];

    internal static readonly PhotoExpression[] MouthExpressions = [new("°_°", 0), new("°◡°"), new("°∩°"), new("°w°"), new("°ω°"), new("°O°"), new("°~°"), new("° °"), new("°д°"), new("°o°"), new("°3°"), new("°▽°"), new("°ㅂ°"), new("°-°"), new("°ت°"), new("°v°"), new("°#°"), new("°⌓°"), new("°Ә°")];

    // AA2's gaze pivots sit behind the irises. Larger angles move them outside the eyelids.
    internal static readonly Vector2I GazeLimitDegrees = new(8, 5);
}