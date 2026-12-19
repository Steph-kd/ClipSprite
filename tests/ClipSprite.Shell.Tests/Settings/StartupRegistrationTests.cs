using ClipSprite.Shell.Startup;
using Xunit;

namespace ClipSprite.Shell.Tests.Settings;

/// <summary>
/// Task M2-4J F-12: the startup switch is no longer decorative - it writes one
/// value under the per-user Run key and reads it back.
/// </summary>
/// <remarks>
/// Every test here runs against an in-memory <see cref="IRegistryStore"/>. The
/// real Run key is never touched by a unit test; it is exercised once, by hand,
/// through the product's own code, and recorded in <c>registry-before/after</c>.
/// </remarks>
public sealed class StartupRegistrationTests
{
    /// <summary>An in-memory registry, recording every call.</summary>
    private sealed class FakeRegistryStore : IRegistryStore
    {
        public Dictionary<(string Key, string Value), string> Values { get; } = [];

        public List<string> Calls { get; } = [];

        public bool ThrowOnWrite { get; set; }

        public string? GetString(string keyPath, string valueName)
        {
            Calls.Add("get:" + valueName);
            return Values.TryGetValue((keyPath, valueName), out var value) ? value : null;
        }

        public void SetString(string keyPath, string valueName, string value)
        {
            Calls.Add("set:" + valueName);
            if (ThrowOnWrite)
            {
                throw new InvalidOperationException("startup-key-not-writable:" + keyPath);
            }

            Values[(keyPath, valueName)] = value;
        }

        public void DeleteValue(string keyPath, string valueName)
        {
            Calls.Add("delete:" + valueName);
            Values.Remove((keyPath, valueName));
        }
    }

    private static (RunKeyStartupRegistration Registration, FakeRegistryStore Store) Create()
    {
        var store = new FakeRegistryStore();
        return (new RunKeyStartupRegistration(store), store);
    }

    [Fact]
    public void Enable_writesQuotedPathWithAutostartFlag()
    {
        var (registration, store) = Create();

        registration.SetEnabled(true);

        // The registration writes the running executable, which under a test
        // host is the host itself - so the assertion is on the shape and on the
        // exact same string the product builder produces for that path.
        var value = Assert.Single(store.Values).Value;
        var processPath = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
        Assert.Equal("\"" + processPath + "\" --autostart", value);
        Assert.Equal(StartupCommand.Build(processPath), value);
        Assert.StartsWith("\"", value, StringComparison.Ordinal);
        Assert.EndsWith("--autostart", value, StringComparison.Ordinal);
        Assert.Contains(RunKeyStartupRegistration.ValueName, store.Values.Keys.Select(key => key.Value));
        Assert.Contains(RunKeyStartupRegistration.RunKeyPath, store.Values.Keys.Select(key => key.Key));
    }

    /// <summary>A path with spaces must still read back as one argument.</summary>
    [Fact]
    public void Enable_quotesAPathThatContainsSpaces()
    {
        var (registration, _) = Create();
        var path = @"C:\Program Files\Clip Sprite\ClipSprite.exe";

        var command = registration.BuildCommand(path);

        Assert.Equal("\"" + path + "\" --autostart", command);
        Assert.Equal(path, StartupCommand.TryGetExecutablePath(command));
    }

    [Fact]
    public void Disable_removesTheValue()
    {
        var (registration, store) = Create();
        registration.SetEnabled(true);
        Assert.Single(store.Values);

        registration.SetEnabled(false);

        Assert.Empty(store.Values);
        Assert.False(registration.IsEnabled());
    }

    [Fact]
    public void Disable_whenMissing_succeeds()
    {
        var (registration, store) = Create();

        registration.SetEnabled(false);

        Assert.Empty(store.Values);
        Assert.Contains("delete:" + RunKeyStartupRegistration.ValueName, store.Calls);
    }

    [Fact]
    public void IsEnabled_readsBackTheRealValue()
    {
        var (registration, store) = Create();
        Assert.False(registration.IsEnabled());

        registration.SetEnabled(true);
        Assert.True(registration.IsEnabled());

        // Changing the stored value behind the registration's back is visible:
        // the answer comes from the store, not from a cached flag.
        store.Values[(RunKeyStartupRegistration.RunKeyPath, RunKeyStartupRegistration.ValueName)] = string.Empty;
        Assert.False(registration.IsEnabled());

        store.Values.Remove((RunKeyStartupRegistration.RunKeyPath, RunKeyStartupRegistration.ValueName));
        Assert.False(registration.IsEnabled());

        store.Values[(RunKeyStartupRegistration.RunKeyPath, RunKeyStartupRegistration.ValueName)] =
            "\"E:\\Other\\ClipSprite.exe\" --autostart";
        Assert.True(registration.IsEnabled());
    }

    [Fact]
    public void AWriteFailure_surfacesSoTheUiCanKeepTheSwitchOff()
    {
        var (registration, store) = Create();
        store.ThrowOnWrite = true;

        var error = Assert.Throws<InvalidOperationException>(() => registration.SetEnabled(true));

        Assert.Contains("startup-key-not-writable", error.Message, StringComparison.Ordinal);
        Assert.Empty(store.Values);
    }

    /// <summary>
    /// The settings page saves through this helper; a refused write must come
    /// back with the state the registry is really in and a Chinese reason.
    /// </summary>
    [Fact]
    public void ARefusedWrite_reportsTheRealStateAndAChineseReason()
    {
        var (registration, store) = Create();
        store.ThrowOnWrite = true;

        var result = StartupSettingSync.Apply(registration, wanted: true);

        Assert.False(result.Succeeded);
        Assert.False(result.Applied);
        Assert.Contains("开机启动写入失败", result.Error, StringComparison.Ordinal);
        Assert.Contains("startup-key-not-writable", result.Error, StringComparison.Ordinal);
        Assert.Empty(store.Values);
    }

    [Fact]
    public void AnAcceptedWrite_readsBackAsTheAppliedState()
    {
        var (registration, store) = Create();

        var enable = StartupSettingSync.Apply(registration, wanted: true);
        Assert.True(enable.Succeeded);
        Assert.True(enable.Applied);
        Assert.Single(store.Values);

        var disable = StartupSettingSync.Apply(registration, wanted: false);
        Assert.True(disable.Succeeded);
        Assert.False(disable.Applied);
        Assert.Empty(store.Values);
    }

    /// <summary>An unchanged switch must not touch the key at all.</summary>
    [Fact]
    public void AMatchingSwitch_writesNothing()
    {
        var (registration, store) = Create();
        StartupSettingSync.Apply(registration, wanted: true);
        store.Calls.Clear();

        var again = StartupSettingSync.Apply(registration, wanted: true);

        Assert.True(again.Succeeded);
        Assert.True(again.Applied);
        Assert.DoesNotContain(store.Calls, call => call.StartsWith("set:", StringComparison.Ordinal));
        Assert.DoesNotContain(store.Calls, call => call.StartsWith("delete:", StringComparison.Ordinal));
    }
}
