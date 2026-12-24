using System.Globalization;
using System.IO;
using System.Text;

namespace ClickTrail.Tests;

/// <summary>
/// A model for speech to text that is made up: whatever it hears, it "hears" one sentence, each piece of a word at a time of its own. It has the form of a real one,
/// so the engine reads it like one, but it is small enough to be written anew for each test.
/// </summary>
internal static class MadeModel
{
    /// <summary>What it always hears.</summary>
    public const string Says = "Open the settings, then save.";

    /// <summary>The pieces of the words, each with the moment (in frames of 80 ms) at which it begins.</summary>
    private static readonly (int Frame, string Piece)[] Pieces =
        { (3, "▁Open"), (6, "▁the"), (8, "▁sett"), (10, "ings"), (12, ","), (16, "▁then"), (19, "▁sa"), (20, "ve"), (22, ".") };

    /// <summary>When its words begin, in seconds.</summary>
    public static double[] Starts => Pieces.Where(p => p.Piece.StartsWith('▁')).Select(p => p.Frame * 0.08).ToArray();

    /// <summary>Writes the model's files into a folder, with the mark of one that is complete.</summary>
    /// <returns>The folder.</returns>
    public static string In(string folder)
    {
        const int frames = 400;
        Directory.CreateDirectory(folder);
        var pieces = Pieces.Select(s => s.Piece).Distinct().ToList();
        int nothing = pieces.Count, wide = nothing + 1 + 5;   // the pieces, nothing, and how many frames to go on
        var table = new float[wide * frames];
        for (int f = 0; f < frames; f++)
        {
            string? here = Pieces.Where(s => s.Frame == f).Select(s => s.Piece).FirstOrDefault();
            table[(here is null ? nothing : pieces.IndexOf(here)) * frames + f] = 10;
            table[(nothing + 1 + 1) * frames + f] = 10;   // one frame on
        }
        string Count(int n) => n.ToString(CultureInfo.InvariantCulture);
        void Save(string name, byte[] model) => File.WriteAllBytes(Path.Combine(folder, name), model);

        File.WriteAllLines(Path.Combine(folder, "tokens.txt"), pieces.Select((p, i) => $"{p} {Count(i)}").Append($"<blk> {Count(nothing)}"));
        // It counts how long the sound is, and gives that much of the table.
        Save("encoder.int8.onnx", Model("encoder",
            new[]
            {
                Node("Shape", new[] { "audio_signal" }, new[] { "shape" }), Node("Gather", new[] { "shape", "two" }, new[] { "many" }), Node("Div", new[] { "many", "eight" }, new[] { "less" }),
                Node("Slice", new[] { "table", "zero", "less", "two" }, new[] { "outputs" }), Node("Div", new[] { "length", "eight" }, new[] { "encoded_lengths" }),
            },
            new[] { Floats("table", new long[] { 1, wide, frames }, table), Longs("zero", 0), Longs("two", 2), Longs("eight", 8) },
            new[] { Value("audio_signal", 1, "n", 128, "t"), Value("length", 7, "n") },
            new[] { Value("outputs", 1, "n", wide, "u"), Value("encoded_lengths", 7, "n") },
            ("vocab_size", Count(nothing)), ("subsampling_factor", "8"), ("normalize_type", "per_feature"), ("pred_rnn_layers", "2"), ("pred_hidden", "4"), ("feat_dim", "128"), ("url", "a made-up tdt model")));
        // What was said before changes nothing.
        Save("decoder.int8.onnx", Model("decoder",
            new[]
            {
                Node("Identity", new[] { "nothing" }, new[] { "outputs" }), Node("Identity", new[] { "target_length" }, new[] { "prednet_lengths" }),
                Node("Identity", new[] { "states.1" }, new[] { "states" }), Node("Identity", new[] { "states.2" }, new[] { "states.3" }),
            },
            new[] { Floats("nothing", new long[] { 1, 4, 1 }, new float[4]) },
            new[] { Value("targets", 6, "n", "u"), Value("target_length", 6, "n"), Value("states.1", 1, 2, "n", 4), Value("states.2", 1, 2, "n", 4) },
            new[] { Value("outputs", 1, "n", 4, "u"), Value("prednet_lengths", 6, "n"), Value("states", 1, 2, "n", 4), Value("states.3", 1, 2, "n", 4) }));
        Save("joiner.int8.onnx", Model("joiner",
            new[] { Node("Transpose", new[] { "encoder_outputs" }, new[] { "turned" }, Message((1, "perm"), (8, 0L), (8, 2L), (8, 1L), (20, 7L))), Node("Unsqueeze", new[] { "turned", "one" }, new[] { "outputs" }) },
            new[] { Longs("one", 1) },
            new[] { Value("encoder_outputs", 1, "n", wide, "u"), Value("decoder_outputs", 1, "n", 4, "w") },
            new[] { Value("outputs", 1, "n", "u", "w", wide) }));
        File.WriteAllText(Path.Combine(folder, ".installed"), "made up");
        return folder;
    }

    // ------------------------------------------------------------------ just enough of the format of such files

    private static byte[] Message(params (int Field, object Value)[] fields)
    {
        var made = new MemoryStream();
        foreach (var (field, value) in fields)
        {
            if (value is long n) { Number(made, (ulong)(field << 3)); Number(made, (ulong)n); continue; }
            byte[] bytes = value as byte[] ?? Encoding.UTF8.GetBytes((string)value);
            Number(made, (ulong)(field << 3 | 2));
            Number(made, (ulong)bytes.Length);
            made.Write(bytes);
        }
        return made.ToArray();
    }

    private static void Number(MemoryStream to, ulong n)
    {
        for (; n >= 0x80; n >>= 7) to.WriteByte((byte)(n | 0x80));
        to.WriteByte((byte)n);
    }

    private static (int, object)[] Each(int field, IEnumerable<byte[]> values) => values.Select(v => (field, (object)v)).ToArray();
    private static (int, object)[] Each(int field, IEnumerable<string> values) => values.Select(v => (field, (object)v)).ToArray();

    private static byte[] Floats(string name, long[] shape, float[] values) =>
        Message(shape.Select(d => (1, (object)d)).Append((2, 1L)).Append((8, name)).Append((9, values.SelectMany(BitConverter.GetBytes).ToArray())).ToArray());

    private static byte[] Longs(string name, params long[] values) => Message((1, (long)values.Length), (2, 7L), (8, name), (9, values.SelectMany(BitConverter.GetBytes).ToArray()));

    private static byte[] Node(string type, string[] inputs, string[] outputs, params byte[][] attributes) =>
        Message(Each(1, inputs).Concat(Each(2, outputs)).Append((4, type)).Concat(Each(5, attributes)).ToArray());

    /// <param name="kind">1 = numbers with fractions, 6 and 7 = whole numbers of 32 and 64 bits.</param>
    /// <param name="shape">Numbers, or names of sizes that differ.</param>
    private static byte[] Value(string name, int kind, params object[] shape) => Message((1, name), (2, Message((1, Message((1, (long)kind),
        (2, Message(shape.Select(d => (1, (object)(d is string s ? Message((2, s)) : Message((1, Convert.ToInt64(d, CultureInfo.InvariantCulture)))))).ToArray())))))));

    private static byte[] Model(string name, byte[][] nodes, byte[][] constants, byte[][] inputs, byte[][] outputs, params (string Key, string Value)[] facts) =>
        Message(new (int, object)[]
        {
            (1, 8L), (2, "made up"), (7, Message(Each(1, nodes).Append((2, name)).Concat(Each(5, constants)).Concat(Each(11, inputs)).Concat(Each(12, outputs)).ToArray())), (8, Message((1, ""), (2, 13L))),
        }.Concat(facts.Select(f => (14, (object)Message((1, f.Key), (2, f.Value))))).ToArray());
}
