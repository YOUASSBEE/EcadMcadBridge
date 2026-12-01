namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>One bounded set of unique native parts and the mutations that use them.</summary>
internal sealed record SolidWorksPartGroup(
    IReadOnlyList<string> PartPaths,
    IReadOnlyList<SolidWorksSyncDecision> Decisions);

/// <summary>
/// Groups assembly mutations by unique native part without opening more than the configured
/// number of Part documents at once. Decisions for one Part always stay in the same group.
/// </summary>
internal static class SolidWorksPartGroupPlanner
{
    public const int DefaultMaxOpenParts = 8;

    public static IReadOnlyList<SolidWorksPartGroup> Build(
        IReadOnlyList<SolidWorksSyncDecision> decisions,
        IReadOnlyDictionary<string, SolidWorksPlacedOccurrence> requests,
        int maxOpenParts = DefaultMaxOpenParts)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(requests);
        var limit = Math.Max(1, maxOpenParts);
        var partOrder = new List<string>();
        var byPart = new Dictionary<string, List<(int Index, SolidWorksSyncDecision Decision)>>(
            StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < decisions.Count; index++)
        {
            var decision = decisions[index];
            if (decision.Action is not (SolidWorksSyncAction.Add or SolidWorksSyncAction.ReplaceGeometry))
                continue;
            if (!requests.TryGetValue(decision.Key, out var request))
                continue;

            var path = request.NativePartPath;
            if (!byPart.TryGetValue(path, out var entries))
            {
                entries = new List<(int Index, SolidWorksSyncDecision Decision)>();
                byPart[path] = entries;
                partOrder.Add(path);
            }

            entries.Add((index, decision));
        }

        var groups = new List<SolidWorksPartGroup>();
        for (var offset = 0; offset < partOrder.Count; offset += limit)
        {
            var parts = partOrder.Skip(offset).Take(limit).ToArray();
            var groupDecisions = parts
                .SelectMany(part => byPart[part])
                .OrderBy(item => item.Index)
                .Select(item => item.Decision)
                .ToArray();
            groups.Add(new SolidWorksPartGroup(parts, groupDecisions));
        }

        return groups;
    }
}
