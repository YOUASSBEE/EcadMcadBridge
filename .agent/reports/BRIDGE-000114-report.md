---
id: BRIDGE-000114
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-03T10:55:00+03:00
updated: 2026-12-03T10:55:00+03:00
base: source
branch: agent/BRIDGE-000114-bottom-contract-correction
commit: 043ed2a
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/77
related: [BRIDGE-000113, BRIDGE-000112, BRIDGE-000024]
---

# BRIDGE-000114 — Bottom transform contract correction

## 1. Итог

**Task status: `passed` for the contract/research scope.** Production Bottom
placement is **not** activated; the new schema is a proposal for review.

Главные результаты:

- Причина 0.5 mm displacement RES найдена и воспроизведена: D-024
  `bottomBoard=(local.X, -local.Y)` двойной раз применяет side reversal к
  model-origin offset, а STEP body centre не равен model origin.
- Определён явный frame-based контракт, который использует **body centre**, а не
  только model origin. Он проверен runtime на CAP, RES, SOD323 и WDFN:
  максимальный landmark residual **< 0.000005 mm**.
- `Rx=90°` и `Rz=90°` представлены канонической 3×3 rotation matrix; Euler
  значения остаются provenance. `IsZeroState` не является геометрической
  необходимостью; это текущая fail-closed policy. Production `BuildBottom`
  не менялся.
- Предложена backward-compatible schema **2.0.0**; существующие 1.1.0 records
  не мигрируются и не перезаписываются.
- WDFN теперь **feasible** по новому контракту без Top reference: library body
  centre + exact STEP body centre + PcbLib/STEP SHA дают достаточную
  provenance. Это research-only; текущая D-024 всё ещё блокирует WDFN.
- `SW-PLC-006/007`, `BuildBottom`, D-024 global acceptance state и Top placement
  не менялись.

Исходный PCB SHA-256 не изменился:
`0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`.

## 2. Изменённые файлы

- `src/EcadMcadBridge.Core/Placement/BottomTransformContract.cs` — каноническая
  model rotation, frame contract, body-centre transform (research-only).
- `tests/EcadMcadBridge.Core.Tests/BottomTransformContractTests.cs` — 8 tests:
  Top/Bottom, footprint rotation, model rotation, round-trip, Euler order,
  canonical equivalence, invalid matrix.
- `.agent/calibrations/BRIDGE-000114/contract-validation.json` — runtime
  validation of the new contract for all four footprints.
- `.agent/calibrations/BRIDGE-000114/res-root-cause.json` — exact RES numbers.
- `.agent/calibrations/BRIDGE-000114/schema-2.0.0-proposal.json` — frame
  contract, field list, four proposed research records, backward compatibility.
- `.agent/reports/BRIDGE-000114-report.md` — this report.

Existing BRIDGE-000112/000113 records and evidence remain unchanged.

## 3. RES 0402_1005: root cause of the 0.5 mm displacement

Use R43, exact values from `component-geometry.json` and `res-root-cause.json`.

- Component placement (board-local): `P=(51.29999392, 40.94999176) mm`.
- Altium model origin (board-local): `(51.29983264, 40.70004052) mm`.
- Model-origin delta: `(-0.00008128, -0.24995124) mm`.
- `d_top=(-0.00008128, +0.24995124)`.
- `d_bottom_local=(-0.00008128, -0.24995124)`.
- D-024 `d_bottom_board=(-0.00008128, +0.24995124)`.
- `e=d_bottom_board-d_top=(0, -0.49990248)`.

The STEP body centre is not the model origin:

- RES STEP body centre in model frame: `c=(0, 0.175, 0.25) mm`.
- After the Bottom side/state rotation the body centre is `+0.25 mm` in board Y.
- The record places the model origin at `P + 0.24995124`; the body centre then
  lands at `P + 0.5 mm`.
- Altium body-box centre is `P`; the record actual body box is
  `Y 41.199943..41.699943`, i.e. **+0.49990348 mm** from the expected
  `Y 40.700040..41.200040`.

Root cause: the Bottom local offset already contains the side reversal measured
by Altium. D-024 flips it again, while the STEP body centre offset is not
subtracted. CAP/SOD have near-zero body-centre offsets, so the same error was
hidden.

The existing `RES-0402_1005.json` 1.1.0 record is **not qualified**. It is not
overwritten; the correction is new evidence.

## 4. Transformation mathematics

### 4.1. Frames

| Frame | Definition |
|---|---|
| `B` | Board-local: Outer-contour minimum XY origin; Z+ is the top-side normal; top `+T/2`, bottom `-T/2` |
| `F` | Footprint placement: origin at Altium component placement; Z+ outward on the component side; footprint rotation is `Rz(theta)` |
| `M` | STEP model: exact AP214 asset coordinates |
| `C` | Body-centre reference: `c` in `M`, `b` in `F` |
| `S` | SOLIDWORKS assembly: `B` with a documented board placement; no implicit rotation |

### 4.2. Transform

```text
M_place = T(P, surfaceZ) · Rside · T(b) · Rmodel · T(-c)
M       = T(P) · Rz(theta) · T(-P) · M_place
```

- `P` — footprint origin in `B`.
- `surfaceZ` — `+T/2` for Top, `-T/2` for Bottom.
- `Rside` — identity for Top; `Rx(180)` for Bottom.
- `b` — authoritative library body centre in `F`; `b.z = standoff + height/2`.
- `c` — exact STEP body centre in `M`.
- `Rmodel` — canonical model state rotation (3×3, det +1), mapping `M` to `F`.
- `theta` — footprint rotation; applied **after** the body is placed, about `P`.

The right-to-left order is: model point → body centre → model state → body-centre
offset → side orientation → footprint origin/surface → footprint rotation about
the footprint origin. There is no implicit Euler order and no Y sign flip.

Top and Bottom differ only by `Rside` and `surfaceZ`. The footprint rotation is
independent of the side. The model origin is provenance only; placement uses the
body centre, so an origin at a model edge cannot create a displacement.

### 4.3. Rotation representation

- Canonical: row-major 3×3 orthonormal matrix, determinant `+1`.
- Euler provenance: `sourceEulerDeg` and explicit order `Rz*Ry*Rx`.
- Equality: matrix components at `1e-9`; `Rz 360` equals `Rz 0`.
- `calibrationId` uses the canonical matrix, so equivalent Euler histories
  produce the same identity.
- Unit tests cover `Rx=90`, `Rz=90`, combined order, full-turn identity,
  invalid determinant and inverse round-trip.

### 4.4. Runtime verification of the contract

Fresh SOLIDWORKS fixtures used the exact package assets and independent Altium
body boxes, not the old calibration offsets:

| Footprint | Rep. | Rotation | Max landmark residual | Save/Reopen | No intersection |
|---|---|---:|---:|---|---|
| CAP 0402_1005 | C34 | -180° | **0.0000042429 mm** | true/true | true |
| RES 0402_1005 | R43 | 0° | **0.0000015704 mm** | true/true | true |
| SOD323 | D9 | -180° | **0.0000003429 mm** | true/true | true |
| WDFN-8(2x2) | U11 | -90° | **0.0000009248 mm** | true/true | true |

All are below the D-024 landmark tolerance `0.001 mm`.

The RES alternative was independently verified for R43 (0°), R44 (90°) and R53
(180°): max residuals `0.0000015704`, `0.0000011716`, `0.0000011716 mm`.

## 5. Model orientation: Rx=90°, Rz=90°, combined states

- `lib_set_3d_body` reports `[90,0,0]` for CAP/RES/SOD and `[0,0,90]` for WDFN.
  These are genuine library orientations.
- The body-centre contract represents them without special-casing: `Rmodel` is
  a full matrix; `Rx=90` and `Rz=90` are ordinary rotations.
- `PlacementTransformBuilder.BuildBottom` still rejects non-zero normalized
  state via `IsZeroState`. That is a **fail-closed policy/contract assumption**,
  not a geometric limitation; the fixtures prove the geometry is representable.
- BRIDGE-000114 does **not** remove `IsZeroState` and does **not** change
  `BuildBottom`. Removing it requires the schema/contract review and a separate
  production activation task.

## 6. WDFN-8(2x2) feasibility

BRIDGE-000113 established:

- No Top occurrence of WDFN in any available package.
- The matching-name library has non-STEP bodies and no exact STEP SHA.
- Library `lib_set_3d_body`: centre `(0,0)`, height `0.920001 mm`,
  rotation `[0,0,90]`.

Under the body-centre contract, WDFN is feasible **without a Top reference**:

- `Rmodel=Rz(90)` is a canonical matrix.
- `c=(0,0,0.46)`, `b=(0,0,0.4600005)`; the body centre is placed at the
  footprint origin, then rotated about `P`.
- Runtime contract validation: max residual `0.0000009248 mm`, save/reopen
  `0.00000056 mm`, no intersection.

Remaining evidence requirements before any production qualification:

1. A reviewed/approved schema 2.0.0 and an explicit D-024 amendment for non-zero
   model rotation.
2. Named-vertex/feature landmarks on the exact STEP, not only extremal body-box
   corners.
3. A production acceptance task with Top regression and Bottom fail-closed
   regression.
4. Confirmation that the library body-centre read is an accepted authoritative
   provenance source for production (not just research).
5. A decision on whether a Top reference remains optional or required for
   asymmetric footprints.

WDFN is **research-only/feasible** in this task; current production remains
blocked.

## 7. Schema 2.0.0 proposal

`schema-2.0.0-proposal.json` defines:

- Exact PcbLib identity, STEP SHA, body identity.
- Canonical `modelRotation` 3×3 + `sourceEulerDeg`/`eulerOrder`.
- `bodyCenterModelMm` (`c`), `bodyCenterLocalMm` (`b`).
- `footprintOriginBoardMm` (`P`), `modelOriginBoardMm` provenance.
- `bottomTransform` / `topTransform` 4×4 matrices.
- PCB surface/thickness.
- Landmark evidence and Save/Reopen.
- Provenance and `relationship` (`preserves`, `corrects`, `supersedes`, new
  research).
- `calibrationId` canonical JSON algorithm.

Backward compatibility:

- Existing 1.1.0 records remain in place and readable by their original reader.
- No silent migration or reinterpretation.
- RES correction is a new 2.0.0 research proposal with an explicit `corrects`
  relationship; CAP/SOD records are `preserve` examples; WDFN is a new research
  record.
- Production writer/builders do not read 2.0.0 in this task.

## 8. Production safety

Unchanged:

- `SW-PLC-006` and `SW-PLC-007`.
- `PlacementTransformBuilder.BuildBottom` and its `IsZeroState` gate.
- `SolidWorksPlacementRequestBuilder`.
- D-024 global acceptance state.
- Top placement behavior.
- Existing 1.1.0 records.

No production assembly was used or modified. No experimental transform was
applied to a production assembly. Original PCB SHA unchanged.

## 9. Tests and checks

- `dotnet build EcadMcadBridge.sln -c Release`: **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core **266/266** (8 new contract tests),
  - Altium **321/321**,
  - SOLIDWORKS **436/436**,
  - total **1023/1023**.
- Runtime fixtures: isolated under `%TEMP%`; exact package assets; save/reopen.
- Original PCB and working copy SHA identical.

## 10. Unresolved questions / risks

1. Schema 2.0.0 is a proposal; it is not implemented in the production reader
   or writer. A review/acceptance decision is required.
2. `IsZeroState` remains in `BuildBottom`. The contract proves the geometry is
   representable, but removing the guard is a production decision.
3. WDFN has no Top reference; the new contract removes the mathematical need,
   but production provenance acceptance for library body-centre data is still
   required.
4. Landmark evidence uses extremal body-box corners; a future production task
   should add named STEP vertices/features.
5. The existing RES 1.1.0 record must not be used; the 2.0.0 proposal corrects
   it but has not been accepted for production.

## 11. Commit SHA and PR

- Implementation/report commit: `043ed2a`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/77 (base `source`).
- Стек: PR #77 стоит поверх BRIDGE-000113 (#76) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 12. History

1. Reproduced the RES 0.5 mm displacement and traced it to origin/body-centre
   conflation plus the double side reversal.
2. Implemented `ModelRotation` and the body-centre transform contract.
3. Added 8 math/geometry unit tests.
4. Ran contract fixtures on CAP/RES/SOD/WDFN; all residuals < 0.000005 mm.
5. Verified R43/R44/R53 rotations.
6. Proposed schema 2.0.0 and recorded the RES correction/WDFN feasibility.
7. Full suite 1023/1023; production unchanged.
