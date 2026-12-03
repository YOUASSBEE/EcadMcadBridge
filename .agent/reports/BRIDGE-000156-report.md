---
id: BRIDGE-000156
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-04T02:45:00+03:00
updated: 2026-12-04T03:00:00+03:00
base: source
branch: agent/BRIDGE-000156-import-ui-recovery
commit: 3c7e76f
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/116
related: [BRIDGE-000155, BRIDGE-000154, BRIDGE-000153]
---

# BRIDGE-000156 — Import UI Functional Recovery

## 1. Итог

**Acceptance: `partial`.** Дефект воспроизведён и причина доказана. Исправление
реализовано, автоматические тесты проходят. Новые терминальные состояния UI
проверены на реальной форме `BridgePanelForm` в host-harness. Реальный
успешный импорт после исправления не подтверждён, потому что установленный
Add-in DLL нельзя перезагрузить в уже запущенный Altium без перезапуска
процесса, а перезапуск запрещён условиями задачи.

- Кнопка Import **исправна**: UI Automation вызвал её, handler отработал,
  лог содержит `EXCHANGE_IMPORT_START` и реальный экспорт 130 тел.
- **Точная причина «ничего не происходит»:** статусный контрол обрезан до
  **65 × 31 px**; полный текст ошибки в него записывался, но был невидим.
- Вторая причина, из-за которой импорт не мог завершиться успешно:
  `AltiumOutlineReader` выдавал zero-length сегмент в четырёх контурах
  mounting holes → `EMB-VAL-009`.
- Исправлено: full-width multiline status, явная state machine
  `Ready/Validating/Importing/Completed/Failed/Cancelled/Blocked`,
  диагностика `IMPORT-UI-001..009` с correlation id, preflight до COM,
  защита от повторного запуска, проброс исключений, фильтрация нулевых
  сегментов.
- `dotnet build`: 0 warnings / 0 errors.
- `dotnet test`: **1145/1145** (Core 364, Altium 332, SOLIDWORKS 449).

## 2. Точная причина первоначального дефекта

### 2.1 Основная: обрезанный статус

`BridgePanel._status` был `Label` (`AutoSize=false`, `Dock=Fill`) в колонке
`Percent 100` строки, где также стояли `ProgressBar` шириной 160 px и две
`AutoSize`-кнопки Cancel / Open report. При ширине панели ~380 px на текст
оставалось **~65 px**. Presenter записывал полный текст ошибки, но он
обрезался.

Доказательства:

- UI Automation: контрол `Text` в точке `1511,732`, размер **65×31**, внутри
  полный текст `Exchange Package export did not complete... EMB-VAL-009...`;
- скриншот `screenshots/repro-old-ui-panel.png` — панель визуально не
  изменилась;
- лог `EXCHANGE_IMPORT_START` и `EXPORT_REQUEST_END outcome=Failed` — handler
  и импорт реально выполнялись.

Дополнительно `BridgePanel.RunAsync` ловил исключения, выходящие из
presenter, и **только писал их в лог** (`PANEL_OPERATION_ERROR`), не обновляя
UI.

### 2.2 Вторая: zero-length сегмент контура

На обновлённой PcbDoc каждый из четырёх контуров mounting holes содержал
дублированную вершину (segment index 31). Clip-loop/geometric пути
`AltiumOutlineReader` не отбрасывали zero-length line, Core-валидатор
возвращал `EMB-VAL-009`, writer пакета не создавал пакет, импорт завершался
ошибкой.

### 2.3 Что причиной не является

- Command binding: `Click += OnImportToSolidWorks` присутствует, UIA вызвал
  кнопку.
- `Enabled`/CanExecute: кнопка `Enabled=True`.
- Отсутствие Click handler: handler отработал.
- Блокировка UI thread: импорт выполнялся асинхронно, панель перерисовывалась.

## 3. Исправление

### 3.1 UI

- `Import: <state>` — цветной label: Ready/Validating/Importing/Completed/
  Failed/Cancelled/Blocked.
- `_status` — full-width multiline read-only `TextBox` (60 px), длинный текст
  читается и прокручивается.
- Терминальное состояние добавляет `Diagnostic ID: <correlationId>`.
- Progress bar — `Marquee` во время busy; фиктивного процента нет.
- Import-кнопки disabled во время busy; текст `Importing...`.

### 3.2 State machine

`BridgeImportUiState` + `BridgeImportUiStatus`; presenter выставляет
`Validating` → `Importing` → `Completed`/`Failed`/`Cancelled`/`Blocked`.
`Completed` выставляется **только** после `_lastSynchronizeSucceeded`
(apply `Verified` или `NoOp`); при `Error`/`RecoveryRequired` — `Failed`.

### 3.3 Диагностика

`IMPORT-UI-001..009` через `BridgeImportDiagnostics`; один correlation id на
нажатие; поля timestamp/level/code/correlationId/stage/result/diagnosticId/
detail/exception(type+message). Панель логирует 001, presenter — 002–009.

### 3.4 Preflight

До COM-чтения платы проверяются CLI, assembly path и SOLIDWORKS status
(process backend). Ошибка → `Blocked` с конкретной причиной. Активная PcbDoc
валидируется первым чтением; ложного Blocked по устаревшему кэшу BoardPath
нет.

### 3.5 Повторный запуск и отмена

`RunExclusiveAsync` + явная проверка `_snapshot.IsBusy`; второй вызов не
читает плату и не запускает параллельный импорт. Отмена →
`OperationCanceledException` → `Cancelled`; CancellationToken не считается
способом прервать зависший COM-вызов.

### 3.6 Ошибки

`RunAsync` больше не теряет исключения: `ReportOperationError` /
`ReportImportUiException` выставляют `Failed`, сообщение и diagnostic id.
`Fail` логирует `IMPORT-UI-007` и `009`.

### 3.7 Экспорт

`AltiumOutlineReader.ToCoreSegments` отбрасывает zero-length **line**
сегменты в clip/analytic/geometric контурах; zero-length arc сохраняется.
`MakeGeometricContour`/`ToCoreContour` также пропускают дублированные
вершины. Это минимальный фикс валидации, геометрия платы не меняется.

## 4. Цепочка вызова

Подробно: `import-call-chain.md`. Кратко:

`Click` → `OnImportToSolidWorks` → `ImportToSolidWorksAsync` →
`RunExclusiveAsync` → `ImportCoreAsync` → preflight → `ReadAsync` (COM) →
`ExportAsync` → package read → preview → confirm → revision append →
`SynchronizeCoreAsync` → apply Save/Reopen → `SetImportStatus` → `Changed` →
`Render` (status + Diagnostic ID).

## 5. Тесты

`test-summary.json`: **1145/1145**, failed 0; Altium 332 (+9 новых).

Новые тесты:

- CLI unavailable → Blocked before COM;
- board read RPC failure → Failed, export/preview/apply не вызываются;
- success → Completed + correlation/diagnostic id;
- blocked preview → Failed;
- double click while busy → второй импорт не стартует;
- cancellation → Cancelled;
- backend exception → Failed, исключение не теряется;
- zero-length line dropped, zero-length arc kept.

## 6. Практическая проверка

### 6.1 Воспроизведение (реальный Altium)

UI Automation вызвал Import; лог: 130 components, board STEP, `EMB-VAL-009`;
панель визуально не изменилась, полный текст ошибки найден в контроле
65×31. Скриншоты `repro-old-ui-panel.png`, `repro-old-ui-status-area.png`.

### 6.2 Новый UI (host-harness)

`BridgePanelForm` с fake board/backend/history:

- `ui-blocked.png` — Blocked, CLI missing;
- `ui-failed.png` — Failed, `InvalidOperationException: RPC_E_DISCONNECTED`,
  Diagnostic ID;
- `ui-completed.png` — Completed, `Import completed. Synchronized (NoOp).`,
  Diagnostic ID.

### 6.3 Логи

- Реальный неуспешный: `EXCHANGE_IMPORT_START` → `EMB-VAL-009` →
  `EXPORT_REQUEST_END outcome=Failed`.
- Диагностические события нового UI (тесты/harness):
  `IMPORT-UI-002..009`, в т.ч. успешный `IMPORT-UI-006 result=success` и
  ошибочный `IMPORT-UI-007`.

### 6.4 Ограничение

Реальный успешный импорт на новой DLL не выполнен: Add-in загружен в
работающий Altium, замена DLL не перезагружает типы, перезапуск Altium
запрещён. Сценарий A остаётся для оператора после перезапуска; acceptance —
`partial`.

## 7. COM и безопасность

- Второй Altium/SOLIDWORKS не запускался.
- Пользовательские документы не закрывались.
- Процессы не завершались.
- Repeat Sync/ReplaceReference/массовая очистка не выполнялись.
- При RPC-ошибке последующие COM/backend вызовы не выполняются (тест
  `Import_WhenBoardReadFails...`).
- Preflight до COM: CLI/assembly/SW; активная плата — первым чтением.
- В лог не пишутся пароли/токены/секреты; для исключений только тип и
  message.

## 8. Бизнес-логика импорта

Не изменялись: формулы StandoffHeight, component placement, STEP extraction,
PCB geometry generation, Bottom activation, identity contract, sidecar
format, asset reuse. Изменены только orchestration/UI и фильтрация
degenerate zero-length сегментов, из-за которой пакет не мог пройти
валидацию.

## 9. Git

- Ветка: `agent/BRIDGE-000156-import-ui-recovery`.
- База: `source`.
- Implementation commit: `3c7e76f`.
- PR #116: https://github.com/YOUASSBEE/EcadMcadBridge/pull/116
  (base `source`, open, не merged).
- **Зависимость:** Import UI находится только в незамерженной ветке
  BRIDGE-000154 (`#114`); в `source` (0549a80) каталога `UI/` и Import-кнопки
  нет. Ветка 156 создана от 154 UI-линии, поэтому PR в `source` содержит
  также коммиты 154 до merge #114. #107–#115 не изменяются, merge не
  выполняется. После merge #114 PR можно перебазировать/retarget.

## 10. Evidence

`.agent/calibrations/BRIDGE-000156/`: `reproduction.md`,
`import-call-chain.md`, `root-cause.json`, `ui-state-machine.md`,
`diagnostic-events.json`, `test-summary.json`, `runtime-validation.json`,
`screenshots/`.

Скриншоты в Git — только UI (без изображения платы): `ui-blocked.png`,
`ui-failed.png`, `ui-completed.png`, `repro-old-ui-panel.png`,
`repro-old-ui-status-area.png`. Полный скриншот Altium с платой остаётся вне
Git (`Acceptance\BRIDGE-000156`).

## 11. История

- 2026-12-04: воспроизведение на Altium 26.12.2.9; UIA-нажатие, лог
  EMB-VAL-009; найден обрезанный статус 65×31; реализованы state machine,
  диагностика, preflight, защита повтора, фильтрация zero-length, тесты,
  host-harness скриншоты.
