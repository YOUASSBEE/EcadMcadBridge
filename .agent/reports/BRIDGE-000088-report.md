---
id: BRIDGE-000088
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T00:00:00+03:00
updated: 2026-12-01T00:00:00+03:00
base: source
branch: agent/BRIDGE-000088-user-interface
commit: 879073f
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/51
related: [BRIDGE-000072, BRIDGE-000083, BRIDGE-000084, BRIDGE-000085, BRIDGE-000086, BRIDGE-000088]
---

# BRIDGE-000088 — ECAD–MCAD Bridge User Interface

## 1. Итог

Реализована полноценная WinForms dockable-панель `ECAD-MCAD Bridge` в существующем Altium
Add-in. Панель показывает проект/плату, состояние SOLIDWORKS, состояние синхронизации, Component
Browser, ChangeSet по группам, детали выбранного компонента/изменения, Operation Log и прогресс
длительных операций. Команды зарегистрированы в существующем `ServerModule` command launcher и в
`.ins`/`.rcs`; отдельного host, второй модели состояния и демонстрационного макета нет.

Runtime-проверка «панель реально открыта в Altium Designer и синхронизирует реальную сборку» в этом
окружении **не выполнялась**: Altium/SOLIDWORKS GUI smoke требует отдельного operator-gated сеанса.
Сборка, автоматические тесты, JSON-контракты и read-only команда `--ui-status` проверены.

## 2. Реализованные UI-команды

| Команда | Кнопка панели | Что вызывает |
|---|---|---|
| `BridgeRefresh` | Refresh | чтение активной PCB через Altium adapter; read-only SOLIDWORKS status; экспорт Exchange Package через существующий export pipeline; preview |
| `BridgePrepareGeometry` | Prepare Geometry | `--sync-prepare <preview.json> --designators <selected>` для выбранных компонентов |
| `BridgeRefreshPreview` | Refresh Preview | `--sync-preview --package <package> --assembly <assembly>` (read-only) |
| `BridgeSynchronize` | Synchronize | подтверждение состава; `--sync-apply --assembly <assembly> --preview <preview.json>` |
| `BridgeCancel` | Cancel | отмена текущей операции; завершение процесса |
| `BridgeReconcile` | Reconcile | `--sync-reconcile --assembly <assembly> --preview <preview.json>` |
| `BridgeOpenReport` | Open Report | открытие последнего JSON-отчёта через shell |

Пункты меню добавлены в PCB Tools как `Bridge: Refresh`, `Bridge: Prepare Geometry`,
`Bridge: Refresh Preview`, `Bridge: Synchronize`, `Bridge: Cancel`, `Bridge: Reconcile`,
`Bridge: Open Report`.

## 3. Панель

Области:

- **Project / Board** — имя проекта и путь активной `.PcbDoc`.
- **SOLIDWORKS** — connected/disconnected, версия, build, активный документ, тип, путь, количество
  компонентов, состояние Save/Reopen verification.
- **Synchronization** — state machine и краткая сводка preview/apply.
- **Components** — таблица: Designator, Component ID (подтверждённая identity), Footprint, Side, X,
  Y, Rotation, Geometry, SOLIDWORKS occurrence, Sync status.
- **Changes** — Added / Changed / Removed / Unchanged / Placement changed / Missing geometry /
  Identity conflict / Blocked с designator, Component ID, current/expected occurrence, current/expected
  geometry, current/expected transform и причиной.
- **Operation Log** — время, операция, компонент, результат, сообщение, ChangeSet ID, recovery state.
- **Details** — выбранный компонент или изменение.

Состояния: `Not connected`, `Ready`, `Preview available`, `Synchronization in progress`, `Synchronized`,
`Changes detected`, `Recovery required`, `Error`. `Ready` выставляется только после успешного чтения
PCB, подключения к SOLIDWORKS и наличия пути к Assembly; при непройденных проверках показывается
`Not connected`/`Error`.

Фильтры: поиск по Designator/Component ID, Side (All/Top/Bottom), Sync status. Selection в таблице
компонентов multi-select; выбранные designators используются для Prepare Geometry.

## 4. Архитектура и границы

- UI — WinForms `ServerPanelForm`/`ServerPanelView` в существующем Altium Add-in; без WPF и без
  второго UI-стека (D-028).
- `BridgePanelPresenter` и модели — `EcadMcadBridge.Altium.UI`; WinForms-форма только отображает
  snapshot и передаёт действия. Логика, фильтры, state machine и operation log тестируются без CAD.
- PCB читается только существующим `AltiumBoardSnapshotAdapter`; Exchange Package — существующим
  `ExportBoardSnapshotHandler`/export pipeline.
- SOLIDWORKS-операции выполняются через существующий command surface как отдельный процесс:
  `tools/EcadMcadBridge.SolidWorks.Smoke` (`--ui-status`, `--sync-preview`, `--sync-prepare`,
  `--sync-apply`, `--sync-reconcile`). Altium Add-in не ссылается на `EcadMcadBridge.SolidWorks`
  или SOLIDWORKS interop; второй Add-in host не создаётся.
- Путь к executable: `ECAD_MCAD_BRIDGE_CLI`, настройка UI или dev-дерево
  (`tools/EcadMcadBridge.SolidWorks.Smoke/bin/<config>/net10.0-windows/...exe`).
- UI settings (assembly path, CLI path, package root) хранятся в
  `%LOCALAPPDATA%\EcadMcadBridge\ui-settings.json`; состояние синхронизации остаётся в SOLIDWORKS
  side-car. Второго независимого state нет.
- Длительные MCAD-операции асинхронны (`Task` + `WaitForExitAsync`); Cancel завершает процесс;
  ошибки, blockers и recovery отображаются явно. Экспорт Exchange Package и чтение PCB выполняются
  на UI-потоке Altium (COM-ограничение) с предварительным обновлением прогресса; тяжёлые
  STEP/prepare/apply/reconcile операции не блокируют UI.

## 5. D-024 и D-026

- Blocked/placement/identity/missing-geometry операции видны отдельными группами и в Blocked reasons.
- `SW-PLC-*` причины помечаются как `D-024/D-026 placement fail-closed`; placement change не
  применяется молча.
- Synchronize отключается, если preview `CanApply=false`, есть blockers или обязательные проверки
  не пройдены; UI не обходит сервисные ограничения.
- Production Top-only/Bottom, placement automation, reverse sync не активировались.

## 6. Изменённые файлы

- `src/EcadMcadBridge.Altium/UI/BridgeUiModels.cs` — модели панели, состояний, ChangeSet и лога.
- `src/EcadMcadBridge.Altium/UI/BridgeUiAbstractions.cs` — board/backend/CLI/report boundaries.
- `src/EcadMcadBridge.Altium/UI/BridgeOutputParser.cs` — парсинг JSON-контрактов существующих команд.
- `src/EcadMcadBridge.Altium/UI/BridgePanelPresenter.cs` — state machine, preview, prepare, apply,
  reconcile, cancel, фильтры, operation log.
- `src/EcadMcadBridge.Altium/UI/ProcessBridgeUiBackend.cs` — process boundary, CLI runner, report launcher.
- `src/EcadMcadBridge.Altium/UI/BridgeUiSettingsStore.cs` — LocalAppData UI settings.
- `src/EcadMcadBridge.Altium/UI/AltiumBridgeBoardSource.cs` — PCB read/export через существующий adapter.
- `src/EcadMcadBridge.Altium/Bootstrap/BridgePanel.cs` — dockable WinForms-панель, host presenter.
- `src/EcadMcadBridge.Altium/Bootstrap/BridgePanelCommands.cs` — 7 команд.
- `src/EcadMcadBridge.Altium/Bootstrap/BridgeServerModule.cs` — регистрация команд.
- `src/EcadMcadBridge.Altium/Application/ExportBoardSnapshotHandler.cs` — callback с точным package
  directory после успешного экспорта.
- `src/EcadMcadBridge.Altium/Installation/EcadMcadBridge.ins`, `.rcs` — команды и пункты меню.
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs` — read-only `--ui-status`; expanded preview JSON
  (`expectedOccurrence`, current/expected part/transform, classification/reason); `--designators`
  filter for `--sync-prepare`.
- `tests/EcadMcadBridge.Altium.Tests/BridgePanelPresenterTests.cs` — 19 presenter/UI tests.
- `tests/EcadMcadBridge.Altium.Tests/BridgeOutputParserTests.cs` — 4 parser tests.
- `.agent/DECISIONS.md` — D-028, item 23, O-003 closed.
- `.agent/reports/BRIDGE-000088-report.md` — этот отчёт.

## 7. Проверки

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**: 867 passed, 0 failed
  (Core 229, Altium 272, SOLIDWORKS 366).
- Новые UI-тесты: 23 (Component Browser, поиск/фильтры, ChangeSet, Missing geometry, Identity
  conflict, D-024/D-026, progress, cancel, errors, repeated preview, NoOp, RecoveryRequired,
  UI update after apply, prepare, reconcile, Not connected, not-ready-without-assembly,
  failed/invalid preparation, parser contracts).
- Read-only `--ui-status` выполнен: SOLIDWORKS не запущен → `connected=false`, exit 2,
  корректный JSON `Not connected`; мутаций нет.
- Ручной smoke в Altium Designer **не выполнялся** в этом окружении. Шаги для оператора:
  1. Собрать `Release`; убедиться, что `EcadMcadBridge.SolidWorks.Smoke.exe` собран.
  2. Загрузить Add-in в AD26; открыть PCB; открыть панель `ECAD-MCAD Bridge`.
  3. Указать путь к тестовой `.SLDASM`, нажать Refresh; проверить компоненты, preview и blockers.
  4. Prepare Geometry / Synchronize выполнять только на тестовой сборке; пользовательские PCB/CAD
     не использовать.
  5. Проверить Cancel, Reconcile, Open Report и отсутствие зависания UI.

## 8. Ограничения и риски

- Нет подтверждённого GUI smoke в Altium/SOLIDWORKS; автоматические тесты используют fake board/backend
  и не являются runtime-доказательством.
- В production нужен доступный executable существующего command surface и запущенный SOLIDWORKS;
  иначе панель показывает Not connected/Error, а не фиктивный результат.
- Экспорт Exchange Package и чтение PCB синхронны на UI-потоке Altium (COM); MCAD-операции асинхронны.
- Geometry status выводится из preview и результата preparation; точная привязка artifact→component
  для выбранной подготовки использует designator/artifact mapping существующего planner.
- B-rep kernel/watertight validation не выполнялась.
- Production Bottom/Top-only, placement automation, Add-in registration/installer, reverse sync не
  затрагивались.
- `source` не изменён; merge не выполнялся.

## 9. Git

- Base: `d4d7840` (BRIDGE-000086 report commit).
- Implementation commits: `78fbe6d` (`BRIDGE-000088: add ECAD-MCAD Bridge user interface`),
  `ad5b4ee` (Ready guard), `879073f` (failed/invalid geometry preparation).
- Report commits: `05acac6` (Stage 1 report), `31fbd3c` (PR link) и последующие уточняющие коммиты.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/51 (открыт, base `source`, без merge).

## 10. История изменений

- Итерация 1: panel/presenter/models, process boundary, 7 commands, CLI status/preview/prepare
  extensions, 21 tests, D-028, report.
- Итерация 2: Ready requires connected SOLIDWORKS and a selected assembly; 22 tests, 866 total.
- Итерация 3: preparation failure maps to Invalid/Failed and is shown; 23 tests, 867 total.
