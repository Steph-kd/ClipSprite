using System.Security.Cryptography;
using System.Text;
using System.Threading;
using ClipSprite.Shell.SingleInstance;
using Xunit;

namespace ClipSprite.Shell.Tests;

public sealed class SingleInstanceTests
{
    [Fact]
    public void NamesCarryEightHexCharactersOfTheExecutableHash()
    {
        const string executable = @"E:\Apps\ClipSprite\ClipSprite.App.exe";

        var names = SingleInstanceNames.ForExecutable(executable);

        var expected = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(executable.ToUpperInvariant())))[..8];

        Assert.Equal(@"Local\ClipSprite.SingleInstance." + expected, names.MutexName);
        Assert.Equal(@"Local\ClipSprite.Activate." + expected, names.ActivateEventName);
        Assert.Matches("^[0-9A-F]{8}$", expected);
    }

    [Fact]
    public void DifferentExecutablesGetDifferentNames()
    {
        var first = SingleInstanceNames.ForExecutable(@"E:\A\ClipSprite.exe");
        var second = SingleInstanceNames.ForExecutable(@"E:\B\ClipSprite.exe");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void SecondChannelIsNotPrimaryAndSignalsTheFirst()
    {
        var names = UniqueNames();
        using var primary = new MutexSingleInstanceChannel(names);
        Assert.True(primary.IsPrimary);

        // A mutex is re-entrant for its owning thread, so the "second process"
        // must be created on another thread - exactly like a real second process.
        using var secondary = CreateOnAnotherThread(names);

        Assert.False(secondary.IsPrimary);

        using var activated = new ManualResetEventSlim(false);
        primary.Activated += (_, _) => activated.Set();

        Assert.True(secondary.TrySignalPrimary());
        Assert.True(activated.Wait(TimeSpan.FromSeconds(10)), "primary never saw the activation signal");
    }

    [Fact]
    public void SignallingAfterDisposeReportsFailureInsteadOfThrowing()
    {
        using var secondary = CreateOnAnotherThread(UniqueNames());

        secondary.Dispose();

        Assert.False(secondary.TrySignalPrimary());
        Assert.False(secondary.TrySignalPrimary());
    }

    [Fact]
    public void DisposeIsIdempotent()
    {
        var names = UniqueNames();
        var primary = new MutexSingleInstanceChannel(names);

        primary.Dispose();
        primary.Dispose();

        using var next = new MutexSingleInstanceChannel(names);
        Assert.True(next.IsPrimary, "the mutex name was not released");
    }

    private static SingleInstanceNames UniqueNames()
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        return new SingleInstanceNames(
            @"Local\ClipSprite.SingleInstance.test" + id,
            @"Local\ClipSprite.Activate.test" + id);
    }

    private static MutexSingleInstanceChannel CreateOnAnotherThread(SingleInstanceNames names)
    {
        MutexSingleInstanceChannel? channel = null;
        var thread = new Thread(() => channel = new MutexSingleInstanceChannel(names));
        thread.Start();
        thread.Join();
        return Assert.IsType<MutexSingleInstanceChannel>(channel);
    }
}
