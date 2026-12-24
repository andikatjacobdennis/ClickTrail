namespace ClickTrail.Core.Video;

/// <summary>A shape a mesh can be mixed with (a smile, an open mouth): how far some of its points go.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="Points">The numbers of the points that move.</param>
/// <param name="By">Six numbers for each of them: how far it goes and how much its direction changes, when all of the shape is mixed in.</param>
public sealed record SolidTarget(string Name, int[] Points, float[] By);

/// <summary>How a mesh hangs on a skeleton: each point follows up to four joints, one more than the other.</summary>
public sealed class SolidSkin
{
    /// <summary>The points as they were made, before any joint moved: twelve numbers each, in the file's own directions.</summary>
    public required float[] Points { get; init; }
    /// <summary>Four for each point: numbers in <see cref="Bones"/>.</summary>
    public required int[] Follows { get; init; }
    /// <summary>Four for each point: how much it follows each; together 1.</summary>
    public required float[] Shares { get; init; }
    /// <summary>The joints of the skeleton it hangs on.</summary>
    public required IReadOnlyList<int> Bones { get; init; }
    /// <summary>For each of those: from where the points were made into the joint's own directions.</summary>
    public required IReadOnlyList<Placing> Back { get; init; }
    /// <summary>The shapes it can be mixed with before it is bent.</summary>
    public IReadOnlyList<SolidTarget> Shapes { get; init; } = Array.Empty<SolidTarget>();
    /// <summary>How large the whole figure is that it is a part of, in the measure of its points: what is coarse for a hand is judged by that.</summary>
    public double Whole { get; init; }
    /// <summary>The same skin as a part of a figure of this size.</summary>
    internal SolidSkin In(double whole) => new() { Points = Points, Follows = Follows, Shares = Shares, Bones = Bones, Back = Back, Shapes = Shapes, Whole = whole, Full = Full };

    /// <summary>A bend keeps its thickness, and so does a limb that is turned about itself; for joints that turn and move but are never sized.</summary>
    public bool Full { get; init; }

    private const int Stride = SolidMesh.Stride;

    /// <summary>The points when the joints are like this (see <see cref="SolidSkeleton.Pose"/>).</summary>
    /// <param name="pose">Where every joint of the skeleton is.</param>
    /// <param name="shapes">How much of which shape is mixed in.</param>
    public float[] Bent(IReadOnlyList<Placing> pose, IReadOnlyList<(int Shape, double Share)>? shapes = null)
    {
        var made = (float[])Points.Clone();
        foreach (var (number, share) in shapes ?? Array.Empty<(int, double)>())
        {
            if (number < 0 || number >= Shapes.Count || Math.Abs(share) < 1e-5) continue;
            var shape = Shapes[number];
            float k = (float)share;
            for (int i = 0, by = 0; i < shape.Points.Length; i++, by += 6)
            {
                int at = shape.Points[i] * Stride;
                for (int c = 0; c < 6; c++) made[at + c] += shape.By[by + c] * k;
            }
        }
        var move = Bones.Select((b, k) => pose[b].After(Back[k])).ToArray();
        Action<int, int> bend = Full ? Turning(made, move) : Mixing(made, move);
        int count = made.Length / Stride;
        const int many = 3000;
        if (count <= many) bend(0, count);
        else Parallel.For(0, (count + many - 1) / many, k => bend(k * many, Math.Min(count, (k + 1) * many)));
        return made;
    }

    /// <summary>The usual way of model files: where each joint would take a point, and the middle of these.</summary>
    private Action<int, int> Mixing(float[] made, Placing[] move)
    {
        // Twelve numbers for places, nine for directions, which stay square to the surface when a joint is sized.
        var m = new float[move.Length * 21];
        for (int b = 0; b < move.Length; b++)
        {
            var p = move[b];
            double size = Math.Max(1e-12, p.Size * p.Size);
            V3 x = p.B.Cross(p.C) / size, y = p.C.Cross(p.A) / size, z = p.A.Cross(p.B) / size;
            var all = new[] { p.A.X, p.B.X, p.C.X, p.At.X, p.A.Y, p.B.Y, p.C.Y, p.At.Y, p.A.Z, p.B.Z, p.C.Z, p.At.Z, x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z };
            for (int k = 0; k < 21; k++) m[b * 21 + k] = (float)all[k];
        }
        return (first, end) =>
        {
            Span<float> w = stackalloc float[21];
            for (int point = first; point < end; point++)
            {
                int four = point * 4, at = point * Stride;
                w.Clear();
                for (int k = four; k < four + 4; k++)
                {
                    float share = Shares[k];
                    if (share <= 0) continue;
                    int b = Follows[k] * 21;
                    for (int c = 0; c < 21; c++) w[c] += m[b + c] * share;
                }
                float px = made[at], py = made[at + 1], pz = made[at + 2], nx = made[at + 3], ny = made[at + 4], nz = made[at + 5];
                made[at] = w[0] * px + w[1] * py + w[2] * pz + w[3];
                made[at + 1] = w[4] * px + w[5] * py + w[6] * pz + w[7];
                made[at + 2] = w[8] * px + w[9] * py + w[10] * pz + w[11];
                Direction(made, at, w[12] * nx + w[13] * ny + w[14] * nz, w[15] * nx + w[16] * ny + w[17] * nz, w[18] * nx + w[19] * ny + w[20] * nz);
            }
        };
    }

    private static void Direction(float[] made, int at, float x, float y, float z)
    {
        float l = MathF.Sqrt(x * x + y * y + z * z);
        if (l < 1e-12f) (x, y, z, l) = (0, 0, 1, 1);
        (made[at + 3], made[at + 4], made[at + 5]) = (x / l, y / l, z / l);
    }

    /// <summary>The turnings and moves of the joints are mixed themselves (as eight numbers each), so that a point goes round a bend instead of across it.</summary>
    private Action<int, int> Turning(float[] made, Placing[] move)
    {
        // Four numbers of the turning, four of the move with it, and the size.
        var m = new float[move.Length * 9];
        for (int b = 0; b < move.Length; b++)
        {
            var p = move[b];
            var q = SolidTurn.Of(p);
            V3 t = p.At;
            double[] all =
            {
                q.X, q.Y, q.Z, q.W,
                0.5 * (t.X * q.W + t.Y * q.Z - t.Z * q.Y), 0.5 * (-t.X * q.Z + t.Y * q.W + t.Z * q.X), 0.5 * (t.X * q.Y - t.Y * q.X + t.Z * q.W), -0.5 * (t.X * q.X + t.Y * q.Y + t.Z * q.Z),
                p.Size,
            };
            for (int k = 0; k < 9; k++) m[b * 9 + k] = (float)all[k];
        }
        return (first, end) =>
        {
            Span<float> w = stackalloc float[9];
            for (int point = first; point < end; point++)
            {
                int four = point * 4, at = point * Stride, lead = -1;
                w.Clear();
                for (int k = four; k < four + 4; k++)
                {
                    float share = Shares[k];
                    if (share <= 0) continue;
                    int b = Follows[k] * 9;
                    if (lead < 0) lead = b;
                    w[8] += m[b + 8] * share;
                    // The same turning can be written in two ways: all are written like the first.
                    if (m[b] * m[lead] + m[b + 1] * m[lead + 1] + m[b + 2] * m[lead + 2] + m[b + 3] * m[lead + 3] < 0) share = -share;
                    for (int c = 0; c < 8; c++) w[c] += m[b + c] * share;
                }
                float l = MathF.Sqrt(w[0] * w[0] + w[1] * w[1] + w[2] * w[2] + w[3] * w[3]);
                if (l < 1e-12f) continue;
                float x = w[0] / l, y = w[1] / l, z = w[2] / l, r = w[3] / l, dx = w[4] / l, dy = w[5] / l, dz = w[6] / l, dr = w[7] / l;
                float mx = 2 * (-dr * x + dx * r - dy * z + dz * y), my = 2 * (-dr * y + dx * z + dy * r - dz * x), mz = 2 * (-dr * z - dx * y + dy * x + dz * r);
                float px = made[at] * w[8], py = made[at + 1] * w[8], pz = made[at + 2] * w[8], nx = made[at + 3], ny = made[at + 4], nz = made[at + 5];
                float ax = y * pz - z * py + r * px, ay = z * px - x * pz + r * py, az = x * py - y * px + r * pz;
                made[at] = px + 2 * (y * az - z * ay) + mx;
                made[at + 1] = py + 2 * (z * ax - x * az) + my;
                made[at + 2] = pz + 2 * (x * ay - y * ax) + mz;
                float bx = y * nz - z * ny + r * nx, by = z * nx - x * nz + r * ny, bz = x * ny - y * nx + r * nz;
                Direction(made, at, nx + 2 * (y * bz - z * by), ny + 2 * (z * bx - x * bz), nz + 2 * (x * by - y * bx));
            }
        };
    }

    /// <summary>
    /// The same skin with fewer points: those that lie near each other and follow the same joint first of all become one, in
    /// their middle. Null when that saves little.
    /// </summary>
    /// <param name="cells">How many steps the longest side of the whole figure is counted in.</param>
    /// <param name="faces">Its triangles.</param>
    internal (SolidSkin Skin, int[] Faces)? Coarser(int cells, int[] faces)
    {
        int count = Points.Length / Stride;
        V3 At(int p) => new(Points[p * Stride], Points[p * Stride + 1], Points[p * Stride + 2]);
        V3 low = At(0), high = low;
        for (int p = 1; p < count; p++)
        {
            var at = At(p);
            low = new(Math.Min(low.X, at.X), Math.Min(low.Y, at.Y), Math.Min(low.Z, at.Z));
            high = new(Math.Max(high.X, at.X), Math.Max(high.Y, at.Y), Math.Max(high.Z, at.Z));
        }
        double side = Math.Max(Whole, Math.Max(high.X - low.X, Math.Max(high.Y - low.Y, high.Z - low.Z))), step = side / cells;
        if (!(side > 0)) return null;
        var cell = new Dictionary<(int, int, int, int), int>();
        var of = new int[count];
        for (int p = 0; p < count; p++)
        {
            int main = p * 4;
            for (int k = p * 4 + 1; k < p * 4 + 4; k++) if (Shares[k] > Shares[main]) main = k;
            var at = (At(p) - low) / step;
            var key = ((int)at.X, (int)at.Y, (int)at.Z, Follows[main]);
            if (!cell.TryGetValue(key, out of[p])) cell[key] = of[p] = cell.Count;
        }
        var kept = new List<int>();
        for (int i = 0; i < faces.Length; i += 3)
        {
            int a = of[faces[i]], b = of[faces[i + 1]], c = of[faces[i + 2]];
            if (a != b && b != c && a != c) { kept.Add(a); kept.Add(b); kept.Add(c); }
        }
        if (kept.Count > faces.Length * 0.6) return null;
        var sum = new double[cell.Count * Stride];
        var many = new int[cell.Count];
        var follows = new Dictionary<int, double>[cell.Count];
        for (int p = 0; p < count; p++)
        {
            int c = of[p];
            many[c]++;
            for (int i = 0; i < Stride; i++) sum[c * Stride + i] += Points[p * Stride + i];
            var own = follows[c] ??= new();
            for (int k = p * 4; k < p * 4 + 4; k++) if (Shares[k] > 0) own[Follows[k]] = own.GetValueOrDefault(Follows[k]) + Shares[k];
        }
        var points = new float[sum.Length];
        int[] bones = new int[cell.Count * 4];
        var shares = new float[cell.Count * 4];
        for (int c = 0; c < many.Length; c++)
        {
            for (int i = 0; i < Stride; i++) points[c * Stride + i] = (float)(sum[c * Stride + i] / many[c]);
            Direction(points, c * Stride, points[c * Stride + 3], points[c * Stride + 4], points[c * Stride + 5]);
            var four = follows[c].OrderByDescending(f => f.Value).ThenBy(f => f.Key).Take(4).ToList();
            double all = four.Sum(f => f.Value);
            for (int k = 0; k < four.Count; k++) (bones[c * 4 + k], shares[c * 4 + k]) = (four[k].Key, (float)(four[k].Value / all));
        }
        return (new SolidSkin { Points = points, Follows = bones, Shares = shares, Bones = Bones, Back = Back, Whole = Whole, Full = Full }, kept.ToArray());
    }
}
