---
id: BRIDGE-000158
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-04T23:55:00+03:00
updated: 2026-12-04T23:55:00+03:00
base: agent/BRIDGE-000157-first-real-import-acceptance
branch: agent/BRIDGE-000158-top-level-preview-inventory
commit: dc99dae
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/118
related: [BRIDGE-000157]
---

# BRIDGE-000158 — Top-Level Preview Inventory

## 1. Итог

Исправлена граница, на которой preview проверяет идентичность SOLIDWORKS
occurrences: в inventory входят только top-level occurrences
(`IAssemblyDoc.GetComponents(true)`); вложенные детали subassembly
учитываются только диагностическим счётчиком и никогда не участвуют в
проверке уникальности SOLIDWORKS component ID.

- `EMB-PREVIEW-006` больше не может быть вызван числовым совпадением ID
  top-level компонента и вложенной детали subassembly.
- Дубликаты среди top-level ID по-прежнему завершают preview fail-closed
  (`SW-SYNC-120` → `EMB-PREVIEW-006`).
- Ownership/history, sidecar, `confirmedSyncId` и сама сборка не менялись.
- Добавлены диагностические счётчики: top-level occurrences, nested
  occurrences, проверенные ID, обнаруженные top-level дубликаты.
- Import, Apply, Save/Reopen и Repeat Import в рамках фикса **не
  запускались**; документы не закрывались, процессы не завершались,
  merge не выполнялся.

## 2. Причина отказа BRIDGE-000157 (важно для preflight)

Исходный код уже использовал `GetComponents(true)` с коммита `b6eff13`
(BRIDGE-000119, 2026-12-03 12:31). Реальный Import 157-й задачи выполнялся
установленным CLI, собранным **раньше** этого коммита:

| Что | Значение |
|---|---|
| Установленный `Tools\...\EcadMcadBridge.SolidWorks.dll` | SHA `0AAE2CE1…`, 03.12.2026 01:41 |
| Коммит с top-level inventory | `b6eff13`, 03.12.2026 12:31 |
| Пересобранный `EcadMcadBridge.SolidWorks.dll` | SHA `E7A221E0…` |

То есть установленный CLI читал все компоненты (152 вместо 131) и видел
дубликаты ID 27..36. Код в PR делает границу явной, покрывает её тестами и
добавляет диагностику; для preflight нужно заменить установленный CLI на
пересобранный (проверять по SHA, версия остаётся `0.4.1`).

## 3. Изменённые файлы

| Файл | Изменение |
|---|---|
| `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeInventoryDiagnostics.cs` | новый record со счётчиками inventory |
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` | top-level ID scan, сбор дубликатов, nested counter только для preview |
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblyDiagnosticsReader.cs` | счётчики передаются в success/failure результат |
| `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncPreviewService.cs` | `InventoryDiagnostics` в preview report и параметр `Preview(...)` |
| `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs` | счётчики в JSON `--sync-preview` |
| `tests/.../SolidWorksInteropFakes.cs` | nested components, `GetComponents(topLevelOnly)`, invalid/throwing ID |
| `tests/.../BridgeTopLevelInventoryTests.cs` | новые inventory-тесты |
| `tests/.../BridgeSyncPreviewTests.cs` | preview-тесты с nested и top-level дубликатами |

## 4. Принятые решения и обоснование

1. **Граница — `ReadComponents`.** Именно она питает preview и остальные
   операции идентичности; `GetComponents(false)` оставлен там, где нужны
   все документы/геометрия (`TrackOpenAssemblyComponents`,
   `SolidWorksPlacedAssemblyService`, import tracking, in-place update).
2. **Nested count — только диагностика.** Второй вызов
   `GetComponents(false)` выполняется только когда preview запросил
   счётчики; его ошибка не блокирует inventory (try/catch).
3. **Дубликаты top-level.** ID сканируются один раз; все повторяющиеся
   top-level ID собираются и сортируются, после чего preview fail-closed.
   Сообщение `SW-SYNC-120` не изменилось.
4. **Счётчики в отчёте.** `BridgeSyncPreviewReport.InventoryDiagnostics`
   попадает в `--sync-preview` JSON, поэтому preflight сможет показать
   `topLevel=131`, `nested=21`, `duplicates=[]` без догадок.
5. **Версия CLI не менялась.** Чтобы не менять контракт версии, признак
   свежести — SHA пересобранного `EcadMcadBridge.SolidWorks.dll`.

## 5. Неподтверждённые вопросы и риски

- Установленный CLI остаётся старым до замены файла. Preflight обязан
  проверить SHA `E7A221E0…` (или эквивалент новой сборки) и только потом
  запускать Import.
- Реальный preflight на `BRIDGE-000146-Dev-board.SLDASM` ещё не выполнен:
  он входит в следующий этап после принятия PR.
- Если после замены CLI preview всё ещё показывает дубликаты top-level,
  это будет означать реальный конфликт ID, а не nested-структуру; тогда
  остановиться и разбирать сборку, не повторять Import.

## 6. Проверки

| Проверка | Результат |
|---|---|
| `dotnet build EcadMcadBridge.sln -c Release` | 0 warnings, 0 errors |
| `dotnet test EcadMcadBridge.sln -c Release --no-build` | 1152 passed, 0 failed, 0 skipped |
| Altium tests | 332 passed |
| SolidWorks tests | 456 passed |
| Core tests | 364 passed |
| Новые тесты | 7 (5 inventory + 2 preview) |
| Import / Apply / Save / Reopen / Repeat | не запускались |

Диагностический JSON:
`.agent/calibrations/BRIDGE-000158/inventory-boundary.json`.

## 7. Commit и PR

- Code HEAD: `dc99dae73026a34088a78e6ec8d6713e69d35dce`.
- PR #118: https://github.com/YOUASSBEE/EcadMcadBridge/pull/118
- База PR: `agent/BRIDGE-000157-first-real-import-acceptance` (stacked).

## 8. Следующий этап (после принятия)

1. Пересобрать и заменить установленный CLI (`Tools\...Smoke`) на новую
   сборку; проверить SHA.
2. Preflight на `BRIDGE-000146-Dev-board.SLDASM`: активна именно 146-я,
   ownership history и `confirmedSyncId` валидны, все top-level occurrences
   Bridge-owned, top-level ID уникальны, preview проходит без изменений
   SOLIDWORKS и показывает `duplicates=[]`.
3. Только после успешного preflight — один новый реальный Import.
4. Apply, Save/Reopen и Repeat Import выполнять последовательно, только
   после успеха предыдущего этапа.
