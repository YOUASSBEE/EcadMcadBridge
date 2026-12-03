# BRIDGE-000151 — Universal placement builder contract

Status: implemented in `src/EcadMcadBridge.Core/Placement/UniversalSeatingPlacementTransformBuilder.cs`.
Production placement is unchanged.

## 1. Responsibility

The builder converts:

- an extractor result (`ComponentSeatingExtractionResult`),
- the actual placed model transform from Altium,
- the board surface reference,
- the side and revision,

into a rigid board-local placement transform, with residuals and diagnostics.

It **does not** re-detect seating surfaces. The extractor is the only authority for seating.
It **does not** change the production pipeline, the representation plan, the Assembly or the sidecar.

## 2. Input

`UniversalPlacementRequest`:

| Field | Meaning |
|---|---|
| `Extraction` | `ComponentSeatingExtractionResult` for the same component. |
| `PcbRevision` | Must match the extraction. |
| `ComponentId`, `Designator` | Must match the extraction. |
| `Side` | Must match the extracted seating side. |
| `BoardSurface` | Explicit top/bottom Z and thickness. |
| `PlacedModelTransform` | Actual Altium placed model transform, local → board. |
| `AssetOriginLocalMm` | Model origin in local coordinates; zero for the current export. |
| `AssetSha256` | Optional expected asset; must match the extraction. |
| `BottomTransformConfirmed` | Default `false`. Only an independently proven Bottom transform may set it to `true`. |
| `ReferenceTransform` | Optional existing production transform for residual reporting. |
| `Tolerances` | Translation, orientation, seating and gap tolerances. |

## 3. Output

`UniversalPlacementSolution`:

- `Status`: `Validated`, `OperatorConfirmationRequired`, `Unknown`, `Blocked`, `Geometryless`.
- `Transform`: 4×4 board-local matrix, or null.
- `SeatingResidualMm`: maximum residual over all seating surfaces.
- `XResidualMm`, `YResidualMm`, `ZResidualMm`: differences against `ReferenceTransform`.
- `OrientationResidual`: maximum 3×3 basis difference against `ReferenceTransform`.
- `GapMm`, `GapResidualMm`, `GapPreserved`.
- `Provenance`, `SurfaceResiduals`, `Diagnostics`.

## 4. Math

Top:

```
t_z = surfaceTop + gap − (R · p_seat).z
```

Bottom:

```
t_z = surfaceBottom − gap − (R · p_seat).z
```

Composition:

```
T_solved = T(t_x, t_y, t_z) · R · T(−assetOrigin)
```

- `R` is the pure rotation part of `PlacedModelTransform`.
- `t_x, t_y = placedTranslation + R · assetOrigin`; for the current zero asset origin this is the
  placed translation.
- `p_seat` is the **primary** extractor surface: smallest `DistanceToSurfaceMm`.
- `gap` is the extractor's declared gap. It is never re-derived from `StandoffHeight`.
- `Dz` is already inside the extractor's seating geometry; it is not applied again.

## 5. Surface verification

The primary surface defines `t_z`. Every surface is then checked:

```
expectedZ(surface) = surfaceZ ± surface.DistanceToSurfaceMm
actualZ(surface)   = (T_solved · p_surface).z
seating residual   = max |actualZ − expectedZ|
```

Support surfaces at a different height are **not** collapsed onto the primary plane; each is
checked at its measured distance. This is why a multi-pad component can be `Validated` with
non-zero support distances.

## 6. Gap preservation

```
measuredGap = surfaceZ_sign · (T_solved · p_primary).z − surfaceZ
gapResidual = |measuredGap − declaredGap|
gapPreserved = gapResidual <= GapToleranceMm
```

A non-zero gap is expected for the seven BRIDGE-000148 components. It is not rounded or
compensated.

## 7. Status rules

| Condition | Status |
|---|---|
| Extraction `Geometryless` / `NotApplicable` | `Geometryless` |
| Extraction `Blocked` | `Blocked` |
| Extraction `Unknown` | `Unknown` |
| No seating surface | `Unknown` (`UNI-002`) |
| Invalid placed transform | `Blocked` (`SEAT-004`) |
| Identity/asset/revision mismatch | `Blocked` (`SEAT-008`/`SEAT-007`) |
| Side mismatch | `Blocked` (`SEAT-014`) |
| Invalid board | `Blocked` (`SEAT-003`) |
| Bottom and `BottomTransformConfirmed == false` | `OperatorConfirmationRequired` (`UNI-001`) |
| Residual above category tolerance | `Blocked` (`UNI-005`) |
| All residuals within tolerance | `Validated` |

`OperatorConfirmationRequired` is a fail-closed status: the transform is reported for shadow
evidence but must not be applied automatically.

## 8. Tolerances

`UniversalPlacementToleranceProfile` defaults:

| Setting | Default | Rationale |
|---|---:|---|
| `TranslationToleranceMm` | 1e-6 | Reference transforms are exact doubles; 1 µm is a safe comparison bound. |
| `OrientationTolerance` | 1e-9 | Rotation is analytic; no measurement noise is expected. |
| `SeatingToleranceMm` | 1e-5 | STEP/face audit precision; BRIDGE-000149 seating residual bound. |
| `GapToleranceMm` | 1e-6 | Gap provenance is a sum of Altium doubles. |

The shadow harness uses `TranslationToleranceMm = 1e-5` because the BRIDGE-000147 face audit is
rounded; the control fixtures are separately tested at 1e-9.

## 9. Diagnostics

New builder codes:

| Code | Meaning |
|---|---|
| `UNI-001` | Bottom transform is not independently confirmed (OQ-01). |
| `UNI-002` | No seating surface is available. |
| `UNI-003` | The extractor did not produce a placeable result. |
| `UNI-004` | Identity/asset mismatch. |
| `UNI-005` | Residual exceeds the category tolerance. |

Reused codes: `SEAT-003`, `SEAT-004`, `SEAT-007`, `SEAT-008`, `SEAT-014`.

## 10. Non-goals

- No production activation.
- No Bottom activation.
- No `ReplaceReference`.
- No new Assembly.
- No change to the representation plan or `operator-placement-final.json`.
