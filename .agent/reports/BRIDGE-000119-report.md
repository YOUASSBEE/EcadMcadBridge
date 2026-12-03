---
id: BRIDGE-000119
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-03T13:10:00+03:00
updated: 2026-12-03T13:10:00+03:00
base: source
branch: agent/BRIDGE-000119-full-dev-board-assembly
commit: b6eff13
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/82
related: [BRIDGE-000118, BRIDGE-000117, BRIDGE-000116, BRIDGE-000115, BRIDGE-000109]
---

# BRIDGE-000119 — Controlled full Dev_board assembly acceptance

## 1. Итог

**Status: `passed`.**

Создана новая Bridge-owned сборка:

`C:\Users\Anton\AppData\Local\EcadMcadBridge\Acceptance\BRIDGE-000119\BRIDGE-000119-Dev-board.SLDASM`

Фактический состав:

| Representation | Компонентов |
|---|---:|
| Part | 122 |
| Subassembly | 5 |
| Geometryless | 3 |
| **Logical occurrences** | **130** |
| Board occurrence | 1 |

Размещение:

- **Top = 112**
- **Bottom = 18**
- **Geometric occurrences = 127** (122 Part + 5 Subassembly)
- **Geometryless = 3** (C3, C4, C5), без тела и bbox

Save/Reopen:

- 130/130 logical identities восстановлены через `GetID` и
  `GetComponentByID`;
- transform residual = 0 мм у всех 130;
- nested transforms пяти подсборок сохранены, residual = 0 мм;
- board fixed, transform residual = 0 мм.

Repeat Sync:

- Preview: Preserve = 130, Add/Replace/Conflict = 0, CanApply = true;
- Sync: added = 0, updated = 0, stale = 0, conflicts = 0, skipped = 130;
- Assembly SHA до/после совпадает;
- Sidecar SHA до/после совпадает.

Исходная PCB не изменилась: `0B3D67B6…D167F`.
Global Bottom production policy остаётся disabled, D-024 не изменён.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000119/preflight.json`.

Проверено до любых изменений SOLIDWORKS:

- package `ce9bf18d-c9ad-46a8-9a22-2f024623fdf6`, source SHA
  `0b3d67b6…d167f`;
- representation manifest: 130 записей, 130 уникальных ComponentId,
  structural = true, artifacts = true;
- `Part=122`, `Subassembly=5`, `Geometryless=3`;
- import plan: 30 assets, 130 body references, 0 errors;
- placement plan: 130 requests, 130 supported, 0 unsupported,
  Top=112, Bottom=18, 0 blocking errors;
- все native artifacts существуют и SHA-совпадают;
- SOLIDWORKS COM: revision 34.3.2, 0 открытых документов на старте;
- target assembly/sidecar отсутствуют;
- свободно 52.66 GB, SOLIDWORKS working set 68.4 MB.

Preflight: **passed**. Сборка не запускалась бы при любом blocking error.

## 3. Создание сборки

Board STEP импортирован один раз в Bridge-owned native Part:

- board model SHA: `8fd153c2…b2fc`;
- native board SHA: `887b5b4a…6889`;
- измеренный board bbox: 70 × 50 × 1.614 мм;
- board transform: Z = +0.80700118 мм, XY = 0;
- board fixed, после Reopen fixed = true.

Компоненты добавлялись последовательно, по одному:

- native artifact открывался;
- `AddComponent5` (fallback `AddComponent4`);
- transform задавался явно через `SetTransformAndSolve3`;
- `GetID` фиксировался;
- документ компонента сразу закрывался, чтобы не держать все Parts открытыми.

Это выполняет ограничение BRIDGE-000118: подсборки и пустые Parts требуют
предварительно открытого документа.

Итог:

- 130 logical occurrences + board;
- 112 Top, 18 Bottom;
- 5 Subassembly: T1, T2, L2, J1, J2;
- 3 Geometryless: C3, C4, C5.

## 4. Геометрическая проверка

Evidence:

- `.agent/calibrations/BRIDGE-000119/placement-verification.json`
- `.agent/calibrations/BRIDGE-000119/assembly-inventory.json`

Для каждого occurrence проверены:

- ComponentId и Designator;
- Side;
- native artifact;
- requested/readback transform;
- Z placement;
- body count;
- bounding box.

Результат:

- 130/130 transform residual = 0 мм;
- 127 geometric occurrences;
- 119 Top/Bottom occurrences не пересекают board surface по bbox;
- 8 Top occurrences имеют объяснимое bbox-пересечение:
  - **P1–P5** — through-hole pins выходят ниже верхней поверхности платы;
  - **T1** — отрицательный standoff (−1.387 мм), модуль посажен в вырез;
  - **Q5/Q6** — bbox перекрывает top surface на 0.15 мм из-за геометрии
    выводов/корпуса; solid interference не заявляется.
- `boardRelationUnexplained = 0`.

Subassembly:

| Designator | Nested components | Nested solid bodies |
|---|---:|---:|
| T1 | 11 | 10 |
| T2 | 3 | 1 |
| L2 | 3 | 1 |
| J1 | 2 | 1 |
| J2 | 2 | 1 |

Nested components не учитывались как дополнительные Altium occurrences.
Для этого `SolidWorksAssemblySyncService.ReadComponents` теперь читает
**top-level** components (`GetComponents(true)`); вложенная структура
подсборки остаётся внутренней геометрией, а не логическими компонентами.

Geometryless C3/C4/C5:

- `solidBodies=0`, `surfaceBodies=0`, `boundingBox=null`;
- logical occurrence и transform сохранены;
- `GetComponentByID` восстанавливается;
- solid validation не выполнялась и не подменялась.

## 5. Save/Reopen и identity

Evidence:

- `.agent/calibrations/BRIDGE-000119/save-reopen.json`
- `.agent/calibrations/BRIDGE-000119/identity-verification.json`
- `.agent/calibrations/BRIDGE-000119/nested-transform-verification.json`

Один финальный Save, закрытие только Bridge-owned сборки, Reopen.

Результат:

- assembly SHA: `15a1f8207d43bbf6b1e8252949e619708c8a2924ce8682c10f3d621531c255cc`;
- 130/130 `GetID` найдены;
- 130/130 `GetComponentByID` вернули тот же ComponentId;
- 130/130 reopen transform residual = 0 мм;
- дубликатов и missing identities нет;
- board fixed после Reopen, residual = 0 мм.

Nested transforms:

- для T1/T2/L2/J1/J2 проверено
  `actual child total transform == top transform × source child local transform`;
- residual = 0 мм для всех пяти;
- nested child count до/после Reopen совпадает.

Geometryless после Reopen:

- 0 solid bodies, 0 surface bodies, bbox отсутствует;
- identity и transform сохранены.

## 6. Repeat Sync NoOp

Evidence: `.agent/calibrations/BRIDGE-000119/repeat-sync.json`.

Preview:

| Action | Count |
|---|---:|
| Preserve | 130 |
| Reactivate | 0 |
| ReplaceGeometry | 0 |
| Add | 0 |
| MarkStale | 0 |
| Conflict | 0 |
| UnresolvedIdentity | 0 |

`CanApply = true`.

Sync:

- status = `ok`;
- success = true;
- added = 0;
- updated = 0;
- markedStale = 0;
- skipped = 130;
- conflicts = 0.

SHA:

| Artifact | Before | After | Equal |
|---|---|---|---|
| Assembly | `15a1f820…c255cc` | `15a1f820…c255cc` | да |
| Sidecar | `405d0dbc…26504` | `405d0dbc…26504` | да |

Повторные STEP imports не выполнялись. Assembly и sidecar не менялись.

Ограничение: Sync вернул cleanup-diagnostics для 17 документов
`...\swx13464\IC~~\*.step.SLDPRT/SLDASM`. Это временные документы,
созданные SOLIDWORKS при открытии вложенных подсборок, а не пользовательские
документы. Они не изменили assembly/sidecar и не входят в logical inventory;
ошибка cleanup отмечена как environment lifecycle warning, не как mutation.

## 7. Resource lifecycle и RPC safety

Evidence: `.agent/calibrations/BRIDGE-000119/resource-metrics.json`.

- SOLIDWORKS working set: 2650.8 MB → 3654.9 MB;
- board import: 0 ms (board native уже существовал);
- add 130 components: 165.6 s;
- save: 1.86 s;
- reopen + verify: 9.52 s;
- repeat sync read: 14.2 s, preview: 0.1 s, sync: 8.2 s;
- RPC fault: **нет**;
- COM calls stopped on RPC: нет (RPC не возник);
- все native Parts открывались по одному и закрывались сразу;
- повторный импорт STEP не выполнялся;
- закрывались только Bridge-owned acceptance/native документы;
- процессы Altium/SOLIDWORKS не завершались, второй экземпляр не запускался.

## 8. Production safety

- global Bottom placement: **disabled**;
- test-only override использован только в harness-вызове
  `SolidWorksPlacementRequestBuilder.Build(..., enableBottomPlacement: true)`
  и не сохранён в настройках;
- production `SW-PLC-006/007` остаётся fail-closed;
- D-024 acceptance state не изменён;
- production default не изменён;
- исходная PCB SHA не изменилась:
  `0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`;
- пользовательские сборки не использовались и не изменялись;
- STEP/SLDPRT/SLDASM/DLL binaries в Git не добавлены.

## 9. Изменения в коде

- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs`
  — `ReadComponents` читает только top-level components; nested компоненты
  подсборки больше не считаются дополнительными Altium occurrences.
  Это необходимое условие корректного Repeat Sync и identity map.
- Runtime acceptance выполнялся отдельным harness; в Git добавлены только
  evidence JSON и отчёт.

## 10. Проверки

- `dotnet build EcadMcadBridge.sln -c Release`: **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core **279/279**,
  - Altium **321/321**,
  - SOLIDWORKS **439/439**,
  - всего **1039/1039**.

## 11. Ограничения

1. Clearance/body interference API в текущем контракте не поддерживается;
   проверка пересечения с платой выполнена по bbox и board surfaces.
   8 Top occurrences объяснены через through-hole, отрицательный standoff
   и геометрию выводов; `unexplained = 0`.
2. Cleanup 17 временных `IC~~` документов не завершён; это lifecycle
   warning, не изменение assembly/sidecar. Для production желательно
   отдельно закрыть этот пробел в document tracker.
3. Board occurrence в sidecar получил отдельную identity-запись
   `BRIDGE-BOARD`, чтобы `GetComponentByID`/preview корректно разрешали
   board после Reopen. Это стоит закрепить в production-контракте.
4. Native artifacts этого прогона находятся в Bridge-owned acceptance/temp
   каталогах; перенос в постоянный кэш — отдельная production-интеграция.

## 12. Deliverables

- `.agent/calibrations/BRIDGE-000119/preflight.json`
- `.agent/calibrations/BRIDGE-000119/assembly-inventory.json`
- `.agent/calibrations/BRIDGE-000119/placement-verification.json`
- `.agent/calibrations/BRIDGE-000119/identity-verification.json`
- `.agent/calibrations/BRIDGE-000119/save-reopen.json`
- `.agent/calibrations/BRIDGE-000119/nested-transform-verification.json`
- `.agent/calibrations/BRIDGE-000119/repeat-sync.json`
- `.agent/calibrations/BRIDGE-000119/resource-metrics.json`
- `.agent/reports/BRIDGE-000119-report.md`

## 13. Commit SHA и PR

- Implementation/report commit: `b6eff13`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/82 (base `source`).
- Ветка стоит поверх BRIDGE-000118 (#81) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 14. История

1. Preflight: package/manifest/placement/artifacts/COM проверены.
2. Создана Bridge-owned сборка с board и 130 occurrences.
3. Размещены 112 Top и 18 Bottom.
4. Geometryless C3/C4/C5 сохранены без тела и bbox.
5. Save/Reopen: 130/130 identity и transform residual = 0.
6. Nested transforms пяти подсборок: residual = 0.
7. Repeat Sync: Preserve 130, NoOp, assembly/sidecar SHA не изменились.
8. Build 0/0, tests 1039/1039.
