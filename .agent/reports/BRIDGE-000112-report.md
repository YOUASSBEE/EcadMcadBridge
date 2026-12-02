---
id: BRIDGE-000112
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-03T02:25:00+03:00
updated: 2026-12-03T02:25:00+03:00
base: source
branch: agent/BRIDGE-000112-bottom-calibration
commit: ea10a82
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/75
related: [BRIDGE-000111, BRIDGE-000110, BRIDGE-000023, BRIDGE-000024]
---

# BRIDGE-000112 — Bottom-side placement calibration (research evidence)

## 1. Итог

**Overall status: `partial` — 3/4 footprint types validated, 1/4 blocked.**
Production Bottom placement остаётся **disabled**; `SW-PLC-006`/`SW-PLC-007`,
D-024 acceptance state, `BuildBottom` и `SolidWorksPlacementRequestBuilder` не
изменялись.

Использован двухсторонний пакет BRIDGE-000111:
`%LOCALAPPDATA%\EcadMcadBridge\Packages\ce9bf18d-c9ad-46a8-9a22-2f024623fdf6`.

- Package source SHA-256:
  `0b3d67b6144aa7d766c850daa797287319ca17aab8345be4557bd0d8807d167f`.
- 130 компонентов: 112 Top / 18 Bottom; 27 footprint; 130 тел; 30 уникальных
  3D-ассетов + board STEP.
- Исходный `Dev_board.PcbDoc` и рабочая копия не изменены:
  `0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`.

Результаты:

| Footprint | Bottom rep. | Top ref. | Status | Record |
|---|---|---|---|---|
| `CAP 0402_1005` | C34 | C25 | **validated** | `CAP-0402_1005.json` |
| `RES 0402_1005` | R43 | R25 | **validated** | `RES-0402_1005.json` |
| `SOD323` | D9 | D8 | **validated** | `SOD323.json` |
| `WDFN-8(2x2)` | U11 | — | **blocked** | — |

`WDFN-8(2x2)` заблокирован, потому что на `Dev_board.PcbDoc` нет Top-компонента
того же footprint/asset: `d_top` и `e` измерить нечем. Дополнительно его
нормализованный model state `Rz=90°` — compound state, запрещённый D-024.
Offsets не выдумывались.

## 2. Изменённые файлы

- `src/EcadMcadBridge.Core/Placement/FootprintCalibrationRecord.cs` — research
  record schema 1.1.0, canonical JSON, validator, stale/duplicate checks.
- `tests/EcadMcadBridge.Core.Tests/FootprintCalibrationTests.cs` — 12 tests,
  including validation of the three committed records.
- `.agent/calibrations/BRIDGE-000112/CAP-0402_1005.json` — proposed record.
- `.agent/calibrations/BRIDGE-000112/RES-0402_1005.json` — proposed record.
- `.agent/calibrations/BRIDGE-000112/SOD323.json` — proposed record.
- `.agent/calibrations/BRIDGE-000112/evidence.json` — runtime fixture evidence,
  boxes, save/reopen, residuals, WDFN blocked reason.
- `.agent/calibrations/BRIDGE-000112/component-geometry.json` — exact Altium
  placement/model-state/origin values used to derive the records.
- `.agent/DECISIONS.md` — proposed/accepted research decision D-041.
- `.agent/ARCHITECTURE.md`, `.agent/DEVELOPMENT_RULES.md` — research-only note
  for D-041; production contract unchanged.

Никакие production-файлы placement, catalog 1.2.0, API ledger или package writer
не менялись. Бинарные `.SLDASM`/`.SLDPRT`/STEP в Git не добавлялись (D-016).

## 3. Calibration reports per footprint

Общие значения:

- Board: 70 × 50 mm, thickness `1.61400236 mm`; board-local origin
  `(25.4, 25.4)`, `TopSurfaceZ=+0.80700118`, `BottomSurfaceZ=-0.80700118`.
- Все выбранные тела: `representation=generic`, `sourceOrigin=embedded`,
  `assetAcquisition=sdk-export`, `assetFormat=step-ap214`,
  `modelStateSource=placed-body-effective`, `modelRotationDegRaw=0`.
- `d_top` и `d_bottom_local` вычислены по D-024:
  `Rz(-θ) · (ModelOrigin.XY − Component.XY)`;
  `d_bottom_board=(d_bottom_local.X, −d_bottom_local.Y)`; `e=d_bottom_board−d_top`.
- Воспроизводимая Bottom-трансформация для validated records (board-local,
  mm, `AssetOriginLocal=0`, `Standoff=0`, `dz=0`):

```text
M_base = T(P_board + d_bottom_board, BottomSurfaceZ)
         · Rx(180) · Rz(rz_norm) · Ry(ry) · Rx(rx)
M      = T(P_board + e) · Rz(theta) · T(-P_board - e) · M_base
```

  где `theta` — ComponentRotationDeg, `rx=90°`, `ry=0`, `rz_norm=0` для
  CAP/RES/SOD; `e≈0`. То есть фактическая ориентация — `Rx(270°)` относительно
  модели; это и есть проверенная side-dependent часть, а не простой mirror.
  Для WDFN `rz_norm=90°`, поэтому формула даёт compound state и запись не
  принимается.

### 3.1. `CAP 0402_1005` — validated

- Footprint identity: `pcblib-package-specific-hash` `64C491D3`;
  library `CAP 0402_1005.PCBLIB`,
  SHA-256 `76832a0cf3744b02f1b33948f5200bf0101bed361c8145caa2ce4bb4cff45f82`.
- Bottom representative: `C34`, ComponentId `altium:component:IEHSNVJO`,
  SourceUniqueId `\CMIFTJDY\OPCEDOAV`, side `bottom`, rotation `-180°`,
  position `(81.95000120, 66.37499298) mm`.
- Model origin: `(81.94991738, 66.37507172)`; STEP asset
  `199291787bc3b21a3a9e34b0806302ed25d38b6e980f0c3c822e74d0986a8fb6.step`.
- `d_top=(0.00008382, 0.00007874)`, `d_bottom_local=(0.00008382, -0.00007874)`,
  `d_bottom_board=(0.00008382, 0.00007874)`, `e≈(-2.7e-20, 4.0e-15) mm` → 0.
- Top reference: `C25`, ComponentId `altium:component:IKPQYLNG`, rotation
  `-180°`, position `(62.40000036, 58.64999954) mm`.
- Model state: raw `Rx=90°, Ry=0°, Rz=180°, Dz=0`; normalized `Rz=0°`.
- Fixture: bottom box `X 56.0499..57.0499`, `Y 40.7129..41.2369`,
  `Z -1.3310..-0.8070`; top box `Z +0.8070..+1.3310`; save/reopen true;
  transform residual `0`, reopen box delta `0`; no board intersection.
- Proposed record ID:
  `c848f92920cda30136ca637fb7bcc29b15a73e87ca517fa9008235ee6984990b`.

### 3.2. `RES 0402_1005` — validated

- Footprint identity: `pcblib-package-specific-hash` `34B7E33D`;
  library `RES 0402_1005.PCBLIB`,
  SHA-256 `212e5dffb8b7c0910e6b7a62f21abee4ded4bfbfe990be73ae95b41f1da2205e`.
- Bottom representative: `R43`, ComponentId `altium:component:TKEBPVOU`,
  SourceUniqueId `\CMIFTJDY\WBPDDSWC`, side `bottom`, rotation `0°`,
  position `(76.69999392, 66.34999176) mm`.
- Model origin: `(76.69991264, 66.10004052)`; STEP asset
  `24ddb5a4f16f3d1fcae169d667b9b3f8f4f04c1863f0b8b46252ac61de678aa4.step`.
- `d_top=(-0.00008128, +0.24995124)`,
  `d_bottom_local=(-0.00008128, -0.24995124)`,
  `d_bottom_board=(-0.00008128, +0.24995124)`, `e≈(6e-15, 0) mm` → 0.
- Top reference: `R25`, ComponentId `altium:component:YPIMABWM`, rotation `0°`,
  position `(39.40000248, 43.64999906) mm`.
- Model state: raw `Rx=90°, Ry=0°, Rz=0° (360°), Dz=0`; normalized `Rz=0°`.
- Fixture: bottom box `X 50.7999..51.7999`, `Y 41.1999..41.6999`,
  `Z -1.1570..-0.8070`; top box `Z +0.8070..+1.1570`; save/reopen true;
  residual `0`, box delta `0`; no board intersection.
- Proposed record ID:
  `0b27aeead8e92c9ceed1ff63cc5e5d04814125a08cb96f4043e5bcbb51d9352d`.

### 3.3. `SOD323` — validated

- Footprint identity: `pcblib-package-specific-hash` `355ABB39`;
  library `SOD323.PcbLib`,
  SHA-256 `717fcd9e18522912c0d0040109e4df48774da5955e2a4e13e1793cb719e19456`.
- Bottom representative: `D9`, ComponentId `altium:component:DFSPFOXI`,
  SourceUniqueId `\CMIFTJDY\ZGYNBWCZ`, side `bottom`, rotation `-180°`,
  position `(70.77577666, 65.27129186) mm`.
- Model origin equals component position; STEP asset
  `18d2685da9eea4b94f79cd178316adf52a0055aba84b4f85a0b34822bbfbf545.step`.
- `d_top=(0,0)`, `d_bottom_local=(0,0)`, `d_bottom_board=(0,0)`, `e=(0,0)`.
- Top reference: `D8`, ComponentId `altium:component:SOKNTAMC`, rotation
  `-180°`, position `(53.80000162, 49.15076530) mm`.
- Model state: raw `Rx=90°, Ry=0°, Rz=180°, Dz=0`; normalized `Rz=0°`.
- Fixture: bottom box `X 44.1258..46.6258`, `Y 39.2463..40.4963`,
  `Z -1.9070..-0.8070`; top box `Z +0.8070..+1.9070`; save/reopen true;
  residual `0`, box delta `0`; no board intersection.
- Proposed record ID:
  `218ab8b4422b5affdad6936e003665e9d5fe41f5cd945ee3cc3266ca7c538ff5`.

### 3.4. `WDFN-8(2x2)` — blocked

- Footprint identity: `pcblib-package-specific-hash` `EC0F42F6`;
  library `WDFN-8(2x2).PcbLib`,
  SHA-256 `dbc5edb00d4cf2f8bb6a2c287e007d54cdb2c88371e189cc5f01d313f42346cd`.
- Bottom representatives: `U11` / `U12`, ComponentIds
  `altium:component:CNUPMQBS` / `altium:component:GJNGADML`, rotation `-90°`,
  positions `(79.17650916, 65.64999062)` / `(79.19999400, 68.14999070) mm`.
- Model origin equals component position; STEP asset
  `d2dd72623456370941675ec7b1ddfbb90be72e0aee1f148a6f12c54dfc06c4bb.step`.
- Model state: raw `Rx=0°, Ry=0°, Rz=180°, Dz=0`; with `-90°` component
  rotation the normalized `Rz=90°` — compound state.
- Top reference: **absent** on this board; `d_top`/`e` cannot be measured
  without inventing a value.
- Status: `blocked`; no record is emitted. A future board with a Top WDFN of
  the same asset or an independently proven Top-reference fixture is required.

## 4. D-024 records and schema extension

D-024 1.0.0 requires a library-level `footprintSourceUniqueId`, a stable
`bodyUniqueId` and zero model state. The confirmed AD26 API for these libraries
does not expose those IDs; the actual state includes a fixed `Rx=90°`.

**Proposed extension (D-041, research only):**

- Record `schemaVersion="1.1.0"`, canonical JSON in fixed field order.
- Added fields:
  `footprintIdentityKind`, `bodyIdentityKind`,
  `modelStateRxDeg`, `modelStateRyDeg`, `modelStateRzDeg`, `modelStateDzMm`,
  `normalizedModelStateRzDeg`.
- `footprintSourceUniqueId` = `PackageSpecificHash` from the placed component;
  `libraryDocumentSha256` = SHA-256 of the exact `.PcbLib`.
- `bodyUniqueId` = `stepAssetSha256` with `bodyIdentityKind=step-asset-sha256`.
- `calibrationId` = SHA-256 of the canonical 1.1.0 JSON without the ID.
- Validator requires exact key, library/STEP SHA, consistent IU/mm pairs,
  `bottomBoard=(local.X,-local.Y)`, `Generic`, `Embedded`, `SdkExport`,
  `step-ap214`, `PlacedBodyEffective`, `normalizedRz=0`, provenance and
  `residualMm ≤ 0.001`. Duplicate keys and stale SHA are rejected.
- Catalog 1.2.0 is **not** implemented; the production writer stays at 1.1.0.
  Records live under `.agent/calibrations/BRIDGE-000112/` and are not read by
  the production placement builder.

**Production status remains disabled.** The current `BuildBottom` still rejects
the fixed `Rx=90°` state; `SW-PLC-006/007` still block Bottom in SOLIDWORKS.
The records are evidence for a future activation task, not authorization.

## 5. Runtime fixtures

Для каждого footprint создавалась изолированная сборка в
`%TEMP%\bridge-112-fixtures-<guid>\` (не в Git, D-016):

1. Board STEP из пакета импортирован как `board.SLDASM`; размещён так, чтобы
   top surface была `+T/2`, bottom `-T/2`. Harness закрывал только временные
   fixture-документы предыдущих прогонов; production assembly не открывался.
2. Точный component STEP импортирован в отдельный `SLDPRT` с уникальным именем.
3. В сборку добавлены Bottom occurrence (кандидатный transform) и, где есть,
   Top occurrence (Top transform).
4. Проверены bounding boxes, отсутствие пересечения с board, transform readback.
5. Сборка сохранена, закрыта, открыта заново; box/transform проверены повторно.

Evidence (`evidence.json`) показывает для трёх validated footprint:

- `Saved=true`, `Reopened=true`;
- `TransformResidualMm=0`, `ReopenBoxDeltaMm=0`;
- bottom box `MaxZ = -0.80700118` (ровно bottom surface), top box
  `MinZ = +0.80700118`;
- `BottomNoIntersection=true`, `TopNoIntersection=true`.

`WDFN-8(2x2)` fixture не создавался: без Top reference нельзя вычислить `e`;
это зафиксировано как `blocked`, а не заменено нулём.

## 6. Проверки

- `dotnet build EcadMcadBridge.sln -c Release`: **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core **253/253** (includes 12 new calibration tests),
  - Altium **321/321**,
  - SOLIDWORKS **436/436** (including Bottom `SW-PLC-006/007` tests).
  - Total **1010/1010**.
- Runtime CAD: Altium Designer 26.12.2.9; SOLIDWORKS 2026 SP3.2 /
  interop 34.3.2.3; isolated assemblies under `%TEMP%`; no production assembly
  was used or modified.
- Original PCB SHA-256 unchanged; working copy identical.

## 7. Неподтверждённые вопросы и риски

1. **Нет независимой landmark-проверки полного STEP.** Fixtures проверяют
   bounding box, bottom/top plane и отсутствие пересечения, но D-024 §5 требует
   независимую landmark-проверку `e` по полному STEP. Поэтому production
   activation не обоснована.
2. **Фиксированный `Rx=90°`.** Все три validated footprint имеют raw `Rx=90°`;
   текущий `BuildBottom` отклоняет это как compound state. Записи 1.1.0
   фиксируют фактическое состояние, но production-код по-прежнему fail-closed.
3. **Идентичность.** `PackageSpecificHash` и STEP SHA — подтверждённые
   read-only значения, но это не SDK library/body unique IDs. D-041 разрешает
   их только для research records.
4. **WDFN блокирован** отсутствием Top reference и compound `Rz=90°`.
   Нельзя получить 4/4 без дополнительного Top-представителя или отдельного
   CAD-подтверждения.
5. **Catalog 1.2.0 не реализован.** Записи не встраиваются в Exchange Package;
   это отдельная задача с production acceptance.
6. **Legacy 1.0.0.** Текущий research-валидатор принимает только 1.1.0 и не
   делает downgrade; 1.0.0-записи в этом PR отсутствуют.

## 8. Commit SHA и PR

- Implementation/report commit: `ea10a82`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/75 (base `source`).
- Стек: PR #75 стоит поверх BRIDGE-000111 (#74) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 9. История изменений

1. Проверен пакет BRIDGE-000111; подтверждены 130/112/18, manifest, source SHA.
2. Собраны точные Altium `SourceFootprintLibrary`, `PackageSpecificHash`,
   `GetOrigin` и `GetState` для представителей.
3. Выполнены изолированные SOLIDWORKS fixtures: CAP/RES/SOD validated,
   WDFN blocked.
4. Реализованы record 1.1.0, canonical JSON, validator и 12 тестов.
5. Сгенерированы три proposed records и evidence JSON.
6. Полный build/test: 0 warnings, 1010/1010.
