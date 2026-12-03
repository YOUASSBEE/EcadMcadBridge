# BRIDGE-000149 — Universal Seating Migration Plan

Status: plan. No production change in this task.
Branch: `agent/BRIDGE-000149-universal-seating-migration-plan`, base `source`, no merge.

Companion documents:

- `pipeline-analysis.md` — what exists today and what changes.
- `architecture.md` — target components and boundaries.
- `coordinate-transform-contract.md` — frames, units, transforms, verification.
- `extractor-contract.json` — `ComponentSeatingExtractor`.
- `placement-contract.json` — `UniversalSeatingPlacementTransformBuilder`, gap and fail-closed rules.
- `regression-matrix.json` — the 130-component regression matrix.
- `risk-register.md` — risks and rollback.
- `dependency-map.json` — dependency map and keep/adapt/replace.
- `change-inventory.json` — files/classes to touch per stage.
- `pr-sequence.json` — future PR sequence.
- `open-questions.json` — SDK/runtime questions that gate Stage D.

## 1. Scope

Implement, over several future PRs, a single placement contract that reproduces the actual Altium 3D placement in SOLIDWORKS for all 130 components, including Bottom, THT, multi-surface, multi-body, physical-gap, geometry-unavailable and Geometryless cases.

BRIDGE-000149 itself only produces the plan and the contracts. It does not change `PlacementTransformBuilder`, the production formula, the representation plan, `operator-placement-final.json`, the Assembly, the sidecar, the PcbDoc, or activate Bottom/Repeat Sync.

## 2. Target in one picture

```
Altium PCB ──► snapshot ──► model metadata + exact STEP (hash-bound)
                                │
                                ▼
                   ComponentSeatingExtractor
                                │ ComponentSeatingGeometry
                                ▼
             UniversalSeatingPlacementTransformBuilder
                                │ PlacementSolution (board-local, mm)
                                ▼
                   Shadow comparison (legacy vs universal)
                                │
                     ┌──────────┴──────────┐
                     ▼                     ▼
              Preview (same decision)  Sync (same decision)
                     │
                     ▼
          AddComponents3 → sidecar → Save/Reopen → Repeat Sync NoOp
```

The **same decision function** feeds Preview and Sync. There is no second placement path.

## 3. Migration stages

### Stage A — Shadow extraction (no Assembly change)

**Goal:** the new extractor computes seating geometry for real components while the legacy pipeline stays authoritative.

- Add `ComponentSeatingExtractor` behind an internal API; no wiring into Sync.
- Produce `ComponentSeatingGeometry` for all 130 components from the current package and geometry cache.
- Emit a shadow report: status, surfaces, gap, provenance, residual, diagnostics.
- Acceptance: 130/130 have an explicit status; no crash on Geometryless/Basic models.

**Assembly impact:** none. **Sidecar impact:** none.

### Stage B — Shadow validation (no Assembly change)

**Goal:** prove the universal transform reproduces the confirmed placement before activating it.

- Add `UniversalSeatingPlacementTransformBuilder` + `Br149ShadowComparison`.
- Compute the universal transform for all 130 and compare against:
  - BRIDGE-000146 operator-confirmed transforms;
  - BRIDGE-000147/000148 seating contract;
  - BRIDGE-000146 regression fixtures.
- Classify each difference: exact, gap-explained, within category tolerance, mismatch.
- Acceptance:
  - P1–P5/T1/J1/J2: ≤ 1e-9 mm.
  - Seven gap components: gap 0.0254 mm preserved, provenance recorded.
  - L2/T2: seating 0 residual, geometry available.
  - C3/C4/C5: Geometryless, identity preserved.
  - All 130 classified; zero unexplained mismatches.
- Produce a validation report with a per-group residual distribution.

**Assembly impact:** none. **Sidecar impact:** none.

### Stage C — Controlled activation, Top only

**Goal:** make the universal builder authoritative for Top components, behind an explicit activation flag.

- Default: legacy. Explicit operator enablement switches Top to universal.
- Preview shows `placementSource`, `seatingStatus`, `geometryAvailability`, `gapMm`, diagnostics.
- Sync uses the same decision function; any fail-closed component stops only itself.
- Activation gates:
  1. Stage B validation report accepted.
  2. Dev board: Preview → apply on a copy → Save/Reopen → 130/130 entities, 131/131 identities.
  3. Repeat Sync is NoOp.
  4. No change to P1–P5/T1/J1/J2 or the seven gaps.
- A per-component fallback to legacy is **not** allowed after a fail-closed decision; the component is blocked instead.

**Bottom remains disabled.**

### Stage D — Bottom activation (future, separate decision)

**Goal:** enable Bottom through the same contract.

Prerequisite: `open-questions.json` OQ-01/OQ-02/OQ-03 resolved with an SDK/runtime proof of the actual Altium bottom transform. Production Bottom needs an explicit ADR and operator approval (D-021/D-024).

- Same builder, bottom surface, actual side transform.
- Validate THT lead-to-pad for bottom connectors.
- No simplified mirror.

**Not started in BRIDGE-000149.**

### Stage E — Legacy removal

**Goal:** remove the old placement calculations.

Preconditions:

- Top and (if approved) Bottom use the universal builder in production.
- The dev board survives Save/Reopen and Repeat Sync NoOp.
- The shadow oracle still matches the confirmed fixtures.
- Legacy code is no longer reachable by any Preview/Sync path.

Only then delete `PlacementTransformBuilder` Z logic, `BottomTransformContract`, the footprint calibration catalog use for Top, and the `StandoffHeight` Z path.

## 4. Future PR sequence

| PR | Title | Contents | Production effect |
|---|---|---|---|
| 1 | `BRIDGE-000150: seating extractor core` | `ComponentSeatingExtractor`, contracts, unit tests | none (not wired) |
| 2 | `BRIDGE-000151: universal placement builder` | `UniversalSeatingPlacementTransformBuilder`, `Br149ShadowComparison`, unit tests | none |
| 3 | `BRIDGE-000152: shadow validation on 130` | runtime shadow report, fixtures, residual classification | none |
| 4 | `BRIDGE-000153: geometry availability and Geometryless integration` | representation fields, D-043 wiring, diagnostics | none until flag |
| 5 | `BRIDGE-000154: Top activation behind flag` | Preview/Sync switch, activation gate, rollback test | Top only, opt-in |
| 6 | `BRIDGE-000155: Bottom contract research` | SDK/runtime proof of bottom transform | none |
| 7 | `BRIDGE-000156: Bottom activation` | separate ADR + approval | Bottom, opt-in |
| 8 | `BRIDGE-000157: legacy removal` | remove old path, docs | cleanup |

Every PR is independent, based on `source`, and keeps PR #107/#108/#109 untouched.

## 5. Regression strategy

The full matrix is `regression-matrix.json`. Groups:

| Group | Count | Expected |
|---|---:|---|
| P1–P5 | 5 | Z 0.75700118, 2 seating faces, residual 0 |
| T1 | 1 | Z −0.59299882, 1 face, residual 0, THT ≤ 0.021 mm |
| J1/J2 | 2 | Z 0.80800194 |
| L2/T2 | 2 | seating 0, geometry available, exact STEP |
| `ConfirmedPhysicalGap` | 7 | gap 0.0254 mm, provenance, no compensation |
| Multiple seating surfaces | 116 | all primary surfaces at the plane, residual ≤ 1e-5 mm |
| Bottom | 18 | same contract, production disabled, category tolerance |
| Geometryless | 3 | identity preserved, no body |

Cross-cutting checks on all 130:

- seating extraction and local/global transforms;
- contact surfaces and physical gap;
- X/Y/Z and orientation;
- THT lead-to-pad;
- geometry availability;
- identity and no synthetic geometry;
- no unjustified transform corrections;
- 130 entities / 131 identities after Save/Reopen;
- Repeat Sync NoOp.

Tolerances are per category, derived from source precision (see `regression-matrix.json`), not a single arbitrary number.

## 6. Ownership and persistence

- Keep the persistent Bridge cache and geometry cache.
- Keep `IComponent2.GetID()` ↔ `IAssemblyDoc.GetComponentByID(int)`; no identity schema break.
- **Do not use `ReplaceReference`** (BRIDGE-000142/143).
- If a reference must change, create a new Assembly and add components through the confirmed `AddComponents3` pipeline.
- `SW-SYNC-CLEANUP-STATUS` (BRIDGE-000146) remains open: Bridge-owned CAD files and open user documents need separate ownership tracking. Never close a user document automatically.
- Sidecar additions are backward compatible; old packages without seating fields read as `Unknown`.

## 7. Rollback strategy

1. **Stage A/B:** nothing to roll back; the new code is not wired.
2. **Stage C:** the activation flag returns Top to legacy in one setting change; the shadow report is retained as evidence.
3. **Assembly:** the confirmed BRIDGE-000146 Assembly + sidecar are hashed fixtures. Any activation run works on a copy; the original is never overwritten in place without a verified backup.
4. **PR rollback:** revert the activation PR only; contracts and tests remain.
5. **Data:** never delete old assets or backups; keep `operator-placement-final.json` and the representation plan immutable.

## 8. Entry and exit criteria

**Entry (this task):** preflight hashes verified, PR #107/#108/#109 open, counts 130/112/18/127/3.

**Exit for BRIDGE-000149:** the ten completion criteria in the task are met:
architecture, extractor contract, transform contract, Top/Bottom rules, 130 coverage, gap preservation, Geometryless/unavailable, fail-closed, regression matrix, unchanged production artifacts.

**Not claimed:** Stage D readiness. The actual Altium bottom transform and a few SDK details are open (see `open-questions.json`).
