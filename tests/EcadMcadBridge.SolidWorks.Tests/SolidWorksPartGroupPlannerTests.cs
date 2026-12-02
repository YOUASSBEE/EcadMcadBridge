using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class SolidWorksPartGroupPlannerTests
{
    [Fact]
    public void Build_BoundsUniquePartsAndKeepsOnePartPerGroup()
    {
        var parts = new[] { "part-a", "part-b", "part-c", "part-d", "part-e" };
        var decisions = new List<SolidWorksSyncDecision>();
        var requests = new Dictionary<string, SolidWorksPlacedOccurrence>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            Add(decisions, requests, part, 0);
            Add(decisions, requests, part, 1);
        }

        var groups = SolidWorksPartGroupPlanner.Build(decisions, requests, maxOpenParts: 2);

        Assert.Equal(new[] { 2, 2, 1 }, groups.Select(group => group.PartPaths.Count));
        Assert.All(groups, group => Assert.True(group.PartPaths.Count <= 2));
        var emitted = groups.SelectMany(group => group.Decisions).Select(item => item.Key).ToArray();
        Assert.Equal(decisions.Count, emitted.Length);
        Assert.Equal(
            decisions.Select(item => item.Key).OrderBy(item => item, StringComparer.Ordinal),
            emitted.OrderBy(item => item, StringComparer.Ordinal));
        Assert.All(groups, group =>
            Assert.Equal(
                group.PartPaths.Count,
                group.Decisions.Select(item => item.RequestedPartFileName).Distinct().Count()));
    }

    [Fact]
    public void Build_ReusesOnePartForSeveralOccurrences()
    {
        var decisions = new List<SolidWorksSyncDecision>();
        var requests = new Dictionary<string, SolidWorksPlacedOccurrence>(StringComparer.Ordinal);
        Add(decisions, requests, "shared", 0);
        Add(decisions, requests, "shared", 1);
        Add(decisions, requests, "shared", 2);
        Add(decisions, requests, "other", 0);

        var groups = SolidWorksPartGroupPlanner.Build(decisions, requests, maxOpenParts: 8);

        var sharedGroup = Assert.Single(
            groups,
            group => group.PartPaths.Any(part => Path.GetFileName(part) == "shared.SLDPRT"));
        Assert.Equal(3, sharedGroup.Decisions.Count(item => item.RequestedPartFileName == "shared.SLDPRT"));
        Assert.Single(groups);
    }

    [Fact]
    public void Build_DefaultLimit_IsBoundedAndDeterministic()
    {
        var decisions = new List<SolidWorksSyncDecision>();
        var requests = new Dictionary<string, SolidWorksPlacedOccurrence>(StringComparer.Ordinal);
        for (var index = 0; index < 20; index++)
            Add(decisions, requests, "part-" + index.ToString("D2"), 0);

        var first = SolidWorksPartGroupPlanner.Build(decisions, requests);
        var second = SolidWorksPartGroupPlanner.Build(decisions, requests);

        Assert.All(first, group => Assert.True(group.PartPaths.Count <= SolidWorksPartGroupPlanner.DefaultMaxOpenParts));
        Assert.Equal(
            first.SelectMany(group => group.PartPaths),
            second.SelectMany(group => group.PartPaths));
        Assert.Equal(
            first.SelectMany(group => group.Decisions).Select(item => item.Key),
            second.SelectMany(group => group.Decisions).Select(item => item.Key));
    }

    [Fact]
    public void Build_IgnoresActionsThatDoNotLoadParts()
    {
        var decisions = new[]
        {
            Decision("keep", 0, SolidWorksSyncAction.Preserve),
            Decision("replace", 0, SolidWorksSyncAction.ReplaceGeometry),
            Decision("add", 0, SolidWorksSyncAction.Add),
            Decision("stale", 0, SolidWorksSyncAction.MarkStale),
        };
        var requests = decisions.ToDictionary(
            item => item.Key,
            item => Request(item.RequestedPartFileName, item.BodyOrdinal),
            StringComparer.Ordinal);

        var groups = SolidWorksPartGroupPlanner.Build(decisions, requests, maxOpenParts: 8);

        var group = Assert.Single(groups);
        Assert.Equal(new[] { "replace.SLDPRT", "add.SLDPRT" }, group.PartPaths.Select(Path.GetFileName));
        Assert.Equal(
            new[] { SolidWorksSyncAction.ReplaceGeometry, SolidWorksSyncAction.Add },
            group.Decisions.Select(item => item.Action));
    }

    private static void Add(
        List<SolidWorksSyncDecision> decisions,
        Dictionary<string, SolidWorksPlacedOccurrence> requests,
        string part,
        int ordinal)
    {
        var decision = Decision(part, ordinal, SolidWorksSyncAction.Add);
        decisions.Add(decision);
        requests[decision.Key] = Request(decision.RequestedPartFileName, ordinal);
    }

    private static SolidWorksSyncDecision Decision(
        string part,
        int ordinal,
        SolidWorksSyncAction action)
    {
        var fileName = part + ".SLDPRT";
        var key = part + "\u001f" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new SolidWorksSyncDecision(
            key,
            "component-" + part,
            ordinal,
            part,
            action,
            "BRIDGE-" + part + "-" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture),
            fileName,
            fileName,
            "test");
    }

    private static SolidWorksPlacedOccurrence Request(string fileName, int ordinal) =>
        new(
            "component-" + Path.GetFileNameWithoutExtension(fileName),
            Path.GetFileNameWithoutExtension(fileName),
            ordinal,
            Path.Combine("native", fileName),
            Matrix4x4D.Identity);
}
