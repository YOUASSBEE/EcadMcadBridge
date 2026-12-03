using EcadMcadBridge.Altium.Application;
using EcadMcadBridge.Core.Diagnostics;
using EcadMcadBridge.Core.Model;
using PCB;

namespace EcadMcadBridge.Altium.Adapter;

/// <summary>
/// Reads the operator's PCB selection into CAD-independent two-sided candidates.
/// Every SDK call here is read-only; the original selection is never changed.
/// </summary>
internal static class AltiumTwoSidedSelectionReader
{
    public static IReadOnlyList<TwoSidedSelectionCandidate> Read(IPCB_Board board) =>
        Read(board, allWhenEmpty: false);

    /// <summary>
    /// <paramref name="allWhenEmpty"/> implements the one-click import: when the operator has not
    /// selected anything, every board component becomes a candidate. The two-sided policy accepts
    /// both Top and Bottom components and bodies, and only rejects components whose ownership or
    /// body projection cannot be proven.
    /// </summary>
    public static IReadOnlyList<TwoSidedSelectionCandidate> Read(IPCB_Board board, bool allWhenEmpty)
    {
        ArgumentNullException.ThrowIfNull(board);

        var store = new PcbBoardSelectionStore(board);
        var selected = store.Capture();
        if (selected.Count == 0 && allWhenEmpty)
        {
            BridgeLogger.Write("INFO", "TWO_SIDED_SELECTION", "source=all-components; selection was empty");
            return ReadAll(board);
        }

        var candidates = new List<TwoSidedSelectionCandidate>(selected.Count);
        foreach (var item in selected)
        {
            var reference = store.Describe(item);
            var component = ResolveComponent(item);
            if (component is null)
            {
                candidates.Add(new TwoSidedSelectionCandidate(
                    string.IsNullOrWhiteSpace(reference) ? "unknown" : reference,
                    new AltiumComponentKey(null, null, string.Empty, 0, 0, 0, BoardSide.Top),
                    false,
                    false,
                    false,
                    false));
                continue;
            }

            candidates.Add(Describe(component, string.IsNullOrWhiteSpace(reference) ? null : reference));
        }

        return candidates;
    }

    private static IReadOnlyList<TwoSidedSelectionCandidate> ReadAll(IPCB_Board board)
    {
        var candidates = new List<TwoSidedSelectionCandidate>();
        var iterator = board.BoardIterator_Create();
        try
        {
            var objectSet = new TObjectSet();
            objectSet.Add(TObjectId.eComponentObject);
            iterator.AddFilter_ObjectSet(objectSet);
            iterator.AddFilter_Method(TIterationMethod.eProcessAll);
            for (var primitive = iterator.FirstPCBObject();
                 primitive is not null;
                 primitive = iterator.NextPCBObject())
            {
                if (primitive is IPCB_Component component)
                    candidates.Add(Describe(component, fallbackReference: null));
            }
        }
        finally
        {
            board.BoardIterator_Destroy(ref iterator);
        }

        return candidates;
    }

    private static TwoSidedSelectionCandidate Describe(IPCB_Component component, string? fallbackReference)
    {
        var designator = component.GetState_Name()?.GetState_Text() ?? string.Empty;
        var key = new AltiumComponentKey(
            component.GetState_UniqueId(),
            component.GetState_SourceUniqueId(),
            designator,
            component.GetState_XLocation(),
            component.GetState_YLocation(),
            AngleNormalizer.NormalizeDegrees(component.GetState_Rotation()),
            AltiumBoardSnapshotAdapter.ResolveComponentSide(component));
        var (readable, projectionsValid, modelAvailable) = InspectBodies(component);
        var reference = string.IsNullOrWhiteSpace(designator)
            ? fallbackReference ?? "unknown"
            : designator;
        return new TwoSidedSelectionCandidate(reference, key, true, readable, projectionsValid, modelAvailable);
    }

    private static IPCB_Component? ResolveComponent(object item)
    {
        if (item is IPCB_Component component)
            return component;

        return item is IPCB_Primitive primitive ? primitive.GetState_Component() : null;
    }

    private static (bool Readable, bool ProjectionsValid, bool ModelAvailable) InspectBodies(IPCB_Component component)
    {
        var iterator = component.GroupIterator_Create();
        if (iterator is null)
            return (false, false, false);

        var readable = true;
        var projectionsValid = true;
        var modelAvailable = false;
        try
        {
            iterator.AddFilter_ObjectSet(new TObjectSet { TObjectId.eComponentBodyObject });
            for (var primitive = iterator.FirstPCBObject(); primitive is not null; primitive = iterator.NextPCBObject())
            {
                if (primitive is not IPCB_ComponentBody body)
                    continue;

                var projection = body.GetBodyProjection();
                projectionsValid &= projection is TBoardSide.eBoardSide_Top or TBoardSide.eBoardSide_Bottom;
                IPCB_Model? model = null;
                try
                {
                    model = body.GetModel();
                }
                catch
                {
                    readable = false;
                }

                modelAvailable |= model is not null;
            }
        }
        catch
        {
            readable = false;
        }
        finally
        {
            component.GroupIterator_Destroy(ref iterator);
        }

        return (readable, projectionsValid, modelAvailable);
    }
}
