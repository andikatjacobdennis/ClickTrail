using ClickTrail.Core.Settings;
using Microsoft.Win32;

namespace ClickTrail.Windows;

/// <summary>
/// Reads the organisation policy from <c>HKEY_LOCAL_MACHINE\Software\Policies\ClickTrail</c> and then
/// <c>HKEY_CURRENT_USER\Software\Policies\ClickTrail</c> (machine rules win). Missing keys mean no rules.
/// </summary>
public static class PolicyReader
{
    public const string KeyPath = @"Software\Policies\ClickTrail";

    public static OrganizationPolicy Read() => Read(Registry.LocalMachine, Registry.CurrentUser, KeyPath);

    /// <summary>Testable form: any two roots and a key path.</summary>
    public static OrganizationPolicy Read(RegistryKey machine, RegistryKey user, string keyPath)
    {
        try
        {
            using var m = machine.OpenSubKey(keyPath);
            using var u = user.OpenSubKey(keyPath);
            if (m is null && u is null) return OrganizationPolicy.None;
            object? Get(string name) => m?.GetValue(name) ?? u?.GetValue(name);
            bool? Flag(string name) => Get(name) switch { int i => i != 0, string s when int.TryParse(s, out var v) => v != 0, _ => null };
            IReadOnlyList<string> List(string name) => Get(name) switch
            {
                string[] many => many.Select(x => x.Trim()).Where(x => x.Length > 0).ToList(),
                string one => one.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                _ => Array.Empty<string>(),
            };
            return new OrganizationPolicy
            {
                CheckBeforeSaving = Flag("CheckBeforeSaving"),
                HidePasswordFields = Flag("HidePasswordFields"),
                CustomTerms = List("CustomTerms").Take(PrivacyOptions.MaxTerms).ToList(),
                AllowedFormats = List("AllowedFormats").Select(f => f.ToLowerInvariant()).ToList(),
                DisableAiFeatures = Flag("DisableAiFeatures") ?? false,
                GlobalHotkeys = Flag("GlobalHotkeys"),
                MaxScreenshots = Get("MaxScreenshots") is int n && n is > 0 and <= RecorderSettings.MaxRecentScreenCaptureCount ? n : 0,
            };
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return OrganizationPolicy.None;
        }
    }
}
