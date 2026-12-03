using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncExclusionPlanTests
{
    [Fact]
    public void ExcludedExistingComponent_BecomesPreserveNotReplace()
    {
        var state = State(Entity("component-1", "R1", "PartA.SLDPRT", Matrix4x4D.Identity));
        var request = Request("component-1", "R1", "New.SLDPRT", Matrix4x4D.CreateTranslation(10, 0, 0));
        var excluded = BridgeSyncExclusionPlan.Normalize(new[] { "R1" });

        var effective = BridgeSyncExclusionPlan.EffectiveRequests(new[] { request }, state, excluded);
        var single = Assert.Single(effective);
        Assert.Equal("PartA.SLDPRT", Path.GetFileName(single.NativePartPath));
        Assert.Equal(Matrix4x4D.Identity, single.Transform);

        var occurrences = BridgeSyncExclusionPlan.EffectiveOccurrences(new[] { request }, state, excluded);
        var actual = new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-1", 0),
                "PartA.SLDPRT", Matrix4x4D.Identity, false),
        };
        var plan = SolidWorksAssemblySyncPlanner.Build(occurrences, state, actual, "Assembly.SLDASM");
        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(SolidWorksSyncAction.Preserve, decision.Action);
        Assert.Equal("R1", decision.Designator);
    }

    [Fact]
    public void ExcludedNewComponent_IsOmittedFromTheEffectivePlan()
    {
        var state = State();
        var request = Request("component-2", "R2", "New.SLDPRT", Matrix4x4D.Identity);
        var excluded = BridgeSyncExclusionPlan.Normalize(new[] { "R2" });

        var effective = BridgeSyncExclusionPlan.EffectiveRequests(new[] { request }, state, excluded);
        Assert.Empty(effective);

        var plan = SolidWorksAssemblySyncPlanner.Build(
            BridgeSyncExclusionPlan.EffectiveOccurrences(new[] { request }, state, excluded),
            state,
            Array.Empty<SolidWorksAssemblyComponentSnapshot>(),
            "Assembly.SLDASM");
        Assert.Empty(plan.Decisions);
    }

    [Fact]
    public void UnknownExclusion_IsReported()
    {
        var state = State(Entity("component-1", "R1", "PartA.SLDPRT", Matrix4x4D.Identity));
        var request = Request("component-1", "R1", "PartA.SLDPRT", Matrix4x4D.Identity);
        var excluded = BridgeSyncExclusionPlan.Normalize(new[] { "R9" });

        var unknown = BridgeSyncExclusionPlan.UnknownExclusions(new[] { request }, state, excluded);
        Assert.Equal(new[] { "R9" }, unknown);
    }

    [Fact]
    public void IncrementalDecisionForExcludedComponent_IsPreservedNoOp()
    {
        var state = State(Entity("component-1", "R1", "PartA.SLDPRT", Matrix4x4D.Identity));
        var request = Request("component-1", "R1", "PartA.SLDPRT", Matrix4x4D.Identity);
        var excluded = BridgeSyncExclusionPlan.Normalize(new[] { "R1" });
        var decisions = new[]
        {
            Decision("component-1", "R1", BridgeIncrementalClassification.GeometryChanged,
                BridgeIncrementalAction.Replace, true),
        };

        var transformed = BridgeSyncExclusionPlan.ApplyToDecisions(decisions, new[] { request }, state, excluded);

        var single = Assert.Single(transformed);
        Assert.Equal(BridgeIncrementalClassification.Preserved, single.Classification);
        Assert.Equal(BridgeIncrementalAction.NoOp, single.Action);
        Assert.False(single.MutatesAssembly);
        Assert.Equal("excluded_by_operator", single.ReasonCode);
    }

    private static BridgeAssemblyState State(params BridgeAssemblyEntity[] entities) =>
        new("ecad-mcad-bridge/solidworks-bridge-assembly", "1.1.0", "Assembly.SLDASM", entities, null);

    private static BridgeAssemblyEntity Entity(
        string componentId,
        string designator,
        string part,
        Matrix4x4D transform) =>
        new(
            componentId,
            0,
            designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(componentId, 0),
            part,
            transform,
            BridgeAssemblyEntityStatus.Active);

    private static SolidWorksPlacementRequest Request(
        string componentId,
        string designator,
        string part,
        Matrix4x4D transform) =>
        new(
            componentId,
            designator,
            0,
            "asset.step",
            part,
            transform,
            new ModelStateInput(0, 0, 0, 0),
            "package",
            ComponentBodyProjection.Unknown,
            BoardSide.Top,
            0,
            null,
            0,
            Vector2Mm.Zero,
            Vector2Mm.Zero,
            Vector2Mm.Zero);

    private static BridgeIncrementalDecision Decision(
        string componentId,
        string designator,
        BridgeIncrementalClassification classification,
        BridgeIncrementalAction action,
        bool mutates) =>
        new(
            SolidWorksAssemblySyncPlanner.BuildKey(componentId, 0),
            componentId,
            0,
            "BRIDGE-" + designator,
            classification,
            action,
            "geometry",
            "placement",
            "identity",
            "reason",
            "evidence",
            mutates);
}
