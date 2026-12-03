using EcadMcadBridge.Altium.Application;

namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Structured import UI diagnostics. One correlation id is generated per button press and is carried
/// through validation, import and the result shown by the panel. Exception text is deliberately
/// limited to the type and message: no stack trace, credentials or tokens are written.
/// </summary>
internal static class BridgeImportDiagnostics
{
    public const string Clicked = "IMPORT-UI-001";
    public const string CommandAccepted = "IMPORT-UI-002";
    public const string PreflightStarted = "IMPORT-UI-003";
    public const string PreflightFinished = "IMPORT-UI-004";
    public const string ImportStarted = "IMPORT-UI-005";
    public const string Completed = "IMPORT-UI-006";
    public const string Failed = "IMPORT-UI-007";
    public const string Cancelled = "IMPORT-UI-008";
    public const string ResultDelivered = "IMPORT-UI-009";

    public static string NewCorrelationId() => Guid.NewGuid().ToString("N");

    public static void Write(
        string code,
        string correlationId,
        string stage,
        string result,
        string? detail = null,
        Exception? exception = null)
    {
        var level = code == Failed ? "ERROR" : code == Cancelled ? "WARN" : "INFO";
        var message = "correlationId=" + correlationId +
                      " stage=" + stage +
                      " result=" + result +
                      " diagnosticId=" + correlationId;
        if (!string.IsNullOrWhiteSpace(detail))
            message += " detail=" + detail;
        if (exception is not null)
            message += " exception=" + exception.GetType().Name + ": " + exception.Message;
        BridgeLogger.Write(level, code, message);
    }
}
