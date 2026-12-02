using EcadMcadBridge.Altium.Application;
using EcadMcadBridge.Core.Diagnostics;
using EcadMcadBridge.Core.Model;
using PCB;

namespace EcadMcadBridge.Altium.Adapter;

/// <summary>
/// Reads the operator's PCB selection into CAD-independent Top-only candidates.
/// Every SDK call here is read-only; the original selection is never changed.
/// </summary>
internal static class AltiumTopOnlySelectionReader
{
    public static IReadOnlyList<TopOnlySelectionCandidate> Read(IPCB_Board board) =>
        Read(board, allWhenEmpty: false);

    /// <summary>
    /// <paramref name="allWhenEmpty"/> implements the one-click import: when the operator has not
    /// selected anything, every board component becomes a candidate. The Top-only policy still
    /// rejects Bottom components, bodies and placements afterwards, so this never widens the gate.
    /// </summary>
    public static IReadOnlyList<TopOnlySelectionCandidate> Read(IPCB_Board board, bool allWhenEmpty)
    {
        ArgumentNullException.ThrowIfNull(board);

        var store = new PcbBoardSelectionStore(board);
        var selected = store.Capture();
        if (selected.Count == 0 && allWhenEmpty)
        {
            BridgeLogger.Write("INFO", "TOP_ONLY_SELECTION", "source=all-components; selection was empty");
            return ReadAll(board);
        }

        var candidates = new List<TopOnlySelectionCandidate>(selected.Count);
        foreach (var item in selected)
        {
            var reference = store.Describe(item);
            var component = ResolveComponent(item);
            if (component is null)
            {
                candidates.Add(new TopOnlySelectionCandidate(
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

    private static IReadOnlyList<TopOnlySelectionCandidate> ReadAll(IPCB_Board board)
    {
        var candidates = new List<TopOnlySelectionCandidate>();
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

    private static TopOnlySelectionCandidate Describe(IPCB_Component component, string? fallbackReference)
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
        var (readable, topOnly, modelAvailable) = InspectBodies(component);
        var reference = string.IsNullOrWhiteSpace(designator)
            ? fallbackReference ?? "unknown"
            : designator;
        return new TopOnlySelectionCandidate(reference, key, true, readable, topOnly, modelAvailable);
    }

    private static IPCB_Component? ResolveComponent(object item)
    {
        if (item is IPCB_Component component)
            return component;

        return item is IPCB_Primitive primitive ? primitive.GetState_Component() : null;
    }

    private static (bool Readable, bool TopOnly, bool ModelAvailable) InspectBodies(IPCB_Component component)
    {
        var iterator = component.GroupIterator_Create();
        if (iterator is null)
            return (false, false, false);

        var readable = true;
        var topOnly = true;
        var modelAvailable = false;
        try
        {
            iterator.AddFilter_ObjectSet(new TObjectSet { TObjectId.eComponentBodyObject });
            for (var primitive = iterator.FirstPCBObject(); primitive is not null; primitive = iterator.NextPCBObject())
            {
                if (primitive is not IPCB_ComponentBody body)
                    continue;

                topOnly &= body.GetBodyProjection() == TBoardSide.eBoardSide_Top;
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

        return (readable && topOnly, topOnly, modelAvailable);
    }
}
