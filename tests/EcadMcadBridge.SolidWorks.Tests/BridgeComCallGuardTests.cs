using System.Reflection;
using System.Runtime.InteropServices;
using EcadMcadBridge.SolidWorks.Interop;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeComCallGuardTests
{
    [Fact]
    public void Execute_RecordsCompletedCall()
    {
        var guard = new BridgeComCallGuard();

        var value = guard.Execute("OpenDoc6", () => 42);

        Assert.Equal(42, value);
        Assert.False(guard.Abandoned);
        Assert.True(guard.CanCall);
        var record = Assert.Single(guard.Records);
        Assert.Equal("OpenDoc6", record.Operation);
        Assert.Equal(BridgeComCallOutcome.Completed, record.Outcome);
    }

    [Fact]
    public void Execute_ClassifiesRpcFailureAndRefusesEveryLaterCall()
    {
        var guard = new BridgeComCallGuard();
        var calls = 0;

        var failure = Assert.Throws<BridgeComAbandonedException>(() =>
            guard.Execute<int>("LoadFile4", () =>
            {
                calls++;
                throw new COMException("server unavailable", unchecked((int)0x800706BA));
            }));

        Assert.Equal("LoadFile4", failure.Operation);
        Assert.NotNull(failure.InnerException);
        Assert.True(guard.Abandoned);
        Assert.False(guard.CanCall);
        Assert.Contains("unavailable", guard.AbandonReason!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(BridgeComCallOutcome.RpcUnavailable, Assert.Single(guard.Records).Outcome);

        var refused = Assert.Throws<BridgeComAbandonedException>(() =>
            guard.Execute("Save3", () => { calls++; return true; }));

        Assert.Equal("Save3", refused.Operation);
        Assert.Equal(1, calls);
        Assert.Equal(BridgeComCallOutcome.Refused, guard.Records[^1].Outcome);
    }

    [Fact]
    public void Execute_DoesNotAbandonOnOrdinaryFailure()
    {
        var guard = new BridgeComCallGuard();

        Assert.Throws<InvalidOperationException>(() =>
            guard.Execute<bool>("AddComponent5", () => throw new InvalidOperationException("null component")));

        Assert.False(guard.Abandoned);
        Assert.True(guard.CanCall);
        Assert.Empty(guard.Records);
    }

    [Fact]
    public void MarkUnresponsive_BlocksFurtherCallsWithoutStoppingAnything()
    {
        var guard = new BridgeComCallGuard();
        var calls = 0;

        guard.MarkUnresponsive("LoadFile4", TimeSpan.FromMinutes(40), "STEP import did not return.");

        Assert.True(guard.Unresponsive);
        Assert.False(guard.CanCall);
        Assert.Contains("stopped responding", guard.AbandonReason!, StringComparison.Ordinal);

        Assert.Throws<BridgeComAbandonedException>(() =>
            guard.Execute("CloseDoc", () => { calls++; return true; }));
        Assert.Equal(0, calls);
        Assert.Equal(BridgeComCallOutcome.Unresponsive, guard.Records[0].Outcome);
        Assert.Equal(BridgeComCallOutcome.Refused, guard.Records[^1].Outcome);
    }

    [Fact]
    public void Execute_ClassifiesSlowCallsWithoutAbandoning()
    {
        var guard = new BridgeComCallGuard(slowThreshold: TimeSpan.FromMilliseconds(1));

        guard.Execute("ImportStep", () => Thread.Sleep(25));

        var record = Assert.Single(guard.Records);
        Assert.Equal(BridgeComCallOutcome.Slow, record.Outcome);
        Assert.False(guard.Abandoned);
        Assert.True(guard.CanCall);
    }

    [Fact]
    public void Guard_ExposesNoProcessOrThreadTerminationPath()
    {
        var methods = typeof(BridgeComCallGuard)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Select(item => item.Name)
            .ToArray();

        Assert.DoesNotContain(methods, name =>
            name.Contains("Kill", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Terminate", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Abort", StringComparison.OrdinalIgnoreCase)
            || name.Contains("QuitApp", StringComparison.OrdinalIgnoreCase));
    }
}
