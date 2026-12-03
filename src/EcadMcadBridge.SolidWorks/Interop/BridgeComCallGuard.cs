using System.Diagnostics;

namespace EcadMcadBridge.SolidWorks.Interop;

/// <summary>Outcome of one measured COM call made through <see cref="BridgeComCallGuard"/>.</summary>
public enum BridgeComCallOutcome
{
    Completed,
    Slow,
    RpcUnavailable,
    Unresponsive,
    Refused,
}

/// <summary>Measured COM call with its classification.</summary>
public sealed record BridgeComCallRecord(
    string Operation,
    DateTimeOffset StartedUtc,
    TimeSpan Elapsed,
    BridgeComCallOutcome Outcome,
    string? Detail);

/// <summary>
/// Thrown when the guard refuses a call because the session is already abandoned or unresponsive.
/// The original failure, when present, is kept as the inner exception.
/// </summary>
public sealed class BridgeComAbandonedException : Exception
{
    public BridgeComAbandonedException(string operation, string? reason, Exception? inner = null)
        : base("SOLIDWORKS COM session was abandoned before '" + operation + "': " +
               (string.IsNullOrWhiteSpace(reason) ? "the session is no longer responsive." : reason),
               inner)
    {
        Operation = operation;
        Reason = reason;
    }

    public string Operation { get; }

    public string? Reason { get; }
}

/// <summary>
/// Measures and classifies SOLIDWORKS COM calls and stops the current runtime session after a
/// confirmed RPC failure. It deliberately cannot cancel a call that is already blocked: a
/// CancellationToken cannot interrupt a synchronous COM call, and the guard never aborts a thread
/// or terminates the SOLIDWORKS process. A watchdog may only mark the session
/// <see cref="BridgeComCallOutcome.Unresponsive"/>; the operator decides what happens next.
/// </summary>
public sealed class BridgeComCallGuard
{
    public static readonly TimeSpan DefaultSlowThreshold = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _time;
    private readonly TimeSpan _slowThreshold;
    private readonly List<BridgeComCallRecord> _records = new();
    private bool _abandoned;
    private bool _unresponsive;
    private string? _abandonReason;

    public BridgeComCallGuard(TimeProvider? time = null, TimeSpan? slowThreshold = null)
    {
        _time = time ?? TimeProvider.System;
        _slowThreshold = slowThreshold ?? DefaultSlowThreshold;
    }

    /// <summary>True once an RPC failure or an explicit unresponsive verdict stopped the session.</summary>
    public bool Abandoned => _abandoned;

    /// <summary>True when a watchdog observed a call that did not return in its diagnostic budget.</summary>
    public bool Unresponsive => _unresponsive;

    public string? AbandonReason => _abandonReason;

    /// <summary>False means no further COM call may be attempted in this session.</summary>
    public bool CanCall => !_abandoned && !_unresponsive;

    public IReadOnlyList<BridgeComCallRecord> Records => _records;

    public T Execute<T>(string operation, Func<T> call)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(call);

        if (!CanCall)
        {
            Record(operation, DateTimeOffset.UtcNow, TimeSpan.Zero, BridgeComCallOutcome.Refused, _abandonReason);
            throw new BridgeComAbandonedException(operation, _abandonReason);
        }

        var startedUtc = _time.GetUtcNow();
        var timestamp = Stopwatch.GetTimestamp();
        try
        {
            var result = call();
            var elapsed = Stopwatch.GetElapsedTime(timestamp);
            Record(
                operation,
                startedUtc,
                elapsed,
                elapsed >= _slowThreshold ? BridgeComCallOutcome.Slow : BridgeComCallOutcome.Completed,
                elapsed >= _slowThreshold ? "elapsed " + Describe(elapsed) + "." : null);
            return result;
        }
        catch (Exception ex) when (ex is not BridgeComAbandonedException)
        {
            var elapsed = Stopwatch.GetElapsedTime(timestamp);
            if (SolidWorksComFailure.IsUnavailable(ex))
            {
                Abandon(
                    operation,
                    "RPC/COM unavailable during '" + operation + "': " + ex.GetType().Name +
                    " 0x" + ex.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ".",
                    BridgeComCallOutcome.RpcUnavailable,
                    startedUtc,
                    elapsed,
                    ex);
            }

            throw;
        }
    }

    public void Execute(string operation, Action call)
    {
        ArgumentNullException.ThrowIfNull(call);
        Execute(operation, () =>
        {
            call();
            return true;
        });
    }

    /// <summary>
    /// Watchdog entry point: the current call exceeded the diagnostic budget and the CAD session
    /// must be treated as unusable. No thread or process is stopped here.
    /// </summary>
    public void MarkUnresponsive(string operation, TimeSpan elapsed, string? detail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        _unresponsive = true;
        _abandonReason = "SOLIDWORKS stopped responding during '" + operation + "' after " +
                         Describe(elapsed) + (string.IsNullOrWhiteSpace(detail) ? "." : ": " + detail);
        Record(operation, _time.GetUtcNow(), elapsed, BridgeComCallOutcome.Unresponsive, _abandonReason);
    }

    private void Abandon(
        string operation,
        string reason,
        BridgeComCallOutcome outcome,
        DateTimeOffset startedUtc,
        TimeSpan elapsed,
        Exception failure)
    {
        _abandoned = true;
        _abandonReason = reason;
        Record(operation, startedUtc, elapsed, outcome, reason);
        throw new BridgeComAbandonedException(operation, reason, failure);
    }

    private void Record(
        string operation,
        DateTimeOffset startedUtc,
        TimeSpan elapsed,
        BridgeComCallOutcome outcome,
        string? detail)
    {
        _records.Add(new BridgeComCallRecord(operation, startedUtc, elapsed, outcome, detail));
    }

    private static string Describe(TimeSpan elapsed) =>
        elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";
}
