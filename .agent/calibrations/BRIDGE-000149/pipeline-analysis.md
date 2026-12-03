# BRIDGE-000149 — Pipeline Analysis (current placement path)

Status: analysis only. No implementation change in this task.

This document follows the real data path
`Altium SDK → extraction → representation plan → transform → SOLIDWORKS insertion → persistence → sidecar identity`
and records where each value is computed today, so the migration can keep, adapt or replace each part deliberately.

Source of truth: `src/EcadMcadBridge.Core/Placement/PlacementTransformBuilder.cs`,
`src/EcadMcadBridge.SolidWorks/Placement/SolidWorksPlacementRequestBuilder.cs`,
`src/EcadMcadBridge.Altium/Adapter/AltiumComponentModelReader.cs`,
`src/EcadMcadBridge.Altium/Adapter/AltiumModelMetadataMapper.cs`,
`src/EcadMcadBridge.Core/Model/ComponentModels.cs`,
`src/EcadMcadBridge.SolidWorks/Assemblies/BridgeAssemblyState.cs`.

## 1. Stage map

| # | Stage | Code | Output | Current owner of the value |
|---|---|---|---|---|
| S1 | Altium component snapshot | `Adapter/PcbSnapshotReader.cs`, `Adapter/AltiumBoardSnapshotAdapter.cs` | `BoardSnapshot`: position, rotation, side, footprint, pads, outline | Altium |
| S2 | Body / model extraction | `Adapter/AltiumComponentModelReader.cs`, `Adapter/AltiumComponentModelRequestBuilder.cs` | `models.json` + STEP assets per body | Altium + SDK export |
| S3 | Representation plan | `Core/Packaging/PackageRepresentationManifest.cs`, `Core/Model/ComponentModels.cs` | `representationKind`, body list, geometry status | Bridge Core |
| S4 | Placement request | `SolidWorks/Placement/SolidWorksPlacementRequestBuilder.cs` | `SolidWorksPlacementRequest` | Bridge SolidWorks |
| S5 | Transform solve | `Core/Placement/PlacementTransformBuilder.cs`, `Core/Placement/BottomTransformContract.cs` | 4×4 board-local matrix | Bridge Core |
| S6 | STEP import | `SolidWorks/Importing/SolidWorksImportPlan.cs`, `Assemblies/StepGeometryPipeline.cs` | `.SLDPRT` per body | SOLIDWORKS |
| S7 | Assembly insertion | `Assemblies/BridgeMultiComponentAssemblyService.cs` (`AddComponents3`) | occurrence + applied transform | SOLIDWORKS |
| S8 | Persistence | `Assemblies/BridgeAssemblyState.cs`, `.bridge-sync.json` | entities, transforms, identities | Bridge SolidWorks |
| S9 | Reopen / verify | `Assemblies/SolidWorksAssemblyRecoveryService.cs`, `BridgeSyncReconciliationService.cs` | `IComponent2.GetID()` ↔ `GetComponentByID(int)` | SOLIDWORKS |

## 2. Where the values come from today

### 2.1 Component position and rotation

- `IPCB_Component.GetState_XLocation/YLocation()` → IU, mapped to mm.
- `IPCB_Component.GetState_Rotation()` → degrees, normalized by `AngleNormalizer`.
- Side from the component layer, mapped to `BoardSide.Top/Bottom`.
- Board-local X/Y = component position − board outline minimum (`BoardOutlineBounds`).

### 2.2 ModelState and Dz

- `IPCB_Model.GetState(out rotX, out rotY, out rotZ, out dz)`.
- `dz` is stored as `ModelState.DzIu` and `DzMm` in `ComponentModels.cs`.
- `SolidWorksPlacementRequestBuilder` passes it as `ModelStateInput(rx, ry, rz, dz)` with `ModelStateSource.PlacedBodyEffective`.
- `PlacementTransformBuilder.Normalize` removes component rotation from `Rz` for `PlacedBodyEffective`, so the footprint state is applied exactly once.
- Today `DzMm` is applied exactly once, as `T(0,0,dz)` between the surface translation and the state rotation. There is no second application elsewhere.

### 2.3 StandoffHeight

- `IPCB_ComponentBody.GetStandoffHeight()` → `LengthValue`.
- Today it is **not** used as a universal seating height, but it *is* used in the Top Z translation:
  `topSurface + |standoff|`, and Bottom uses `bottomSurface − standoff`.
- `|standoff|` is a deliberate normalisation in `TopStandoffMm`: a negative source value means the model origin is below the body, not that the body may enter the board.
- `OverallHeight` is read and carried, but only used by the disabled Bottom path.

### 2.4 STEP asset selection

- `AltiumComponentModelReader` iterates `IPCB_ComponentBody`, reads representation/source, and exports each body with `IPCB_ComponentBody.SaveModelToFile` first and `IPCB_Model.ExportToStep` as fallback.
- Basic/Native representations are replicated to Generic (`I_ReplicateToGeneric`) and exported converted.
- The exported STEP is the placed body; the package stores a content hash in the asset name (`<sha256>.step`).
- `SolidWorksPlacementRequestBuilder` maps `body.AssetPath` to `SolidWorksStepAsset` from the import plan and passes `AssetOriginLocalMm = Vector3Mm.Zero`.

### 2.5 Model position relative to the PCB (current formula)

Top, with the exported model origin treated as the model-local zero:

```
p_board = T(px + ox, py + oy, boardTop + |standoff|)
        · T(0, 0, dz)
        · Rz(rz_n) · Ry(ry) · Rx(rx)
        · T(-ax, -ay, -az)
        · p_local
```

- `px, py` = component position (board-local), `ox, oy` = rotated model origin offset.
- `ax, ay, az` = asset origin; currently always zero, because the exported body is already in the component frame.
- Because `Rz(rot) · (ox, oy) = origin − position`, the effective X/Y translation is the **model origin in board coordinates**, not a designator offset.
- The effective Z of a local point is
  `Z = boardTop + |standoff| + dz + (R · p_local).z`.

Then `transform = T(px,py,0) · Rz(componentRotation) · T(-px,-py,0) · base`, i.e. X/Y rotation about the component position.

Bottom (disabled): `BottomTransformContract` with a schema-2.0 calibration record, `RotX(180)` and `bottomSurface − standoff`. It is a separate, calibration-driven path, not the same contract as Top.

### 2.6 Why the seven components show 0.0254 mm

For the seven BRIDGE-000148 components the effective model bottom in the board frame is

```
bodyBottom = boardTop + standoff + dz + localMin
gap        = bodyBottom − boardTop = standoff + dz + localMin = 0.0254 mm
```

| Designator | standoff | dz | localMin | gap |
|---|---:|---:|---:|---:|
| L1 | 0.0127 | 0.2126996 | −0.2 | 0.0254 |
| U1/U4/U6/U10 | 0.0127 | 0.5626989 | −0.55 | 0.025399 |
| UA1/UA2 | 0.0127 | 1.10769908 | −1.095 | 0.025399 |

Conclusion: the current Z is **standoff + dz + local geometry**, not a seating-plane solve. The gap is real Altium-defined geometry, not an extraction error. The new builder must therefore reproduce it as a declared physical gap, not silently remove it.

### 2.7 Top / Bottom

- Top: projection must be `Top`.
- Bottom: projection must be `Bottom`, bottom placement is disabled unless `enableBottomPlacement` and a matching schema-2.0 calibration exist, and the model state must be zero.
- Bottom orientation is currently `RotX(180)` inside `BottomTransformContract`, which the BRIDGE-000147/148 evidence says is **not** the general Altium flip. This is part of why Bottom stays disabled.

### 2.8 Persistence and identity

- `BridgeAssemblyState.Entities` stores `ComponentId`, `BodyOrdinal`, `Designator`, `OccurrenceName`, `NativePartFileName`, `AppliedTransform`.
- `BridgeAssemblyState.Identities` stores `SolidWorksComponentId` (`IComponent2.GetID()`), `BridgeOccurrenceId`, `BridgeComponentId`, `BodyOrdinal`, `PartFileName`.
- Reopen verification resolves via `IAssemblyDoc.GetComponentByID(int)`.
- `ReplaceReference` is not a migration mechanism (BRIDGE-000142/143 result).
- Bridge-owned files vs open user documents are not yet separated in ownership tracking (`SW-SYNC-CLEANUP-STATUS`, BRIDGE-000146).

## 3. Keep / adapt / replace

| Area | Decision | Reason |
|---|---|---|
| S1 Altium snapshot | **Keep** | Coordinates, rotation, side, pads, outline are correct and already validated. |
| S2 body/model extraction | **Adapt** | Keep export and hashing; also expose per-body local geometry/faces and a reproducible asset↔model binding. |
| S3 representation plan | **Adapt** | Keep body list; add `geometryAvailability` as an independent axis from seating status. |
| S4 placement request | **Replace** | It currently encodes `|standoff|` as the Z source and blocks on missing calibration. It becomes a thin adapter to extractor + new builder. |
| S5 Top transform | **Replace** | Z must be solved from the seating plane plus declared gap, not from `standoff`. |
| S5 Bottom transform | **Replace (future)** | The `RotX(180)` + calibration path is not evidence of the actual Altium flip; Stage D only. |
| S6 STEP import | **Keep** | AP214 import, geometry cache and verification already work. Add face data only if needed. |
| S7 assembly insertion | **Keep** | `AddComponents3` with transforms is confirmed (S-022). |
| S8 persistence | **Keep / adapt** | Keep entities and GetID identities; add seating provenance and gap fields. |
| S9 reopen / verify | **Keep** | Save/Reopen and Repeat Sync NoOp remain the acceptance gate. |
| Footprint calibration catalog | **Retire for Top, keep for Bottom research** | A per-footprint calibration is exactly the Designator/Footprint-specific rule the new contract forbids. |
| `StandoffHeight` as Z | **Remove** | Retained only as gap provenance in a proven contract. |

## 4. What the current pipeline cannot express

1. A seating plane that is not the bbox bottom.
2. A physical gap that must be preserved instead of zeroed.
3. Multiple seating surfaces that are not collapsed to one plane.
4. Multi-body / multi-model components with a shared seating solution.
5. Geometryless occurrences as first-class entities.
6. Top and Bottom through one math contract.
7. A fail-closed decision before any SOLIDWORKS mutation.

These gaps are what the migration addresses, without changing the current implementation in BRIDGE-000149.
