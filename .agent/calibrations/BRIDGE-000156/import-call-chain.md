# BRIDGE-000156 — Import call chain

Фактическая цепочка на установленной UI-сборке и изменения BRIDGE-000156.

| # | Звено | Факт | Оценка |
|---:|---|---|---|
| 1 | `Import button` | `BridgePanelForm._importToSolidWorks` создаётся в `BuildLayout`, текст `Import Altium → SOLIDWORKS`; `Enabled = !snapshot.IsBusy` | исправно |
| 2 | `Command binding` | `_importToSolidWorks.Click += OnImportToSolidWorks` | исправно; UI Automation нажал кнопку и вызвал handler |
| 3 | `CanExecute / enabled` | snapshot.IsBusy=false → кнопка enabled; при busy disabled | исправно; повторная защита добавлена проверкой `_snapshot.IsBusy` |
| 4 | `Click / Execute handler` | `async void OnImportToSolidWorks` → `RunAsync` → presenter | исправно; добавлены IMPORT-UI-001 и catch |
| 5 | `Dispatcher / async` | Click на UI-потоке; presenter использует `ConfigureAwait(true)`; `Changed` → `Render` (InvokeRequired → BeginInvoke) | блокировки UI не наблюдалось |
| 6 | `Input validation` | старый код читал плату до проверки CLI/SW; новый `PreflightImportAsync` проверяет CLI, assembly path и SOLIDWORKS до COM-чтения платы | исправлено |
| 7 | `Import orchestration` | `ImportToSolidWorksAsync` → `RunExclusiveAsync` → `ImportCoreAsync`: read board → export package → preview → confirm → revision → apply | работает; добавлены стадии/статус |
| 8 | `Altium data acquisition` | `AltiumBridgeBoardSource.ReadAsync`/`ExportAsync`; экспорт 130 тел и board STEP; падение `EMB-VAL-009` | исправлено: zero-length сегменты отбрасываются |
| 9 | `SOLIDWORKS document operations` | process backend `GetPreviewAsync` / `ApplyAsync`; Save/Reopen проверяется backend | без изменений бизнес-логики |
| 10 | `Result propagation` | presenter `Fail`/`SetImportStatus`; `Changed`; `Render` | исправлено: полный текст + Diagnostic ID |
| 11 | `UI feedback` | старый `_status` Label в узкой колонке 65×31 → текст обрезан; новый full-width multiline TextBox + `Import: state` + diagnostic id | исправлено |
| 12 | `Exceptions` | старый `RunAsync` только писал `PANEL_OPERATION_ERROR` в лог; новый вызывает `ReportOperationError` / `ReportImportUiException` | исправлено |
| 13 | `Repeat / parallel` | `RunExclusiveAsync` + `_snapshot.IsBusy` + disabled button; второй вызов логирует отказ и не читает плату | исправлено/проверено тестом |
| 14 | `Cancellation` | `CancellationTokenSource`; отмена ловится как `OperationCanceledException` → `Cancelled`; COM-вызов не считается прерываемым | добавлен статус Cancelled |
| 15 | `COM/RPC failure` | при ошибке board read/export/preview дальнейшие COM/backend вызовы не выполняются; исключение показывается | проверено тестами `RPC_E_DISCONNECTED` |
| 16 | `Preflight documents` | активная PcbDoc проверяется первым COM-чтением; панель не блокирует импорт по устаревшему кэшу BoardPath | осознанно: read → понятная ошибка, без ложного Blocked |
