---
id: BRIDGE-000116
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-03T12:10:00+03:00
updated: 2026-12-03T12:10:00+03:00
base: source
branch: agent/BRIDGE-000116-dev-board-assembly-acceptance
commit: 03054a7
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/79
related: [BRIDGE-000115, BRIDGE-000114, BRIDGE-000113, BRIDGE-000112, BRIDGE-000024]
---

# BRIDGE-000116 — Dev_board full assembly readiness

## 1. Итог

**Status: `blocked`.**

Preflight завершён: пакет актуален, 130/130 компонентов дают
валидные placement requests, height inventory классифицирован для всех 130,
18/18 Bottom components eligible по schema 2.0.

Controlled full assembly **не завершена**:

- SOLIDWORKS потерял RPC при импорте exact STEP assets
  (`RPC_E_SERVERFAULT`, `ISldWorks.LoadFile4`). По требованию задачи все
  COM-вызовы немедленно остановлены; процесс не завершался, пользовательские
  документы не закрывались.
- 8 компонентов имеют STEP assets без solid body bbox; `AddComponent4`
  возвращает `null` (T1, T2, C3, C4, C5, L2, J1, J2).
- 7 компонентов (3 footprint) имеют `SourceFootprintLibrary` в DbLib, а не
  `.PcbLib`, поэтому полная PcbLib SHA-цепочка для них не доказана.

Поэтому Save/Reopen, persistent GetID verification и repeat Sync NoOp для
полной сборки **не получены**. Неполная сборка не маскируется статусом Passed.

Исходный PCB SHA-256 не изменился:
`0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`.

## 2. Package provenance

Package: `ce9bf18d-c9ad-46a8-9a22-2f024623fdf6`.

- Source SHA-256: `0b3d67b6…d167f`.
- 130 ComponentId, 130 body mappings, 30 уникальных STEP assets + board STEP.
- Full builder preflight: **130 requests**, `planValid=true`, `errors=0`.
- Provenance sidecar: `.agent/calibrations/BRIDGE-000116/package-provenance.json`.
  - 123/130 components имеют PcbLib SHA.
  - 7/130 (`SMD_L13.5-W12.6-H6.2`, `DFN-8_3x3`, `CAP 1210_3225 - 2.5MM`)
    имеют DbLib source path; PcbLib SHA недоступен.
- Runtime builder matches `footprint + STEP SHA-256 + bodyOrdinal` and validates
  model rotation/body-centre height against the package. It does **not** yet
  verify a package-level PcbLib SHA, because the Exchange Package manifest does
  not carry that field. This remains an activation blocker; the sidecar is
  evidence, not a package-manifest field.

## 3. Height inventory — all 130 components

Evidence: `.agent/calibrations/BRIDGE-000116/height-inventory.json`.

Classification:

| Status | Count |
|---|---:|
| `Qualified` | 41 |
| `QualifiedWithDocumentedDerivation` | 89 |
| `Blocked` (height/standoff) | 0 |

Observed:

- 33 components have absent/zero Altium `Height`.
- 55 components have Altium height vs Altium model height difference >0.01 mm.
- 8 components have STEP assets without a solid body bbox; height is derivable
  from Altium model metadata, but placement is blocked (separate geometry
  blocker).
- 89 derivations use Altium `IPCB_ComponentBody.OverallHeight` + standoff, not
  STEP bounding-box height. The source and reason are stored per component.
- U11/U12: Altium height `0`, model overall height `0.9200007 mm`, standoff `0`;
  classified `QualifiedWithDocumentedDerivation`. Bottom body-centre Z is
  `-0.80700118 - 0.46000035 = -1.26700153 mm`. Schema 2.0 preflight accepts both.
- Each of the 130 rows contains ComponentId, designator, side, footprint, STEP
  SHA, Altium height, model overall height, standoff, STEP bbox (or null),
  body-centre local, board surface Z, calculated placement Z, sources, status
  and blocking reason.

## 4. Stable geometry landmarks

Evidence: `.agent/calibrations/BRIDGE-000116/stable-landmark-capability.json`.

- The supported SOLIDWORKS/Altium APIs expose body bounds and vertex coordinates,
  but **no stable named STEP vertex/feature identity**.
- Vertex ordering is not used as identity; no undocumented API or reflection was
  introduced.
- Fallback remains the eight extremal body-box corners from BRIDGE-000115:
  non-collinear, independent of calibration offsets, max residual `< 0.0000052 mm`,
  Save/Reopen verified.

## 5. Controlled full assembly attempt

Evidence: `.agent/calibrations/BRIDGE-000116/full-assembly-attempt.json`.

Attempted:

1. Read exact package and schema 2.0 catalog.
2. Build import plan and 130 placement requests.
3. Import exact board and component STEP assets into a private `%TEMP%` tree.
4. Create a new Bridge-owned assembly and add 130 occurrences with explicit
   transforms.

Stopped at step 3:

```text
System.Runtime.InteropServices.COMException (0x80010105 RPC_E_SERVERFAULT)
at ISldWorks.LoadFile4
```

Actions taken:

- All COM calls stopped immediately.
- SOLIDWORKS process was not terminated.
- No second Altium instance was started.
- No user document was closed.
- No assembly was saved; no Save/Reopen or repeat Sync result exists.

Separately, the import/solid-body probe shows 8 assets without a solid body box
and `AddComponent4` returns null for them. These are independent blockers even
if the RPC issue is retried.

## 6. 18 Bottom components

The BRIDGE-000115 production-builder preflight remains valid:

- Bottom components: **18**
- Requests: **18**
- `planValid=true`, `errors=0`
- Groups: CAP 4, RES 11, SOD323 1, WDFN 2
- Designators: `C34,C35,C36,C37,R43,R44,R45,R46,R47,R48,R49,R50,R51,R52,R53,D9,U11,U12`
- Each is individually listed in
  `.agent/calibrations/BRIDGE-000115/inventory-preflight.json` with ComponentId,
  footprint, STEP SHA, PcbLib SHA, model state, calibration ID, transform,
  height/standoff and blocking reason (empty).

These 18 are eligible for the test-only Bottom override; the full assembly is
blocked before they are inserted.

## 7. Top regression

The existing Top path is unchanged. BRIDGE-000115 Top regression evidence:

- C25, R25, D8: max residual `3.8e-6`, `1.28e-6`, `5.12e-6 mm`;
- Save/Reopen true; Top clearance true.

All Top placement tests pass. This task did not change Top placement code.

## 8. Production policy

- Global production Bottom placement: **disabled**.
- `enableBottomPlacement` default: **false**.
- `SW-PLC-006/007` default fail-closed path: **unchanged**.
- D-024 global acceptance state: **unchanged**.
- Test-only override was used only for preflight; no production assembly was
  modified and no activation occurred.
- Recommendation: `.agent/calibrations/BRIDGE-000116/activation-recommendation.json`
  — **not recommended / blocked**.

## 9. Build and tests

- `dotnet build EcadMcadBridge.sln -c Release`: **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core **273/273**,
  - Altium **321/321**,
  - SOLIDWORKS **439/439**,
  - total **1033/1033**.
- Original PCB and working copy SHA identical.
- No CAD/STEP/DLL binaries added to Git.

## 10. Open blockers and next steps

1. Retry the controlled assembly after SOLIDWORKS is stable; do not terminate
   the process or close user documents.
2. Resolve the 8 non-solid STEP assets (T1, T2, C3, C4, C5, L2, J1, J2):
   determine whether they are surface bodies, need a different import path, or
   must be explicitly excluded.
3. Obtain PcbLib identity for the 3 DbLib-sourced footprints, or document an
   approved alternative provenance source.
4. Add package-level PcbLib SHA to the Exchange Package manifest (or formally
   accept the sidecar/catalog chain).
5. Complete Save/Reopen GetID verification and repeat Sync NoOp for the full
   assembly.
6. Only then prepare a separate production activation decision. Do not activate
   automatically.

## 11. Commit SHA and PR

- Implementation/report commit: `03054a7`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/79 (base `source`).
- Стек: PR #79 стоит поверх BRIDGE-000115 (#78) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 12. History

1. Confirmed package and 130/130 builder preflight.
2. Built 130-component height inventory: 41 qualified, 89 documented derivation,
   0 height-blocked.
3. Created PcbLib provenance sidecar: 123/130 complete, 7 partial.
4. Documented stable-landmark limitation and fallback.
5. Attempted full assembly; stopped on SOLIDWORKS RPC server fault.
6. Recorded 8 no-solid-body blockers and 3 DbLib provenance gaps.
7. Full test suite 1033/1033; production policy left disabled.
