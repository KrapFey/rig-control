using System.Numerics;

namespace RigControl.Core;

/// <summary>Puts a column of labels beside what they point at.</summary>
public static class LabelColumn
{
    /// <summary>The top of each label: as near to where it wants to be as the ones around it allow, in the given order, between top and bottom.</summary>
    public static double[] Spread(double[] want, double[] height, double top, double bottom)
    {
        int n = want.Length; var down = new double[n]; var up = new double[n]; var at = new double[n]; if (n == 0) return at;
        for (int i = 0; i < n; i++) down[i] = Math.Max(want[i], i == 0 ? top : down[i - 1] + height[i - 1]);
        for (int i = n; i-- > 0;) up[i] = Math.Min(want[i], (i == n - 1 ? bottom : up[i + 1]) - height[i]);
        for (int i = 0; i < n; i++) at[i] = (down[i] + up[i]) / 2; // both keep the distances, so their middle does
        for (int i = n; i-- > 0;) at[i] = Math.Min(at[i], (i == n - 1 ? bottom : at[i + 1]) - height[i]);
        for (int i = 0; i < n; i++) at[i] = Math.Max(at[i], i == 0 ? top : at[i - 1] + height[i - 1]);
        return at;
    }

    /// <summary>The order from top to bottom in which no two lines from a column at x cross on their way to their parts.</summary>
    /// <param name="line">How far under a label's top its line leaves.</param>
    public static int[] Order(Vector2[] parts, double[] height, double x, double top, double bottom, double line = 15)
    {
        var order = Enumerable.Range(0, parts.Length).OrderBy(i => parts[i].Y).ToArray();
        for (int round = 0; round < parts.Length * parts.Length; round++)
        {
            var at = Spread([.. order.Select(i => parts[i].Y - line)], [.. order.Select(i => height[i])], top, bottom); bool swapped = false;
            for (int i = 0; i + 1 < order.Length && !swapped; i++)
                for (int j = i + 1; j < order.Length && !swapped; j++)
                    if (Cross(new((float)x, (float)(at[i] + line)), parts[order[i]], new((float)x, (float)(at[j] + line)), parts[order[j]]))
                    { (order[j - 1], order[j]) = (order[j], order[j - 1]); swapped = true; }
            if (!swapped) break;
        }
        return order;
    }

    public static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static float Side(Vector2 p, Vector2 q, Vector2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
    }
}
