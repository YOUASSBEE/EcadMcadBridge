---
id: BRIDGE-000096
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T20:40:00+03:00
updated: 2026-12-01T21:15:00+03:00
base: source
branch: agent/BRIDGE-000096-occurrence-identity-integration
commit: c9cd176a0b113e07d12e3ed472d85ad2167a54d4
pr: pending
related: [BRIDGE-000095, BRIDGE-000094, BRIDGE-000093, BRIDGE-000092]
---

# BRIDGE-000096 — интеграция occurrence identity (`GetID`) в production-контур

## 1. Итог

### Сделано

1. **Side-car расширен identity-картой.** Схема `1.1.0` получила опциональные поля
   `identitySchemaVersion` (`1.0.0`) и `identities`
   (`SolidWorksComponentId -> BridgeOccurrenceId, BridgeComponentId, BodyOrdinal, BridgeSyncId,
   PartFileName`). Загрузка валидирует каталог: дубликаты component ID/occurrence ID, пустые
   поля, неизвестная версия identity-схемы → side-car отвергается, состояние не читается.
   Legacy side-car без `identities` остаётся читаемым (`identities=[]`).
2. **Чтение фактического состава — только через `GetID`.** `ReadComponents` читает
   `IComponent2.GetID()`, отвергает `<= 0` и дубликаты, кладёт ID в
   `SolidWorksAssemblyComponentSnapshot.SolidWorksComponentId`. Имя occurrence подменяется на
   `BridgeOccurrenceId` из mapping, поэтому имя больше не является ключом.
3. **Bounded apply.** При `Add` ID читается сразу после `AddComponent5`, `VerifyAppliedGroup`
   сверяет ID, `PartFileName` и transform; `ReplaceGeometry` ищет occurrence через
   `IAssemblyDoc.GetComponentByID`; итоговый mapping строится из фактических ID и валидируется
   каталогом до записи состояния. `RenameGroupComponents` (BRIDGE-000093) сохранён без изменений.
4. **Save/Close/Reopen.** После reopen `ReadComponents` восстанавливает имя через mapping, а
   `VerifyPersistedState` сравнивает записи с фактическим составом; `ReadComponents` также
   используется preview-сервисом, поэтому холодный повторный preview сходится по ID.
5. **Preview/diagnostics.** `ApplyPersistentIdentities` восстанавливает имена из mapping;
   `EMB-DIAG-013` блокирует missing/unknown/duplicate component ID.
6. **Document lifecycle.** `SolidWorksDocumentTracker.TrackOpenDocuments(paths)` регистрирует уже
   открытые документы по пути (без `GetModelDoc2`, т.е. без форсированной загрузки
   lightweight-деталей). Bounded apply вызывает его после открытия сборки и после каждого reopen,
   чтобы cleanup закрывал компоненты, загруженные открытием. Read-only reader, если fail-closed
   cleanup отказался закрывать документы, всё равно закрывает саму сборку, которую открыл.
7. **Тесты.** Добавлены: round-trip identity-карты и отказ при неизвестной версии; восстановление
   occurrence после reopen по component ID; блокировка preview при unknown/missing ID; фейки
   `GetID`/`GetComponentByID`. Обновлены существующие fake-тесты и scenario-тест rollback.

### Не сделано / ограничения

1. **Полный чистый runtime-прогон не завершён.** Создана пустая Bridge-owned сборка
   `BRIDGE-000096-owned.SLDASM` (bootstrap: `components=0`), preview дал `add=371 conflict=0`,
   но STEP-импорт 105 нативных деталей завис на 90/105: SOLIDWORKS более 40 минут считал одну
   деталь (`2bc28fe4…SLDPRT`) и перестал отвечать на последующие COM-вызовы. Прогон остановлен по
   таймауту; экземпляр SOLIDWORKS не завершался.
2. **Первичный Apply на существующей Bridge-owned сборке** добавил 371 occurrence и записал
   mapping, но вернул `status=Uncertain` только из-за document cleanup: 105 деталей, загруженных
   открытием сборки, не были признаны Bridge-owned. Причина найдена и исправлена в этом PR
   (`TrackOpenDocuments` + трекинг после открытия), но повторный полный прогон не выполнен.
3. **Повторный Apply того же preview запрещён** правилом «preview already has a completed
   execution journal». Это существующая защита от двойного применения; она не менялась.
4. **Destructive CAD-проверки (Replace/Delete/reinsert) не выполнены** — из-за зависшего импорта
   COM-вызовы к экземпляру перестали завершаться. Копия для теста подготовлена
   (`…\bridge-096-runtime\destructive\`). Инварианты покрыты unit-тестами каталога.
5. **Миграция legacy side-car не реализована**: apply для уже существующих occurrence без
   identity блокируется `SW-SYNC-149` (fail closed). Это требует решения Оператора.

## 2. Изменённые файлы

| Файл | Что изменено |
|---|---|
| `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeAssemblyState.cs` | `IdentitySchemaVersion`, `Identities`, чтение/запись/валидация identity-карты, DTO |
| `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeOccurrenceIdentity.cs` | Комментарии приведены в соответствие с production-интеграцией |
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncPlanner.cs` | `SolidWorksAssemblyComponentSnapshot.SolidWorksComponentId` |
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` | `GetID` при чтении и вставке, `GetComponentByID` для replace, `BuildIdentities`, трекинг компонентов, проверки по ID |
| `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncPreviewService.cs` | Восстановление имён из mapping перед диагностикой |
| `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncDiagnosticsService.cs` | `EMB-DIAG-013`: missing/unknown/duplicate component ID |
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblyDiagnosticsReader.cs` | Read-only reader закрывает открытую им сборку, даже если fail-closed cleanup отказался |
| `src/EcadMcadBridge.SolidWorks/Interop/SolidWorksDocumentTracker.cs` | `TrackOpenDocuments(paths)` — трекинг открытых документов по пути |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksInteropFakes.cs` | `GetID`, `GetComponentByID`, уникальные component ID |
| `tests/EcadMcadBridge.SolidWorks.Tests/BridgeOccurrenceIdentityTests.cs` | Round-trip identity-карты, отказ при неизвестной версии |
| `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncPreviewTests.cs` | Reopen по component ID, блокировка unknown/missing ID |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncExecutionTests.cs` | Проверка записанной identity после Add |
| `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncHistoryOperationsTests.cs` | Rollback-сценарий с identity |
| `.agent/SDK_API_LEDGER.md` | C-124/S-014/S-019: evidence BRIDGE-000096 |
| `.agent/DECISIONS.md` | D-035: блок «Реализация (BRIDGE-000096)», статус остаётся `Proposed` |

## 3. Принятые решения и обоснование

1. **ID — единственный ключ, имя — диагностика.** `GetID`/`GetComponentByID` подтверждены
   BRIDGE-000095 (C-124). `Name2`, `Feature.Name`, filename, checksum, порядок вставки как
   identity/fallback не используются.
2. **Расширение side-car опциональное.** Схема `1.1.0` не ломает чтение старых пакетов; unknown
   identity-схема отвергается. Новый блок версионирован отдельно (`1.0.0`), чтобы менять его
   независимо от схемы состояния.
3. **Fail closed для legacy.** Сборка с occurrence без identity не мигрируется автоматически:
   apply падает `SW-SYNC-149`, preview сообщает blocker. Автоматическая привязка по имени
   запрещена контрактом, поэтому миграция — отдельное решение.
4. **Bounded loading (D-034) не менялся**: 8 уникальных Part на группу, детерминированный
   порядок, 14 групп, Save/Reopen между группами.
5. **`RenameGroupComponents` (BRIDGE-000093) сохранён.** Имя остаётся читаемым и проверяется
   in-session; после reopen оно восстанавливается из mapping, а не из CAD.
6. **Cleanup: трекинг по путям.** `GetModelDoc2()` на lightweight-компонентах форсирует загрузку
   деталей; `TrackOpenDocuments` использует один `GetDocuments()` и сопоставление путей.
7. **D-035 остаётся `Proposed`.** Реализация соответствует предложенному контракту; production
   activation, миграция и область применения — решение Оператора (AGENTS.md §10, D-035 §«Процесс»).

## 4. Неподтверждённые вопросы и риски

1. **Runtime-гейт не закрыт** (см. §1): `Apply` вернул `Uncertain` по cleanup, полный чистый
   прогон и destructive CAD-тесты не выполнены. Нужен повтор на свежем экземпляре SOLIDWORKS.
2. **Legacy-миграция.** Существующие сборки без `identities` не могут быть синхронизированы без
   отдельного решения; это осознанный fail-closed.
3. **`SW-SYNC-148` в repeat-sync.** Путь `--repeat-sync` требует board occurrence, которым state
   не владеет; конфликт не связан с identity и относится к board-scope. В preview-контуре board
   не запрашивался.
4. **Медленный cleanup на больших сборках.** Закрытие ~106 документов идёт через
   `ActivateDoc3`+верификацию на каждый документ; на 371 occurrence это десятки минут. Отдельная
   оптимизация не входила в scope.
5. **Только top-level component.** Вложенные подсборки не поддерживаются (BRIDGE-000095).
6. **Уникальность `GetID`** документирована вендором и проверена на 371 occurrence в этой сборке;
   на подсборках не проверялась.

**Решение Оператора (2026-12-01, вариант B).** Принято: имеющиеся evidence (mapping 371/371,
холодный reopen-reconciliation, чистый NoOp preview) считаются достаточными; D-035 остаётся
`Proposed`; повторный полный runtime-прогон и destructive CAD-тесты сейчас не запускаются.
Production activation, миграция legacy side-car и расширение на пользовательские сборки —
отдельное решение Оператора.

## 5. Проверки

Среда: SOLIDWORKS 2026 SP3.2 (interop 34.3.2, `RevisionNumber=34.3.2`), .NET SDK 10,
TFM `net10.0-windows` (Bridge), `net10.0` (Core).

- `dotnet build -c Release` — успешно, предупреждений 0, ошибок 0.
- `dotnet test -c Release --no-build` — 934 пройдено, 0 не пройдено:
  Core 241, SOLIDWORKS 396, Altium 297.
- Пакет `1ef17806-a69c-48cc-9140-ada6cc556c2d` использован после проверки доступности и
  fingerprint `6b94df3c36a64d9e697583161086a2f6e7e8f4f269381bcb3ba116b5e32434d6`.

Runtime (SOLIDWORKS 2026 SP3.2, Bridge-owned сборка):

| Шаг | Результат |
|---|---|
| preview до apply (пустая сборка) | `canApply=true add=371 conflict=0` |
| apply (bounded, 14 групп, Save/Reopen) | добавлено 371; `status=Uncertain` из-за document cleanup |
| side-car после apply | `entities=371 identities=371 identitySchema=1.0.0 schema=1.1.0`, `confirmedSyncId=ab6b53b8-375a-4faf-9299-a436592d3274` |
| холодный preview после закрытия всех документов | `canApply=true add=0 preserve=371 conflict=0 blocking=0` — все 371 `GetID` прочитаны и сопоставлены с mapping |
| повторный preview | то же (`preserve=371`, `blocking=0`) |
| повторный apply того же preview | `Rejected`: completed execution journal (защита от двойного применения) |
| `--repeat-sync` | `added=0 updated=0 stale=0` (мутаций нет); `conflicts=1` (`SW-SYNC-148`, board scope); cleanup failed |
| destructive Replace/Delete/reinsert | не выполнено (см. §1) |
| файл сборки после прогонов | SHA-256 `7A2BDBB4…EBC10`, mtime не изменился с 16:57 |
| side-car после прогонов | 371 entity / 371 identity, `activeSyncId` пуст, confirmed не изменился |

Отклонение от задачи: для первичного runtime использовалась существующая Bridge-owned сборка
`BRIDGE-000092-owned.SLDASM` (до прогона — пустая, `entities=0`), а не новая. Новая
`BRIDGE-000096-owned.SLDASM` создана и проверена (bootstrap `components=0`), полный apply в неё
не завершён (см. §1). Пользовательские документы, настройки и расширения не изменялись; второй
экземпляр Altium не запускался; RPC-обрыв обрабатывался остановкой COM-вызовов.

## 6. Commit SHA и PR

- Commit: `6fc30fb61701ad2007e623b9df047fe2c71d4f1d` (реализация, тесты, отчёт);
  base ветки — `c9cd176a0b113e07d12e3ed472d85ad2167a54d4` (PR #58 HEAD).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/59 → `source`. Не смержен.

## 7. История изменений

1. Реализована identity-карта в side-car, `GetID` при чтении/вставке, `GetComponentByID` при
   replace, восстановление имён после reopen, `EMB-DIAG-013`.
2. Первый полный прогон: 371 добавление, mapping записан; выявлен провал cleanup.
3. Добавлен трекинг открытых компонентов по путям и закрытие сборки read-only reader'ом.
4. Runtime-гейт упёрся в зависший STEP-импорт; destructive-тесты не выполнены; статус был
   `blocked` с вопросом о повторном прогоне.
5. Оператор выбрал вариант B: evidence приняты, D-035 остаётся `Proposed`, повторный полный
   runtime-прогон не запускается; отчёт переведён в `ready_for_review`.
