---
id: BRIDGE-000091
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T12:20:00+03:00
updated: 2026-12-01T12:20:00+03:00
base: 724d897
branch: agent/BRIDGE-000091-simplified-exchange
commit: e69c1dd
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/54
related: [BRIDGE-000088, BRIDGE-000089, BRIDGE-000090, BRIDGE-000091]
---

# BRIDGE-000091 — Simplified ECAD-MCAD exchange UI

## 1. Итог

Сделано:

- Главный экран панели заменён на одну страницу: две крупные кнопки
  `Import Altium → SOLIDWORKS` и `Import SOLIDWORKS → Altium`, текущая ревизия слепка с комментарием,
  история ревизий с просмотром выбранной ревизии, поле комментария к следующему слепку, компактный
  статус/прогресс и журнал операций. Вкладки Components/Changes/Geometry/Execution/Assembly/Operation
  Log удалены из панели.
- Добавлено побочное хранилище ревизий слепка (Core `Snapshots`): неизменяемые JSON-файлы
  `%LOCALAPPDATA%\EcadMcadBridge\SnapshotHistory\<boardKey>\revision-NNNN.json`, атомарная запись
  (временный файл + `File.Move` без перезаписи), fingerprint содержимого без per-export меток.
  Повторный экспорт неизменной платы возвращает существующую ревизию.
- Прямой импорт: PCB → Exchange Package → ревизия → preview → подтверждение с количествами →
  существующий `--sync-apply` (свежесть preview, прогресс, Save/Reopen verification). Ревизия
  пишется только после подтверждения.
- Обратный импорт: read-only анализ активной Assembly против последнего слепка (part replaced,
  placement changed, removed, extra, identity conflicts) с явными ограничениями D-024/D-026 и без
  записи в PCB.
- Исправлен реальный дефект границы команд: `--sync-preview/--sync-apply/--sync-reconcile`
  передавали assembly как значение отдельного флага, из-за чего command surface падал на разборе
  аргументов. Теперь assembly идёт значением самого `--sync-*`, как требует CLI.
- Пустое выделение в PCB больше не блокирует импорт: панель экспортирует все Top-компоненты
  (`TOP_ONLY_SELECTION source=all-components`), Top-only/Bottom-запрет остаются fail-closed.
- D-030 (ADR), `SDK_API_LEDGER.md` не менялся (новых SDK-сигнатур нет).

Не сделано (осознанно):

- Реальная синхронизация в SOLIDWORKS **не выполнялась**: единственная доступная сборка не имеет
  side-car владения Bridge (`<assembly>.bridge-sync.json`), поэтому прямой импорт корректно
  останавливается fail-closed (см. §5). Bootstrap первой сборки — отдельный шаг D-026, вне scope.
- Production Bottom/Native/External, reverse-запись в PCB, установщик/Registry не затрагивались.

## 2. Изменённые файлы

Core:

- `src/EcadMcadBridge.Core/Snapshots/BoardSnapshotFingerprint.cs` — SHA-256 канонического snapshot
  JSON без `source.exportedAtUtc`/`source.toolVersion`.
- `src/EcadMcadBridge.Core/Snapshots/BoardSnapshotRevision.cs` — модель ревизии, draft, результат.
- `src/EcadMcadBridge.Core/Snapshots/BoardSnapshotRevisionStore.cs` — история, атомарная запись,
  неизменяемость, повтор без изменений, board key.
- `tests/EcadMcadBridge.Core.Tests/SnapshotRevisionTests.cs` — 12 тестов store/fingerprint.

Altium:

- `src/EcadMcadBridge.Altium/UI/BridgeUiModels.cs` — `BridgeRevisionView`, `BridgeImportConfirmation`,
  `BridgeReverseChange`, `BridgeReversePreview`, поля snapshot, `SnapshotComment` в настройках.
- `src/EcadMcadBridge.Altium/UI/BridgeSnapshotHistory.cs` — `IBridgeSnapshotHistory` + реализация над
  Core store и package root.
- `src/EcadMcadBridge.Altium/UI/BridgeSnapshotPackageSource.cs`,
  `BridgeSnapshotPackageReader.cs` — Exchange Package → draft ревизии (компоненты, геометрия,
  fingerprint, package id).
- `src/EcadMcadBridge.Altium/UI/BridgePanelPresenter.cs` — `ImportToSolidWorksAsync`,
  `AnalyzeReverseImportAsync`, `UpdateSnapshotComment`, история ревизий, подтверждение, обратный
  анализ, дружелюбное сообщение о неинициализированной сборке.
- `src/EcadMcadBridge.Altium/UI/ProcessBridgeUiBackend.cs` — порядок аргументов `--sync-*`;
  `--ui-assembly` больше не передаётся для несуществующего файла.
- `src/EcadMcadBridge.Altium/Bootstrap/BridgePanel.cs` — новый одностраничный layout панели.
- `src/EcadMcadBridge.Altium/Bootstrap/BridgeExchangeDialogs.cs` — диалог подтверждения передачи и
  read-only анализ обратного импорта.
- `src/EcadMcadBridge.Altium/Application/ExportBoardSnapshotHandler.cs`,
  `src/EcadMcadBridge.Altium/Adapter/AltiumTopOnlySelectionReader.cs`,
  `src/EcadMcadBridge.Altium/UI/AltiumBridgeBoardSource.cs` — fallback «все компоненты при пустом
  выделении» для интерактивного импорта (Top-only gate без изменений).
- `tests/EcadMcadBridge.Altium.Tests/BridgeExchangeTests.cs` — 9 тестов exchange/reverse/истории.
- `tests/EcadMcadBridge.Altium.Tests/BridgeSettingsAndBackendTests.cs` — тест порядка аргументов.

Документы:

- `.agent/DECISIONS.md` — D-030 (simplified exchange screen, immutable revisions, all-Top fallback,
  read-only reverse analysis).
- `.agent/reports/BRIDGE-000091-report.md` — этот отчёт.

## 3. Принятые решения и обоснование

1. **Ревизия — отдельный side-car, а не поле пакета.** Exchange Package остаётся CAD-нейтральным
   (D-005/D-016); комментарии, номера и история — локальное runtime-состояние. Store в Core, панель
   работает с ним через `IBridgeSnapshotHistory` (тестируемо без CAD).
2. **Fingerprint по содержимому, а не по SHA файла.** Altium переписывает `.PcbDoc` при сохранении;
   `source.exportedAtUtc` меняется каждый экспорт. Канонический snapshot без этих полей даёт
   стабильный fingerprint: повторный экспорт неизменной платы не создаёт ревизию, изменение платы —
   создаёт.
3. **Запись ревизии после подтверждения.** Отмена передачи не оставляет «фантомных» ревизий.
4. **Ревизии только добавляются.** Имя файла содержит номер, запись через `File.Move` без overwrite;
   существующий файл не перезаписывается даже при гонке (повторная попытка с новым номером).
5. **Прямой импорт использует существующий apply.** Никакого второго engine: preview/apply/
   verification — те же сервисы BRIDGE-000072…000090, включая stale-preview guard и реальный прогресс.
6. **Обратный импорт честно read-only.** Сравнивается inventory живой сборки с baseline владения и
   ECAD identity; запись в PCB запрещена, потому что доказанного SOLIDWORKS→PCB контракта нет
   (D-024/D-026). Кнопка не имитирует успех.
7. **Все Top-компоненты при пустом выделении.** Один клик не должен требовать ручного выделения.
   Fallback расширяет только набор кандидатов; фильтр по стороне, body projection и модели остаётся
   прежним, Bottom по-прежнему отвергается. Зафиксировано в D-030.
8. **Ошибка «нет side-car» объясняется оператору.** Вместо сырого пути панель сообщает, что сборка
   ещё не инициализирована Bridge, и что создание первой сборки — отдельный шаг D-026.

## 4. Неподтверждённые вопросы и риски

- **Первый импорт в новую сборку не поддерживается текущим контрактом.** `--sync-preview`/`--sync-apply`
  работают только с Bridge-owned сборкой (`<assembly>.bridge-sync.json`). Если у оператора ещё нет
  такой сборки, панель покажет это явно и ничего не изменит. Нужен отдельный шаг/bootstrap (вне scope
  этой задачи, требует решения по D-026).
- **Реальный CAD apply не выполнялся**: на стенде не было Bridge-owned сборки, а создание новой —
  отдельная operator-gated операция. Проверено: импорт доходит до preview и корректно блокируется.
- **Панель валидна только в PCB-документах** (`DocumentKinds 'PCB'`); вне PCB команда открытия
  показывает предупреждение.
- **Комментарий ревизии неизменяем.** Повторный слепок с тем же содержимым и другим комментарием
  возвращает существующую ревизию и сохраняет её исходный комментарий; панель сообщает об этом.
- **Ширина панели.** При очень узком доке (≈420 px) история и карточка ревизии переносят текст, но
  часть колонок усечена; при обычной ширине (≈1000 px) всё читается.
- **V-11** (автоматическая установка расширения) остаётся открытой; сборка установлена вручную.

## 5. Проверки

Среда:

- Altium Designer 26.12.2.9 (Enterprise).
- SOLIDWORKS 2026 SP3.2, interop 34.3.2 (`--ui-status`: `connected=True version=34.3.2`).
- Add-in `EcadMcadBridge` 0.4.0, CLR 10.0.10, `net10.0-windows`.

Сборка и тесты:

- `dotnet build -c Release` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release` — **OK**: 908 passed, 0 failed (Core 241, Altium 297, SOLIDWORKS 370).
- Новые тесты: store (первая/вторая ревизия, повтор без изменений, неизменяемость, история после
  перезагрузки, невалидный key, лимит комментария), fingerprint (игнор времени, чувствительность к
  содержимому), exchange flow (ревизия+подтверждение, reuse, вторая ревизия, отмена, blocked,
  reverse analysis, история после «рестарта», нормализация комментария), порядок аргументов CLI.

Реальный runtime (AD 26.12.2.9, копия `a-r3-control.PcbDoc` в `%TEMP%\bridge-091-runtime`, тестовый
snapshot root):

1. Панель после старта открывается автоматически и рисует новый экран: две кнопки, карточка
   `rev 1 · 2026-12-01 09:30 · 75 components · 60 of 75 with geometry`, комментарий, история,
   статус, журнал (скриншот `%TEMP%\bridge-091-panel2.png`, снят через `PrintWindow` без захвата
   фокуса).
2. Клик `Import Altium → SOLIDWORKS` (UIA Invoke) выполнил реальный путь:
   - `TOP_ONLY_SELECTION source=all-components; selection was empty` — fallback при пустом выделении;
   - `MODEL_EXPORT_SUMMARY components=368 bodies=371 withModel=371 stepAssets=371`;
   - `PACKAGE_EXPORT_OK ... packageId=145b0ac2-...` — пакет содержит 368 Top-компонентов;
   - preview через `--sync-preview <asm> --package <pkg> --output <dir>` вернул blocker
     `EMB-PREVIEW-007` (нет `<assembly>.bridge-sync.json`);
   - панель показала: «The import is blocked before any SOLIDWORKS change: the assembly has no Bridge
     ownership state yet … remains a separate step (D-026)»; ревизия не создана (в истории осталась
     только заранее подготовленная rev 1).
3. Тот же preview, запущенный напрямую с исправленным порядком аргументов, вернул валидный JSON
   (`mode=sync-preview`, `previewId`, `canApply=false`, `inventoryVerified=false`,
   `reason=Bridge assembly state file is missing…`) и код выхода 1 — до исправления команда падала
   на разборе аргументов (`--package` принимался за assembly path).
4. `--ui-status` с несуществующим `--ui-assembly` больше не превращается в ложное «not connected»:
   backend не передаёт этот флаг, если файла нет (видно в панели: `SOLIDWORKS: 34.3.2 …`).

Ограничение прогона: рабочая станция использовалась оператором, поэтому GUI-взаимодействие
ограничено одним кликом и захватом окна; массовый сценарий (создание ревизий, подтверждение,
apply) проверен тестами, а не ручным CAD-прогоном.

## 6. Commit SHA и PR

- Implementation commit: `e69c1dd` (`BRIDGE-000091: simplified exchange screen with snapshot revisions`).
- Report commit: финальный коммит отчёта — см. историю PR.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/54 (base `source`, без merge).

## 7. История изменений

- Итерация 1: Core store ревизий + тесты, модели/абстракции панели, presenter exchange/reverse,
  новый одностраничный layout и диалоги, фикс порядка аргументов CLI.
- Итерация 2: all-Top fallback при пустом выделении, дружелюбное сообщение о неинициализированной
  сборке, `--ui-assembly` только для существующего файла, обёртка длинных подписей.
- Итерация 3: runtime smoke в AD (панель + импорт до preview-блока), полный прогон 908 тестов,
  отчёт.
