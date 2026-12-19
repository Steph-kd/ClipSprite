using Microsoft.Win32;

namespace ClipSprite.Shell.Startup;

/// <summary>
/// The three registry operations the startup registration needs (task M2-4J
/// F-12). Tests inject a fake so no unit test ever touches the real Run key;
/// the product code gets <see cref="RegistryStore"/>.
/// </summary>
public interface IRegistryStore
{
    /// <summary>The value, or null when the key or the value is missing.</summary>
    string? GetString(string keyPath, string valueName);

    /// <summary>Creates the key if needed and writes <paramref name="value"/> as REG_SZ.</summary>
    /// <exception cref="InvalidOperationException">The key could not be opened for writing.</exception>
    void SetString(string keyPath, string valueName, string value);

    /// <summary>Deletes the value; a missing value or key is not an error.</summary>
    void DeleteValue(string keyPath, string valueName);
}

/// <summary>The real per-user registry, under <c>HKCU</c>.</summary>
public sealed class RegistryStore : IRegistryStore
{
    /// <summary>Creates the store.</summary>
    public RegistryStore()
    {
    }

    /// <inheritdoc />
    public string? GetString(string keyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    /// <inheritdoc />
    public void SetString(string keyPath, string valueName, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true)
            ?? throw new InvalidOperationException("startup-key-not-writable:" + keyPath);
        key.SetValue(valueName, value, RegistryValueKind.String);
    }

    /// <inheritdoc />
    public void DeleteValue(string keyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}
