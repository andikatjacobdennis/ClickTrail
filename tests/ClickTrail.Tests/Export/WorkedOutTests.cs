using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What was worked out once is kept in files, and only believed as it was written.</summary>
public sealed class WorkedOutTests
{
    [Fact]
    public void What_was_kept_is_found_again_and_what_was_damaged_is_not()
    {
        string key = "a test of its own " + Guid.NewGuid();
        var data = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();
        Assert.Null(WorkedOut.Find(key));
        WorkedOut.Keep(key, data);
        Assert.Equal(data, WorkedOut.Find(key));
        string file = WorkedOut.FileOf(key)!;
        var written = File.ReadAllBytes(file);
        byte[] With(int at) { var changed = written.ToArray(); changed[at]++; return changed; }
        // After a power cut a file can have its full length and nothing in it, or be cut short.
        foreach (var damaged in new[] { new byte[written.Length], written[..^1], written[..100], new byte[8], new byte[3], Array.Empty<byte>(), With(17), With(written.Length - 1) })
        {
            File.WriteAllBytes(file, damaged);
            Assert.Null(WorkedOut.Find(key));
        }
        WorkedOut.Keep(key, data);
        Assert.Equal(data, WorkedOut.Find(key));
        WorkedOut.Keep(key, Array.Empty<byte>());
        Assert.Equal(Array.Empty<byte>(), WorkedOut.Find(key));
    }
}
