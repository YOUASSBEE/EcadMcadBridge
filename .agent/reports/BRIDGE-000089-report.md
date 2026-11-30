---
id: BRIDGE-000089
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T00:00:00+03:00
updated: 2026-12-01T00:00:00+03:00
base: source
branch: agent/BRIDGE-000089-interactive-workflow
commit: b74772b
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/52
related: [BRIDGE-000072, BRIDGE-000083, BRIDGE-000084, BRIDGE-000086, BRIDGE-000088, BRIDGE-000089]
---

# BRIDGE-000089 — Interactive Synchronization Workflow

## 1. Итог

Панель `ECAD-MCAD Bridge` доведена до интерактивного рабочего места: выбор компонентов и команды
выбора, сортировка/фильтры, контекстное меню, подробная карточка ECAD/Geometry/SOLIDWORKS/Sync,
интерактивный ChangeSet с поиском/группировкой и исключением компонентов, проверка stale preview,
реальный прогресс выполнения из существующих сервисов, Geometry preparation UX и Assembly Overview.
Все операции идут через существующие `BridgePanelPresenter`, модели, Altium adapter/export и
SOLIDWORKS command surface; второго synchronization engine, второго host и второй identity-модели нет.

Ручной GUI smoke в Altium Designer и реальная синхронизация SOLIDWORKS в этом окружении **не
выполнялись** — это отдельный operator-gated шаг. Автоматические тесты, Release build и read-only
CLI-контракты проверены.

## 2. Component Browser и выбор

- Сортировка по Designator, Side, Geometry, Sync status (заголовки DataGridView + helper
  `BridgeUiSort`).
- Контекстное меню: Prepare Geometry, Exclude from Preview, Include in Preview, Clear Selection.
- Команды выбора: All, Changed, Missing Geometry, Blocked, Clear Selection.
- Multi-select; выбранные designators используются Prepare Geometry и Preview Selected.
- Подсветка: изменённые после последней синхронизации — жёлтый, missing/identity conflict — розовый,
  Failed/Invalid geometry — красный.
- Причина отсутствия identity/STEP видна в строке (флаги/цвет) и в карточке компонента
  (`unresolved (no confirmed ComponentId)`, `not present in the current preview/package`).

## 3. Component Details

Карточка по выбору компонента содержит разделы:

- **ECAD** — designator, confirmed Component ID, footprint, side, X/Y, rotation, SourceUniqueId, comment.
- **Geometry** — состояние, STEP artifact, SHA-256, body count, bounding box (явно `not reported`,
  если сервис его не отдаёт), ошибки подготовки.
- **SOLIDWORKS** — occurrence, Part reference, geometry/placement fingerprints, transform, suppression
  (read-only; `not reported`, если недоступно), ownership.
- **Synchronization** — предыдущий classification, action, reason code/evidence, мутирует ли assembly,
  доступные операции.

Неподтверждённые значения не выдаются за достоверные: отсутствующие данные помечаются `not reported`/
`unresolved`.

## 4. Interactive ChangeSet

- Таблица операций с фильтром по группе, поиском, группировкой по `Group`, подробностями выбранной
  строки и переходом `Go to Component`.
- Колонка Preview показывает `Excluded`; исключённые строки отображаются серым.
- Исключение выполняется через существующий preview/apply pipeline (`--exclude`):
  - исключённый существующий occurrence сохраняется текущим Part/transform → planner выдаёт
    `Preserve`/NoOp;
  - исключённый новый occurrence не добавляется;
  - blocked/identity-conflict компоненты исключать нельзя.
- Исключение не удаляет компонент из PCB/Assembly; в ChangeSet и Operation Log видны последствия
  пропуска.
- Перед Synchronize UI повторно строит preview и сравнивает `previewId` + package/inventory/ownership/
  plan fingerprints. При расхождении план обновляется, применение не начинается; apply service
  дополнительно перепроверяет preview и fingerprints.

## 5. Synchronization Execution

- Отдельная вкладка Execution с последовательностью:
  Preflight → Geometry preparation → Part import/update → Assembly changes → Verification →
  Save/Reopen verification → Final result.
- Реальный прогресс приходит из `BridgeSyncApplyService` и `SolidWorksAssemblySyncService`:
  stage/component/completed/total события → CLI `progress|...` → UI stream stdout процесса.
  UI не синтезирует прогресс: во время подготовки/применения обновляются стадии, текущий компонент,
  completed/total и remaining; по завершении показываются фактические статусы и journal evidence.
- Итог: `Passed`, `NoOp`, `Partial`, `RecoveryRequired`, `Failed`.
- Двойной клик по Execution/строке Operation Log открывает подробный JSON-отчёт операции; ChangeSet ID
  берётся из executionId/previewId.

## 6. Geometry Preparation UX

- Отдельная вкладка Geometry со списком неподготовленной/проблемной геометрии.
- Prepare Selected Geometry, Retry Failed/Stale, Open Preparation Report.
- Прогресс и per-task результаты пишутся в Operation Log; статусы компонентов обновляются
  (Preparing/Prepared/Missing/Invalid/Stale/Failed).
- Повторная подготовка уже актуальных артефактов не запускается принудительно: CLI использует
  существующий artifact store и возвращает Reused.

## 7. SOLIDWORKS Assembly Overview

- Вкладка Assembly: путь, количество occurrences, список occurrences, Part, ECAD identity, status,
  fixed, suppressed, transform.
- Отдельно показываются missing ECAD identities, extra occurrences и identity conflicts.
- Geometry verification и Save/Reopen verification берутся из preview/status.
- Совпадение имён не используется как identity: mapping строится по ComponentId/BodyOrdinal.

## 8. Usability

- Запоминаются размер панели, выбранная вкладка, фильтры Browser/ChangeSet.
- Подтверждение Synchronize и закрытия панели во время длительной операции; закрытие отменяет
  операцию и предупреждает о возможном recovery.
- Защита от повторного запуска: единый `RunExclusiveAsync`/busy state; повторная команда не стартует
  второй apply.
- Ошибки command surface, stale preview, blocked и recovery показываются явно.
- Главный экран не перегружен: детали открываются по выбору компонента/изменения/операции.

## 9. Команды

| Команда | Действие |
|---|---|
| `BridgeRefresh` | PCB + SOLIDWORKS status + Exchange Package + preview |
| `BridgePrepareGeometry` | подготовка выбранных компонентов |
| `BridgeRefreshPreview` | полный preview |
| `BridgePreviewSelected` | preview только выбранных компонентов (остальные исключены) |
| `BridgeSynchronize` | подтверждение + apply |
| `BridgeCancel` | отмена/завершение процесса |
| `BridgeReconcile` | reconciliation |
| `BridgeOpenReport` | открытие последнего JSON-отчёта |

## 10. Архитектура и ограничения

- UI-логика — `BridgePanelPresenter`/модели в `EcadMcadBridge.Altium.UI`; WinForms-форма только рендерит
  snapshot.
- PCB/package — существующие Altium adapter/export; SOLIDWORKS — существующий command surface как
  процесс. Altium Add-in не ссылается на SOLIDWORKS interop.
- Исключения выполняются существующим planner/pipeline, не вторым engine.
- `SolidWorksAssemblyComponentSnapshot` дополнен read-only `Suppressed`; suppression не изменяется.
- D-024/D-026: blocked/placement/identity ограничения сохраняются; blocked-компоненты исключать
  нельзя; production Bottom/Top-only и placement automation не активируются.
- Ручной AD/CAD smoke не выполнялся; автоматические тесты используют fake board/backend и
  helper-level проверки плана.

## 11. Проверки

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**: 886 passed, 0 failed
  (Core 229, Altium 287, SOLIDWORKS 370).
- Новые тесты: сортировка, фильтрация/поиск ChangeSet, multi-select, исключение, blocked exclusion,
  stale preview, duplicate run, реальный progress, Partial/RecoveryRequired, geometry prepare/retry,
  Assembly Overview, settings round-trip, command-surface error, exclusion plan (Preserve/NoOp,
  excluded Add omitted, unknown/blocked exclusions).
- Read-only `--ui-status`/CLI build проверены; мутаций нет.

## 12. Git

- Base: `58a1dd5` (BRIDGE-000088 report commit).
- Implementation commits: `bb5a572` (`BRIDGE-000089: add interactive synchronization workflow`),
  `b74772b` (`BRIDGE-000089: avoid form field font initializer`).
- Report commit: `7f7fbbd` (`BRIDGE-000089: record interactive workflow report`); этот коммит добавляет PR URL.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/52 (открыт, base `source`, без merge).

## 13. История изменений

- Итерация 1: interactive browser/details/ChangeSet, exclusion pipeline, stale guard, progress stream,
  Geometry/Assembly UX, settings, tests, D-029, report.
