using System.Security.Cryptography;
using System.Text;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;

namespace ClickTrail.Windows;

/// <summary>
/// The text helper's key in a small file that only this Windows user on this computer can read (Windows protects it). A
/// file copied elsewhere, or read by another user, gives no key. The address it is for stands in it: a key is never given
/// out for another one, whatever the settings file says.
/// </summary>
public sealed class ProtectedTextHelperKey : ITextHelperKey
{
    /// <summary>Told apart from anything else this user protects.</summary>
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("ClickTrail text helper key");

    private readonly string _file;

    public ProtectedTextHelperKey(string? file = null) => _file = file ?? AppPaths.TextHelperKey;

    private static string Place(Uri address) => address.GetLeftPart(UriPartial.Authority).ToLowerInvariant();

    public string? Read(Uri? address)
    {
        if (address is null) return null;
        try
        {
            if (!File.Exists(_file) || new FileInfo(_file).Length > 64 * 1024) return null;
            var kept = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(_file), Purpose, DataProtectionScope.CurrentUser)).Split('\n', 2);
            return kept.Length == 2 && kept[0] == Place(address) && kept[1].Length > 0 ? kept[1] : null;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Save(string? key, Uri? address)
    {
        if (string.IsNullOrWhiteSpace(key) || address is null)
        {
            if (File.Exists(_file)) File.Delete(_file);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(Place(address) + "\n" + key.Trim()), Purpose, DataProtectionScope.CurrentUser);
        ResilientIO.WriteAtomic(_file, s => s.Write(bytes));
    }
}
