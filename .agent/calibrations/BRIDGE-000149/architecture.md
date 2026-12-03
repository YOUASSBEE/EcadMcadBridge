# BRIDGE-000149 — Target Architecture (universal seating)

Status: planning. No production code or Assembly change in this task.

Related: `.agent/calibrations/BRIDGE-000147/contract.json`,
`.agent/calibrations/BRIDGE-000148/contract-148.json`,
`.agent/DECISIONS.md` (D-023, D-024, D-043, D-044).

## 1. Goal

One placement contract that reproduces the **actual Altium 3D placement** in SOLIDWORKS for every component:

- all 112 Top and all 18 Bottom;
- SMD and THT;
- one or many seating surfaces;
- multi-body and multi-model components;
- physical gaps;
- components without transferable CAD geometry;
- Geometryless occurrences.

The contract is geometric and universal. It must not become a set of Designator-, footprint- or side-specific rules.

## 2. Principle

> A component is placed so that the seating geometry of its **placed Altium 3D model** coincides with the PCB surface it contacts in Altium 3D, preserving any Altium-defined physical gap.

Corollaries:

1. The seating surface is a geometric property of the placed model.
2. The lowest point of a bounding box is not a seating surface.
3. `StandoffHeight` is provenance for a physical gap, never a universal Z.
4. X/Y and orientation come from Altium placement.
5. Z is solved from the seating plane and the declared gap.
6. Nothing is rounded to zero and nothing is compensated silently.

## 3. Components

### 3.1 `ComponentSeatingExtractor` (Core, new)

**Responsibility:** produce `ComponentSeatingGeometry` from a placed Altium model.

**Reads:** board snapshot, component placement, per-body metadata (`ModelState`, `StandoffHeight`, `OverallHeight`, `BodyProjection`, representation, source, asset hash), local model geometry (triangles/faces from the imported STEP), board surface reference, PCB revision, tolerance profile.

**Writes:** `ComponentSeatingGeometry` — local frame, one or more seating surfaces, contact class, board-frame positions, gap and provenance, confidence, residual, diagnostics.

**Forbidden:** bbox-min as seating; Designator-specific offsets; `StandoffHeight` as Z; guessing a missing surface.

### 3.2 `UniversalSeatingPlacementTransformBuilder` (Core, new)

**Responsibility:** solve the rigid board-local transform that maps the model frame onto the board frame so every seating surface lands on its contact plane, including the declared gap.

**Inputs:** `ComponentSeatingGeometry`, Altium placement (position, rotation, side, model origin), board frame, side transform, units, tolerance profile.

**Outputs:** `PlacementSolution` — one transform per body, aggregate status, per-surface residual, `gapPreservedMm`, orientation, provenance, diagnostics.

**Requirements:** one math contract for Top and Bottom; no `RotX(180)` heuristic; no arbitrary Z offsets; no local geometry edit; no double application of `Dz`/`StandoffHeight`; multiple surfaces validated, never collapsed into a synthetic plane that is not the real one.

### 3.3 `Br149ShadowComparison` (Core, new)

**Responsibility:** compare the legacy transform and the universal transform for the same component and classify the difference: exact, gap-explained, tolerance, or mismatch.

This is the safety net for Stages A and B and later becomes a permanent regression oracle.

### 3.4 `SolidWorksPlacementRequestBuilder` (SolidWorks, adapted shell)

Keeps designator selection, import-plan mapping and diagnostic codes, but stops making placement decisions. It calls the extractor and the universal builder, maps `PlacementSolution` to `SolidWorksPlacementRequest`, and passes transforms to `SolidWorksTransformConverter`.

### 3.5 Presentation and persistence (adapted)

- Preview shows `seatingStatus`, `geometryAvailability`, `gapMm`, source (`legacy` or `universal`) and the diagnostics for each component.
- Sidecar stores seating provenance and gap, in addition to the existing entity and identity data.
- Identity stays `IComponent2.GetID()` ↔ `GetComponentByID(int)`.

## 4. Two independent status axes

Seating and geometry are separate questions. A component can be physically seatable and still have no transferable body.

### 4.1 `seatingStatus`

| Value | Meaning |
|---|---|
| `Validated` | Exactly one seating surface at the contact plane. |
| `ValidatedWithMultipleSeatingSurfaces` | Two or more distinct surfaces at the same contact plane; no ambiguity. |
| `ConfirmedPhysicalGap` | Seating face confirmed at a declared, provenance-backed gap above the surface. |
| `OperatorConfirmed` | A human confirmed the seating plane for this exact component/revision/asset. |
| `Unknown` | No usable face or an unresolved ambiguity. Blocks automatic placement. |
| `Blocked` | A hard contract/API/identity failure. Blocks automatic placement. |
| `NotApplicable` | Geometryless occurrence with no seating surface. |

### 4.2 `geometryAvailability`

| Value | Meaning |
|---|---|
| `Available` | Exact Altium-exported body is in the package and bound to the model by hash. |
| `Geometryless` | No 3D body by ECAD policy (D-043). |
| `Unavailable` | Seating may be validated, but there is no transferable body. Placement metadata is kept without a CAD body. |

### 4.3 Decision matrix

| Seating | Geometry | Result |
|---|---|---|
| `Validated*` / `ConfirmedPhysicalGap` | `Available` | Place body with the universal transform. |
| `Validated*` / `OperatorConfirmed` | `Unavailable` | Keep placement metadata, no CAD body, do not block the assembly. |
| `Unknown` / `Blocked` | any | Fail closed for that component; no silent placement. |
| `NotApplicable` | `Geometryless` | Keep ECAD occurrence and identity, no body, no retry loop. |

## 5. Data flow

```
Altium PCB
  ├─ snapshot (position, rotation, side, pads, outline)
  └─ per-body model metadata + exact STEP export (hash-bound)
        │
        ▼
  ComponentSeatingExtractor
        │  ComponentSeatingGeometry
        ▼
  UniversalSeatingPlacementTransformBuilder
        │  PlacementSolution (board-local, mm)
        ▼
  SolidWorksTransformConverter (mm → m)
        │
        ▼
  AddComponents3 / in-place update
        │
        ▼
  Sidecar entities + GetID identities
        │
        ▼
  Save / Reopen / Repeat Sync NoOp verification
```

The Exchange Package remains the only cross-backend contract. Core still has no CAD SDK reference; Altium and SOLIDWORKS still do not reference each other.

## 6. Failure policy

The architecture is **fail closed per component, not per assembly**:

1. Extractor produces a status and diagnostics before any SOLIDWORKS mutation.
2. `Unknown`, `Blocked` or a residual outside tolerance stops that component only.
3. Geometryless and geometry-unavailable components never block a valid assembly; they are recorded and shown.
4. A manual confirmation is scoped to one `componentId + pcbRevision + assetSha256` and never becomes a global rule.
5. Preview and Sync use the same decision function. There is no "preview says ok, sync does something else".

## 7. Top and Bottom

One contract, different inputs:

- **Top:** surface = top, normal = −Z, side transform = Altium top placement.
- **Bottom:** surface = bottom, normal = +Z, side transform = the **actual** Altium flip read from the placed body, not a sign mirror and not `RotX(180)` assumed.

Bottom production activation is out of scope (D-021/D-024, BRIDGE-000149 section 8). The architecture only requires that the same builder can consume a verified bottom transform once research provides it.

## 8. What the architecture explicitly rejects

- Designator- or footprint-specific placement tables.
- `StandoffHeight` as the universal height.
- Bounding-box bottom as the seating surface.
- Forcing a non-zero physical gap to zero.
- Synthetic geometry for Geometryless components.
- `ReplaceReference` as a migration mechanism.
- Closing or replacing user documents automatically.
- Silent fallback to a legacy transform after a fail-closed decision.

## 9. Extension points

| Extension | Where |
|---|---|
| Face/triangle source | `Importing/TriangleMesh.cs`, `GeometryCache` |
| New representation (Native/External) | `AltiumModelClassification`, `ComponentModels` |
| New side (Bottom) | side transform provider in the universal builder |
| New diagnostic | `SeatingDiagnosticCode` |
| New persistence field | `BridgeAssemblyState` with backward-compatible schema |
| New manual confirmation | scoped `OperatorConfirmed` record |

## 10. Non-goals for BRIDGE-000149

No production placement change, no activation, no Assembly or sidecar change, no representation-plan change, no Bottom activation, no Repeat Sync, no legacy removal.
