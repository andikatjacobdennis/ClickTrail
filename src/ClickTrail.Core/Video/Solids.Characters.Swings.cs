namespace ClickTrail.Core.Video;

/// <summary>
/// Joints of a model that move of themselves: a tail, hair, ears, a loose end of cloth. What hangs on a joint is drawn back to
/// where the model has it, and swings by its weight when the body moves.
/// </summary>
internal sealed class FigureSwing
{
    private readonly FigureActor _actor;
    private readonly int[] _chain;
    private readonly SoftPoints _soft;
    /// <summary>The end beyond the last joint, from it, as the model stands.</summary>
    private readonly V3 _end;
    private readonly List<int> _after;

    /// <param name="joint">The first joint that swings; those that hang on it swing after it.</param>
    public FigureSwing(FigureActor actor, FigureTrace trace, int joint, double stiff = 1)
    {
        _actor = actor;
        var all = actor.Bones.Skeleton.Joints;
        var deep = new int[all.Count];
        for (int j = all.Count - 1; j >= 0; j--) if (all[j].Parent >= 0) deep[all[j].Parent] = Math.Max(deep[all[j].Parent], deep[j] + 1);
        var chain = new List<int> { joint };
        while (Enumerable.Range(0, all.Count).Where(j => all[j].Parent == chain[^1]).OrderByDescending(j => deep[j]).Cast<int?>().FirstOrDefault() is { } next) chain.Add(next);
        var on = new HashSet<int> { joint };
        _after = new();
        for (int j = joint + 1; j < all.Count; j++) if (on.Contains(all[j].Parent)) { on.Add(j); _after.Add(j); }
        var rest = Joints(0);
        // Joints that lie in the same place are one.
        for (int k = chain.Count - 1; k > 0; k--) if ((rest[chain[k]].At - rest[chain[k - 1]].At).Length < 0.004 * actor.Tall) chain.RemoveAt(k);
        _chain = chain.ToArray();
        _end = End(actor, _chain[^1], rest);
        var first = Line(rest);
        var far = new double[first.Length];
        for (int k = 1; k < far.Length; k++) far[k] = far[k - 1] + (first[k] - first[k - 1]).Length;
        var ties = new List<SoftPoints.Tie>();
        for (int k = 0; k + 1 < first.Length; k++) ties.Add(new(k, k + 1, (first[k + 1] - first[k]).Length));
        for (int k = 0; k + 2 < first.Length; k++) ties.Add(new(k, k + 2, (first[k + 2] - first[k]).Length, 1e-3));
        _soft = new SoftPoints
        {
            First = first, Holds = new[] { 0 }, Ties = ties.ToArray(), Rounds = 4, Thick = Enumerable.Repeat(0.006 * actor.Tall, first.Length).ToArray(), Air = 1.4, Settles = 2,
            // It gives about six degrees under its weight, however long it is.
            Pull = far.Select(f => Math.Min(4000, stiff * 9.81 / (0.11 * Math.Max(1e-3, f)))).ToArray(),
            Meets = k => { var goals = Line(Joints((double)k / SoftPoints.Rate)); return new SoftFrame(goals[..1], trace[k].Limbs, goals, trace[k].Ground); },
        };
    }

    internal SoftPoints Soft => _soft;

    private Placing[] Joints(double t) => _actor.Joints(t);

    /// <summary>Where the skin that hangs on the last joint ends.</summary>
    private static V3 End(FigureActor actor, int joint, Placing[] rest)
    {
        V3 sum = V3.Zero;
        double all = 0;
        var joints = actor.Bones.Skeleton.Joints;
        var with = new HashSet<int> { joint };
        for (int j = joint + 1; j < joints.Count; j++) if (with.Contains(joints[j].Parent)) with.Add(j);
        var back = rest[joint].Back;
        foreach (var skin in actor.Figure.Parts.Select(p => p.Mesh.Skin).OfType<SolidSkin>())
            for (int k = 0; k * 4 < skin.Follows.Length; k++)
                for (int c = 0; c < 4; c++)
                    if (skin.Shares[k * 4 + c] is > 0.4f and var share && with.Contains(skin.Bones[skin.Follows[k * 4 + c]]))
                    {
                        int own = skin.Follows[k * 4 + c];
                        sum += back.Of(rest[skin.Bones[own]].Of(skin.Back[own].Of(new(skin.Points[k * SolidMesh.Stride], skin.Points[k * SolidMesh.Stride + 1], skin.Points[k * SolidMesh.Stride + 2])))) * share;
                        all += share;
                    }
        // Twice as far as the middle of it.
        V3 end = all > 0 ? sum / all * 2 : V3.Zero;
        return rest[joint].Along(end).Length > 0.01 * actor.Tall ? end : rest[joint].Back.Along(-V3.Up * (0.06 * actor.Tall));
    }

    private V3[] Line(Placing[] joints) => _chain.Select(j => joints[j].At).Append(joints[_chain[^1]].Of(_end)).ToArray();

    /// <summary>Turns the joints as they swing at a moment.</summary>
    /// <param name="joints">Where they are, from the place the character stands on.</param>
    public void Put(Placing[] joints, double t, V3 root)
    {
        var line = _soft.At(t);
        var goals = Line(joints);
        var was = joints.ToArray();
        var turned = new Dictionary<int, SolidTurn>();
        for (int k = 0; k < _chain.Length; k++)
        {
            var turn = SolidTurn.Between((goals[k + 1] - goals[k]).Unit, (line[k + 1] - line[k]).Unit);
            turned[_chain[k]] = turn;
            joints[_chain[k]] = turn.Placing.After(joints[_chain[k]] with { At = V3.Zero }) with { At = line[k] - root };
        }
        // What hangs on them besides goes along.
        foreach (int j in _after) if (!turned.ContainsKey(j)) { int on = _actor.Bones.Skeleton.Joints[j].Parent; joints[j] = joints[on].After(was[on].Back.After(was[j])); }
    }
}
