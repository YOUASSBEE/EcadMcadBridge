using EcadMcadBridge.Altium.UI;
using Xunit;

namespace EcadMcadBridge.Altium.Tests;

public sealed class BridgeOutputParserTests
{
    [Fact]
    public void Status_ParsesConnectionAndActiveDocument()
    {
        var status = BridgeOutputParser.ParseStatus("""
        {
          "mode": "ui-status",
          "connected": true,
          "connectionMessage": "Connected.",
          "version": "34.3.2",
          "build": "34/34/0",
          "activeTitle": "Main.SLDASM",
          "activeType": "assembly",
          "activePath": "C:\\work\\Main.SLDASM",
          "componentCount": 4,
          "assemblyPath": "C:\\work\\Main.SLDASM",
          "verification": "Healthy:verified"
        }
        """);

        Assert.True(status.Connected);
        Assert.Equal("34.3.2", status.Version);
        Assert.Equal("assembly", status.ActiveType);
        Assert.Equal(4, status.ComponentCount);
        Assert.Equal("Healthy:verified", status.Verification);
    }

    [Fact]
    public void Preview_ParsesComponentsDecisionsAndBlockers()
    {
        var preview = BridgeOutputParser.ParsePreview("""
        {
          "schema": "ecad-mcad-bridge/solidworks-sync-preview",
          "schemaVersion": "1.0.0",
          "previewId": "preview-1",
          "assemblyPath": "C:\\work\\Main.SLDASM",
          "packagePath": "C:\\packages\\p1",
          "excludedDesignators": ["R1"],
          "packageFingerprint": "pkg-fp",
          "inventoryFingerprint": "inv-fp",
          "ownershipFingerprint": "own-fp",
          "planFingerprint": "plan-fp",
          "canApply": false,
          "reason": "Blocked by placement policy.",
          "inventoryVerified": true,
          "inventoryStatus": "verified",
          "components": [
            {
              "componentId": "component-1",
              "bodyOrdinal": 0,
              "designator": "R1",
              "occurrenceName": "BRIDGE-1",
              "expectedOccurrence": "BRIDGE-2",
              "currentState": "present",
              "packageState": "present",
              "ownership": "bridge-owned",
              "action": "Block",
              "placement": "changed",
              "geometry": "changed",
              "currentPart": "old.SLDPRT",
              "expectedPart": "new.SLDPRT",
              "currentTransform": "1,0,0,0",
              "expectedTransform": "0,1,0,0",
              "bodyCount": 1,
              "assetPath": "models/r1.step",
              "assetSha256": "abc123",
              "suppressed": false,
              "geometryFingerprint": "geom-fp",
              "placementFingerprint": "place-fp",
              "identityFingerprint": "ident-fp",
              "classification": "PlacementChanged",
              "reasonCode": "SW-PLC-006",
              "evidence": "Placement change is not applied silently.",
              "mutatesAssembly": false,
              "willChangeAssembly": true,
              "reasons": ["Placement policy"]
            }
          ],
          "summary": {
            "preserve": 0, "reactivate": 0, "replaceGeometry": 1, "add": 0,
            "markStale": 0, "conflict": 0, "unresolvedIdentity": 0
          },
          "inventory": [
            {
              "occurrenceName": "BRIDGE-1",
              "nativePartFileName": "old.SLDPRT",
              "transform": [1, 0, 0, 0],
              "isFixed": false
            }
          ],
          "ownership": [
            {
              "componentId": "component-1",
              "bodyOrdinal": 0,
              "designator": "R1",
              "occurrenceName": "BRIDGE-1",
              "nativePartFileName": "old.SLDPRT",
              "transform": [1, 0, 0, 0],
              "status": "active"
            }
          ],
          "incremental": {
            "totalOccurrences": 1,
            "unchanged": 0,
            "added": 0,
            "removed": 0,
            "geometryChanged": 1,
            "placementChanged": 1,
            "identityUnresolved": 0,
            "conflict": 0,
            "estimatedMutationCount": 0,
            "noOpCount": 1,
            "decisions": [
              {
                "componentId": "component-1",
                "bodyOrdinal": 0,
                "occurrenceName": "BRIDGE-1",
                "classification": "PlacementChanged",
                "action": "Block",
                "reasonCode": "SW-PLC-006",
                "evidence": "Placement change is not applied silently.",
                "mutatesAssembly": false,
                "geometryFingerprint": "1|0,0,0,10,10,10"
              }
            ]
          },
          "blockingReasons": [
            { "code": "SW-PLC-006", "severity": "Error", "message": "Placement policy." }
          ],
          "warnings": []
        }
        """, @"C:\work\preview.json");

        Assert.Equal("preview-1", preview.PreviewId);
        Assert.False(preview.CanApply);
        Assert.Single(preview.Components);
        var component = preview.Components[0];
        Assert.Equal("component-1", component.ComponentId);
        Assert.Equal("BRIDGE-2", component.ExpectedOccurrence);
        Assert.Equal("old.SLDPRT", component.CurrentPart);
        Assert.Equal("new.SLDPRT", component.ExpectedPart);
        Assert.Equal("1,0,0,0", component.CurrentTransform);
        Assert.Equal("0,1,0,0", component.ExpectedTransform);
        Assert.Equal(1, component.BodyCount);
        Assert.Equal("models/r1.step", component.AssetPath);
        Assert.Equal("abc123", component.AssetSha256);
        Assert.False(component.Suppressed);
        Assert.Equal("geom-fp", component.GeometryFingerprint);
        Assert.Equal("place-fp", component.PlacementFingerprint);
        Assert.Equal("ident-fp", component.IdentityFingerprint);
        Assert.Equal("PlacementChanged", component.Classification);
        Assert.Single(component.Reasons);
        Assert.Single(preview.Decisions);
        Assert.Equal("SW-PLC-006", preview.Decisions[0].ReasonCode);
        Assert.Equal(1, preview.Summary.GeometryChanged);
        Assert.Single(preview.BlockingReasons);
        Assert.Equal(@"C:\work\preview.json", preview.RawJsonPath);
        Assert.Contains("R1", preview.ExcludedDesignators!);
        Assert.Equal("pkg-fp", preview.PackageFingerprint);
        Assert.Equal("plan-fp", preview.PlanFingerprint);
        Assert.Single(preview.Inventory!);
        Assert.Single(preview.Ownership!);
    }

    [Fact]
    public void Preparation_ApplyAndReconcile_ParseResultContracts()
    {
        var preparation = BridgeOutputParser.ParsePreparation("""
        {
          "mode": "sync-prepare",
          "readyForCadExecution": true,
          "preparedCount": 1,
          "reusedCount": 1,
          "taskDurations": [
            { "taskId": "task:1", "artifactFingerprint": "fp", "status": "Prepared", "durationMs": 12.5 },
            { "taskId": "task:2", "artifactFingerprint": "fp2", "status": "Reused", "durationMs": 0 }
          ],
          "blockers": []
        }
        """, "prep.json");
        Assert.True(preparation.ReadyForCadExecution);
        Assert.Equal(2, preparation.Tasks.Count);
        Assert.Equal("Prepared", preparation.Tasks[0].Status);

        var apply = BridgeOutputParser.ParseApply("""
        {
          "mode": "sync-apply",
          "status": "Verified",
          "success": true,
          "verified": true,
          "appliedActions": ["Replace component-1"],
          "blockingReasons": [],
          "warnings": ["warning"],
          "reason": "Verified after reopen.",
          "previewId": "preview-1",
          "rejectionCode": null
        }
        """, "apply.json");
        Assert.True(apply.Verified);
        Assert.Single(apply.AppliedActions);
        Assert.Equal("Verified after reopen.", apply.Reason);

        var reconcile = BridgeOutputParser.ParseReconcile("""
        {
          "mode": "sync-reconcile",
          "status": "VerifiedApplied",
          "confirmedActualState": true,
          "blockers": [],
          "warnings": [],
          "reason": "Confirmed.",
          "previewId": "preview-1"
        }
        """, "reconcile.json");
        Assert.True(reconcile.ConfirmedActualState);
        Assert.Equal("VerifiedApplied", reconcile.Status);
    }

    [Fact]
    public void InitialImport_ParsesSuccessAndErrors()
    {
        var result = BridgeOutputParser.ParseInitialImport("""
        {
          "mode": "initial-import",
          "success": true,
          "assemblyPath": "C:\\work\\Initial.SLDASM",
          "sideCarPath": "C:\\work\\Initial.bridge-sync.json",
          "confirmedSyncId": "sync-initial",
          "components": 112,
          "boardOccurrences": 1,
          "identityCount": 113,
          "diagnostics": []
        }
        """);

        Assert.True(result.Success);
        Assert.Equal(112, result.Components);
        Assert.Equal(1, result.BoardOccurrences);
        Assert.Equal(113, result.IdentityCount);
        Assert.Equal("sync-initial", result.ConfirmedSyncId);
    }

    [Fact]
    public void InvalidPreview_ThrowsBridgeUiException()
    {
        Assert.Throws<BridgeUiException>(() => BridgeOutputParser.ParsePreview("{not json", "x"));
        Assert.Throws<BridgeUiException>(() => BridgeOutputParser.ParsePreview("{}", "x"));
    }
}
