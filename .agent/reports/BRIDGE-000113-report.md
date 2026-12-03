---
id: BRIDGE-000113
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-03T10:40:00+03:00
updated: 2026-12-03T10:40:00+03:00
base: source
branch: agent/BRIDGE-000113-bottom-calibration-validation
commit: 188acf9
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/76
related: [BRIDGE-000112, BRIDGE-000111, BRIDGE-000024]
---

# BRIDGE-000113 — Independent validation of Bottom calibration evidence

## 1. Итог

**Overall status: `partial` — 2 qualified, 2 blocked.**

| Footprint | BRIDGE-000112 record | Independent landmarks | Qualification |
|---|---|---|---|
| `CAP 0402_1005` | C34 record | max **0.0001584884 mm** | **qualified** |
| `RES 0402_1005` | R43 record | max **0.49990348 mm** — FAIL | **blocked** |
| `SOD323` | D9 record | max **0.0000003429 mm** | **qualified** |
| `WDFN-8(2x2)` | none | max **0.0000008531 mm** | **blocked** |

Главный результат: независимая проверка **не подтвердила RES-запись
BRIDGE-000112**. Её transform смещает тело R43 на **0.5 мм** в board-local Y
относительно Altium body box. CAP и SOD323 подтверждены. WDFN геометрически
воспроизводится независимо, но остаётся заблокированным из-за отсутствия
Top-reference с точной identity и нормализованного `Rz=90°`.

Production Bottom placement **не активирован**: `SW-PLC-006/007`,
`BuildBottom`, `SolidWorksPlacementRequestBuilder`, D-024 acceptance state и
Top placement не менялись.

Исходный `Dev_board.PcbDoc` не изменён:
`0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`.

## 2. Изменённые файлы

- `src/EcadMcadBridge.Core/Placement/CalibrationLandmarkValidator.cs` —
  независимый landmark gate (≥3 неколлинеарные точки, допуск D-024 `0.001 mm`,
  save/reopen).
- `tests/EcadMcadBridge.Core.Tests/CalibrationLandmarkTests.cs` — 5 tests
  (valid, residual, collinear, count, save/reopen).
- `.agent/calibrations/BRIDGE-000113/validation.json` — runtime results
  (record transform, independent transform, boxes, save/reopen).
- `.agent/calibrations/BRIDGE-000113/landmarks.json` — 8 landmark corners per
  run with per-landmark residuals and maxima.
- `.agent/calibrations/BRIDGE-000113/altium-body-boxes.json`,
  `altium-body-boxes-res.json` — independent Altium body boxes.
- `.agent/calibrations/BRIDGE-000113/library-bodies.json` — read-only
  `lib_set_3d_body` evidence (center, height, rotation).
- `.agent/calibrations/BRIDGE-000113/wdfn-investigation.json` — package/library
  search and WDFN blocker evidence.
- `.agent/calibrations/BRIDGE-000113/qualification.json` — per-record D-024
  qualification.
- `.agent/calibrations/BRIDGE-000113/corrections.json` — RES correction
  evidence (body-centre transform, R43/R44/R53, no production record).

Existing BRIDGE-000112 records were **not overwritten**.

## 3. Independent landmark method

Landmarks were derived without using the calibration offsets or
`IPCB_Model.GetOrigin()`:

1. Altium `obj_query` on `eComponentBodyObject` supplied the body
   `BoundsLeft/Bottom/Right/Top` and `OverallHeight` for each placed component.
   These are independent of the model-origin offsets in the records.
2. The eight extremal body-box corners were used as landmarks. At least three
   are non-collinear; the validator enforces this.
3. Expected board-local positions were formed from the Altium body box and the
   board surfaces (`Top=+T/2`, `Bottom=-T/2`), with `T=1.61400236 mm`.
4. A rotation part was built from the library/model state and component rotation.
   The independent translation was solved by matching the transformed STEP body
   centre to the Altium body-box centre — no record offset was used.
5. The record transform was applied in a fresh SOLIDWORKS assembly; actual body
   boxes were measured and compared with the independent expected corners.
6. Each fixture was saved, closed, reopened and measured again.

The library body evidence from `lib_set_3d_body` independently confirms the
model orientation: CAP/RES/SOD have `[90,0,0]`, WDFN has `[0,0,90]`.

## 4. Per-footprint results

### 4.1. CAP 0402_1005 — qualified

- Record: `CAP-0402_1005.json` (ID `c848f929…990b`), unchanged.
- Bottom C34: Altium body box
  `X 56.04991838..57.04991892`, `Y 40.71306818..41.23707272`,
  `Z -1.33100064..-0.80700118` mm; height 0.523999 mm.
- Record transform vs independent transform: translation difference
  `0.0001562154 mm`, rotation difference `0`.
- Landmark max residual: `0.0001584884 mm` (8 corners), reopen identical.
- Save/reopen: true/true; no PCB intersection.
- D-024 landmark tolerance `0.001 mm`: **pass**.

### 4.2. RES 0402_1005 — blocked

- Record: `RES-0402_1005.json` (ID `0b27aeea…352d`), unchanged but **not accepted**.
- Bottom R43 Altium body box:
  `Y 40.70004052..41.20003952` mm (centre 40.95004).
- Record transform actual box:
  `Y 41.199943..41.699943` mm (centre 41.44994).
- Landmark max residual: **`0.49990348 mm`** — fails the 0.001 mm D-024
  landmark gate.
- Root cause: applying the D-024 `bottomBoard=(bottomLocal.X, -bottomLocal.Y)`
  rule to this model. The independently solved body-centre transform (no Y flip)
  matches Altium within ~`0.0000012 mm` for R43, R44 and R53 across rotations
  `0°`, `90°`, `180°`, and survives save/reopen.
- The corrected transform is recorded as `corrected-candidate` in
  `validation.json`; it is **not** a production record. Representing it safely
  requires a documented D-024 schema/transform extension (footprint-specific
  Y-axis rule or body-centre offset).
- Existing record classification: **blocked / do not use**.

### 4.3. SOD323 — qualified

- Record: `SOD323.json` (ID `218ab8b4…8ff5`), unchanged.
- Bottom D9 Altium body box:
  `X 44.12577662..46.62577670`, `Y 39.24629184..40.49629188`,
  `Z -1.90700152..-0.80700118` mm.
- Record transform vs independent transform: translation difference
  `0.00000017 mm`, rotation difference `0`.
- Landmark max residual: `0.0000003429 mm`, reopen identical.
- Save/reopen: true/true; no PCB intersection.
- D-024 landmark tolerance `0.001 mm`: **pass**.

### 4.4. WDFN-8(2x2) — blocked

- No BRIDGE-000112 record.
- All package occurrences are Bottom U11/U12; **no Top occurrence** in the
  available packages.
- Matching-name library
  `MICROCHIP WDFN-8 2X2MM.PcbLib` has six **non-STEP** bodies and does not
  contain the exact STEP SHA `d2dd7262…c4bb`; name matching is insufficient.
- `lib_set_3d_body` on the actual library reports one STEP body:
  centre `(0,0)`, height `0.920001 mm`, rotation `[0,0,90]`.
- The independently solved transform reproduces the Altium body box with max
  residual `0.0000008531 mm`, save/reopen `0.00000056 mm`, no intersection.
- Remaining blockers: no Top reference for D-024 `d_top`/`e`, and normalized
  `Rz=90°` is a genuine library rotation that current D-024 cannot represent.
- Status: **blocked**; offsets were not invented.

## 5. Rx=90° compatibility analysis

`BuildBottom` rejects the records because `PlacementTransformBuilder.BuildBottom`
calls `IsZeroState` on the normalized model state and requires all of
`Rx/Ry/Rz/dz` to be within `1e-9`.

Findings:

- `Rx=90°` is a **valid library orientation**: `lib_set_3d_body` reports
  `[90,0,0]` for CAP/RES/SOD. It is not a package-read artifact.
- The current placement matrix can represent it: the fixture transform
  `Rx(180) * Rz(rz_norm) * Ry(ry) * Rx(rx)` reproduces the Altium body box for
  CAP/SOD within <0.000001 mm and for the corrected RES body-centre transform
  within ~0.0000012 mm.
- The rejection is therefore a **contract/policy constraint**, not a geometric
  impossibility. D-024 deliberately requires zero model state; the current
  `IsZeroState` guard is the fail-closed implementation of that rule.
- A future production extension would need to define the allowed fixed model
  orientation and prove it on all four footprints. BRIDGE-000113 does not
  implement that extension and does not change `BuildBottom`.
- `SW-PLC-006/007` remain in force; production Bottom remains fail-closed.

## 6. D-024 qualification

See `qualification.json` for the machine-readable assessment. Summary:

| Requirement | CAP | RES | SOD323 | WDFN |
|---|---|---|---|---|
| Exact geometry identity | pass | pass | pass | pass |
| PcbLib identity/provenance | pass | pass | pass | pass |
| STEP identity | pass | pass | pass | pass |
| Footprint/model origin | pass | **fail (0.5 mm)** | pass | independent only |
| Model-state orientation | pass | pass | pass | **Rz=90 blocked** |
| Bottom offset | pass | **fail** | pass | no record |
| Independent landmarks | pass 0.000158 | **fail 0.4999** | pass 3.4e-7 | 8.5e-7 |
| Runtime geometry | pass | **fail** | pass | pass |
| Save/Reopen | pass | pass (error persists) | pass | pass |
| Staleness/duplicates | pass | pass | pass | n/a |
| Classification | **qualified** | **blocked** | **qualified** | **blocked** |

These are record-level classifications. **Global D-024 acceptance state is
unchanged**; no Bottom production activation is claimed.

## 7. Проверки

- `dotnet build EcadMcadBridge.sln -c Release`: **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core **258/258** (5 new landmark tests),
  - Altium **321/321**,
  - SOLIDWORKS **436/436** (Bottom fail-closed tests included),
  - total **1015/1015**.
- Runtime: Altium 26.12.2.9; SOLIDWORKS 2026 SP3.2 / interop 34.3.2.3;
  isolated fixtures under `%TEMP%`; no production assembly used.
- Original PCB SHA-256 unchanged; working copy identical.
- Existing BRIDGE-000112 records and STEP/PcbLib assets unchanged.

## 8. Неподтверждённые вопросы и риски

1. **RES correction needs a contract extension.** The body-centre transform is
   geometrically validated for R43/R44/R53, but D-024's Y-flip rule cannot
   represent it. Do not promote the existing RES record.
2. **WDFN remains blocked.** Independent geometry is understood, but there is no
   Top reference with exact model identity and normalized `Rz=90°` is a genuine
   compound orientation. A schema/transform extension is required.
3. **Rx=90° is policy-blocked, not geometry-blocked.** A future activation task
   must decide the allowed fixed orientation and add tests/fixtures; this task
   does not change production code.
4. **Landmark source is the Altium body bounding box**, not named STEP vertices.
   It is independent of the calibration offsets and uses eight non-collinear
   corners, but a future production qualification may add named vertex/feature
   landmarks and a full-step landmark check.
5. **RES record remains in the repository for history.** Any consumer must
   consult `qualification.json`; it is not qualified.

## 9. Commit SHA и PR

- Implementation/report commit: `188acf9`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/76 (base `source`).
- Стек: PR #76 стоит поверх BRIDGE-000112 (#75) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 10. История изменений

1. Собран независимый Altium body-box набор для CAP/RES/SOD/WDFN.
2. Прочитаны library body center/height/rotation через `lib_set_3d_body`.
3. Выполнены независимые SOLIDWORKS fixtures: CAP/SOD прошли; RES выявил
   ошибку 0.5 мм; WDFN геометрически прошёл, но остался blocked.
4. Проверены corrected body-centre transforms для R43/R44/R53.
5. Добавлен landmark validator и 5 тестов; полный suite 1015/1015.
6. Сформированы `validation.json`, `landmarks.json`, `wdfn-investigation.json`,
   `qualification.json`.
