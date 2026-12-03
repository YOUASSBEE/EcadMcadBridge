---
id: BRIDGE-000117
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-03T12:35:00+03:00
updated: 2026-12-03T12:35:00+03:00
base: source
branch: agent/BRIDGE-000117-step-compatibility
commit: 6be8416
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/80
related: [BRIDGE-000116, BRIDGE-000115, BRIDGE-000114, BRIDGE-000113]
---

# BRIDGE-000117 — STEP compatibility and SOLIDWORKS import recovery

## 1. Итог

**Status: `partial`.**

Диагностика завершена для всех 30 STEP assets:

- **22 SolidCompatible** — solid bodies, успешный individual import + Save/Reopen.
- **5 Unsupported (STEP assembly)** — валидные solid bodies, но STEP содержит
  `NEXT_ASSEMBLY_USAGE_OCCURRENCE`; `LoadFile4` возвращает SLDASM с 2–11
  компонентами. Текущий per-part workflow их не представляет; возможен
  subassembly/flattened export без изменения геометрии.
- **3 Empty** — C3, C4, C5: 2614 байт, 26 entities, один `CARTESIAN_POINT`,
  без faces/shells/solids. C3/C5 импортируются как пустые parts; C4
  `LoadFile4` возвращает `null`.

Runtime: **29/30 imported**, 1 failed (C4 empty). RPC failure BRIDGE-000116
**не воспроизведён** при индивидуальных импортах; он сужен до
session/sequence/mass-import условия, а не конкретного asset. Полный
130-occurrence mass import в этой задаче не повторялся.

Full assembly sync, 130 occurrences и production Bottom не выполнялись.
Исходная PCB SHA не изменилась.

## 2. STEP inventory

Deliverables:

- `.agent/calibrations/BRIDGE-000117/step-inventory.json`
- `.agent/calibrations/BRIDGE-000117/step-classification.json`

All 30 assets contain:

- STEP SHA-256, file size, STEP entity count;
- `MANIFOLD_SOLID_BREP`, `BREP_WITH_VOIDS`,
  `SHELL_BASED_SURFACE_MODEL`, `OPEN_SHELL`, `CLOSED_SHELL`,
  `ADVANCED_FACE`, `EDGE_CURVE`, `VERTEX_POINT`,
  `GEOMETRIC_CURVE_SET`, `TRIMMED_CURVE`, `FACETED_BREP`;
- geometric body count, bbox validity, Cartesian point count;
- ComponentId and Designator mapping.

Classification counts:

| Status | Count |
|---|---:|
| SolidCompatible | 22 |
| SurfaceCompatible | 0 |
| CurveOnly | 0 |
| Empty | 3 |
| Invalid | 0 |
| Unsupported | 5 |

## 3. Eight problem assets

### 3.1. Empty assets — C3, C4, C5

All three are 2614-byte, 26-entity STEP placeholders:

- `MANIFOLD_SOLID_BREP=0`, `SHELL_BASED_SURFACE_MODEL=0`,
  `ADVANCED_FACE=0`, `EDGE_CURVE=0`, `VERTEX_POINT=0`;
- one `CARTESIAN_POINT` and one `AXIS2_PLACEMENT_3D`;
- no geometry to place.

Runtime:

- C3, C5 → loaded as empty part (0 solid/0 surface bodies), Save/Reopen true.
- C4 → `LoadFile4` returns `null`; not a schema error, an empty export.

Disposition: no fake solid. Re-export from the controlled Altium working copy
or keep explicitly without geometry; currently `Empty` blocker.

### 3.2. STEP assembly assets — T1, T2, L2, J1, J2

These are **not empty** and not invalid solids:

| Designator | SHA (short) | Solid BREP | Assembly usages | Assembly components |
|---|---|---:|---:|---:|
| T1 | `fc7665a8…` | 6 | 10 | 11 |
| T2 | `ec1ca084…` | 1 | 2 | 3 |
| L2 | `42e0aaa9…` | 1 | 2 | 3 |
| J1 | `bb4e2d7d…` | 1 | 1 | 2 |
| J2 | `cde4338b…` | 1 | 1 | 2 |

Runtime: `LoadFile4` returns a **SLDASM**; Save/Reopen true; component counts
match. They are `Unsupported` only for the current **per-part** workflow.

Allowed representation options:

1. use the existing STEP as a Bridge-owned SLDASM subassembly;
2. export a controlled flattened part from Altium;
3. leave blocked if neither is accepted.

No solid body is fabricated and no geometry is modified.

## 4. Runtime import results

Evidence: `.agent/calibrations/BRIDGE-000117/runtime-import-results.json`.

- 30 individual imports; 29 imported, 1 failed (C4 empty).
- 22 SolidCompatible assets: all imported, Save/Reopen true, solid bodies
  present.
- 5 Unsupported assembly assets: imported as SLDASM, Save/Reopen true.
- C3/C5: empty part imported, Save/Reopen true, 0 bodies.
- C4: `LoadFile4` returned null; classified Empty, not RPC.
- No RPC fault occurred during this individual sequence.
- The import harness stopped only on C4's ordinary null result; it did not
  retry after an RPC failure (there was none).

## 5. RPC isolation

Evidence: `.agent/calibrations/BRIDGE-000117/rpc-isolation.json`.

Previous BRIDGE-000116 failure:

- `RPC_E_SERVERFAULT (0x80010105)` at `ISldWorks.LoadFile4` during a mass
  exact-STEP import;
- session memory was ~7 GB;
- COM calls were stopped immediately, process was not terminated.

Current probe:

- `SolidWorksConnection.TryConnect` succeeded; revision `34.3.2`.
- 30 individual imports completed with **0 RPC faults**; memory rose from
  ~73 MB to ~342 MB.
- The control solid asset and all eight problem assets imported individually
  without RPC failure.

Conclusion: the RPC fault is **not asset-specific**. It is narrowed to a
session-state/sequence or prior mass-import/memory condition. The full
130-occurrence mass-import path remains unretried and is a documented limitation.

No process was terminated, no second Altium instance was started, no user
document was closed, and no COM call was retried after an RPC failure.

## 6. DbLib provenance

Evidence: `.agent/calibrations/BRIDGE-000117/dblib-provenance.json`.

The DbLib resolves to SQLite `D:\Git\gortpowerlib\gortpower.sqlite`. The three
footprints were resolved from table rows by `Footprint Ref`/`Footprint Path`:

| Footprint | DbLib table | PcbLib path | PcbLib SHA-256 |
|---|---|---|---|
| `SMD_L13.5-W12.6-H6.2` | Fixed Inductors | `footprints\Fixed Inductors\SMD_L13.5-W12.6-H6.2.PcbLib` | `453cae16c01b2dd98de93d9286e92e853260f01bce082338c5eab70aa85fb883` |
| `DFN-8_3x3` | Single FETs, MOSFETs | `footprints\DFN\DFN-8_3x3.PcbLib` | `36e0759a1e0ccf707b990374b78b6bfdd04e00c7f8c2fae59d75ddc986f36bd0` |
| `CAP 1210_3225 - 2.5MM` | Ceramic Capacitors | `footprints\Capacitor - MLCC\CAP 1210_3225 - 2.5MM.PCBLIB` | `5a975bb8cbceb1590925648da2fc44e8e789220f9754e088bd6a939aed7c32a5` |

Component record-level mapping:

- 5 complete: L1 (`MDA1365-470M`, row 21), Q1/Q2 (`LWN3016AD3`, row 18),
  Q3 (`TPM1503PD8L`, row 17), Q4 (`ZH012T2G-L`, row 19).
- 2 incomplete: C1/C2 have `Comment="=VALUE"`, not an MPN; the PcbLib identity
  is proven at footprint level, but the exact DbLib row key remains
  `ProvenanceIncomplete`.

Proposal: `.agent/calibrations/BRIDGE-000117/package-provenance-proposal.json`
adds a `footprint-provenance` capability and `provenance/footprints.json`
with component ID, footprint ref/hash, PcbLib path/SHA, DB table/key, STEP SHA
and calibration ID. A component with an incomplete record key is explicitly
not production-placeable.

## 7. Production / runtime scope

- No full assembly sync, no 130 occurrences, no user assembly modified.
- Global Bottom placement: **disabled**.
- D-024 acceptance state unchanged.
- Original PCB and working copy SHA unchanged:
  `0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`.
- No CAD/STEP/DLL binaries added to Git.

## 8. Tests and build

- `dotnet build EcadMcadBridge.sln -c Release`: 0 warnings / 0 errors.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core 273/273,
  - Altium 321/321,
  - SOLIDWORKS 439/439,
  - total **1033/1033**.

## 9. Remaining blockers / next steps

1. Re-export the three empty CASE-A assets (C3/C4/C5) from the controlled
   Altium working copy, or explicitly accept no geometry for them.
2. Decide the representation for the five STEP assemblies (T1, T2, L2, J1, J2):
   subassembly or controlled flattened export.
3. Complete component-level DbLib record mapping for C1/C2, or accept
   `ProvenanceIncomplete` for those two.
4. Retry the 130-component controlled assembly only after the above; the
   individual import path is stable.
5. Obtain Save/Reopen GetID and repeat Sync NoOp, then a separate activation
   decision.

## 10. Commit SHA and PR

- Implementation/report commit: `6be8416`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/80 (base `source`).
- Стек: PR #80 стоит поверх BRIDGE-000116 (#79) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 11. History

1. Parsed all 30 STEP assets and classified entity structure.
2. Identified 3 empty placeholder assets and 5 assembly-structured solids.
3. Verified 22 solid assets and 5 assembly assets individually in SOLIDWORKS;
   C3/C5 empty parts save/reopen; C4 load null.
4. Did not reproduce RPC failure during individual imports; narrowed to
   session/mass-import condition.
5. Resolved 3 DbLib PcbLib paths/SHAs; 5 component rows complete, 2 incomplete.
6. Proposed package-level footprint provenance contract.
7. Full build/test 1033/1033; original PCB unchanged.
