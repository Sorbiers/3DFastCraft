using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FastCraft3D.Io;

/// <summary>
/// The keys to AI services, encrypted by Windows for this user of this computer: copied to another they
/// are of no use. In a file of their own, so that they are in no project, no settings file somebody is
/// asked to send in, and no log.
/// </summary>
public sealed class AiKeys(string file)
{
    public static AiKeys OfThisUser { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "3DFastCraft", "ai-keys.json"));

    /// <summary>The key kept under a name, or null - when there is none, or it was made on another computer.</summary>
    public string? Find(string name)
    {
        if (!All().TryGetValue(name, out var kept)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(kept), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }

    /// <summary>Whether there is one, without opening it.</summary>
    public bool Has(string name) => All().ContainsKey(name);

    /// <param name="key">Null or nothing forgets it.</param>
    public void Keep(string name, string? key)
    {
        var all = All();
        if (string.IsNullOrWhiteSpace(key)) all.Remove(name);
        else all[name] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(all));
    }

    private Dictionary<string, string> All()
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }
}
