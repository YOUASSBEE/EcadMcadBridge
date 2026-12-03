---
id: BRIDGE-000100
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-02T13:25:00+03:00
updated: 2026-12-02T14:05:00+03:00
base: source
branch: agent/BRIDGE-000100-workflow-reliability
commit: 0bc9cdc527fcba3d460d1a13da4659bc2aeefbab
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/63
related: [BRIDGE-000099, BRIDGE-000098, BRIDGE-000097, BRIDGE-000096]
---

# BRIDGE-000100 — Production Workflow Reliability Hardening

## 1. Итог

**Статус: `passed`.**

| Критерий §10 | Результат |
|---|---|
| `SW-SYNC-148` устранён корректно | да — CLI передаёт board только если sidecar им владеет |
| Глобальная ownership-проверка сохранена | да — `CheckBoard` не изменён, `SW-SYNC-117/148` остаются для owned board |
| CLI repeat-sync выполняет реальный NoOp | да — `skipped=371`, `conflicts=0`, `cleanup=Verified` |
| Preview закрывает подтверждённо Bridge-owned документы | да — 106/106 закрыто, `remaining=0` |
| Пользовательские документы не затронуты | да — заранее открытый Part остался открыт, SHA-256 не изменился |
| Assembly identity 371/371 | да — 371 entity, 371 identity, 371 уникальных ID |
| Preview соответствует ожиданию | `add=0 preserve=371 replace=0 conflict=0 blocking=0 canApply=true` |
| SHA Assembly и sidecar не изменяются при NoOp | да, до и после совпадают |
| Нет регрессий Apply и Save/Reopen | да, полный набор тестов; Assembly — состояние после Save/Reopen |
| Release build 0 warnings/errors | да |
| Полный набор тестов | да — 956 пройдено |
| Runtime evidence в отчёте | да, §5–§7 |
| Исходная PCB и пользовательские документы не изменялись | да |

Исправлены две эксплуатационные проблемы: ложный board-конфликт в CLI repeat-sync и
остаточные Part-документы Preview. Архитектура, identity-контракт, package schema,
D-024/D-026 и `IsFullInventory` не менялись; D-035 остаётся `Proposed`.

## 2. Исходная точка и dependency graph

| PR | Head | Содержит |
|---|---|---|
| #59 persistent identity | `d655858acb2a29876e76f9e94440ee630348eb62` | база `source` `0549a80ce42d61b5c66d4158cc33c83524d1f3d1` |
| #60 BRIDGE-000097 | `f3abb1622378342e407abac03e7ddcafac826cd2` | `d655858` |
| #61 BRIDGE-000098 | `639ef37e86743304a782feeff4fef0871e01b43a` | `f3abb16` |
| #62 BRIDGE-000099 | `932708e16c776a2f5453f3d94438e2e4b1b881f6` | `639ef37` |

- `source` = `0549a80`, не изменялся.
- Ветка `agent/BRIDGE-000100-workflow-reliability` создана от `932708e`.
- Фактический интеграционный HEAD для этой задачи — `932708e`: он содержит изменения
  BRIDGE-000096 (identity) и BRIDGE-000098 (release документов при импорте).
- PR #59–#62 не мержились и не изменялись.

## 3. Workstream A — `SW-SYNC-148`

### 3.1 Причина

CLI (`tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`) синтезировал board occurrence из
`importResult.Board` для всех repeat-путей (`--repeat-sync`, retry, rollback). Для
Assembly BRIDGE-000092 sidecar содержит `board=false`, а пакет содержит `board.model.json`.
Production Apply всегда вызывает `Sync(..., board: null)`, потому что repeat import не
добавляет и не переносит board. CLI же передавал board из пакета, и `CheckBoard` видел
«state без board + запрошенный board» → `SW-SYNC-148`.

### 3.2 Исправление

- Добавлен `SolidWorksAssemblySyncService.RequestedBoardForRepeatSync(state, packageBoard)`:
  board пакета передаётся только если его владельцем является подтверждённый sidecar.
- CLI загружает sidecar только на чтение (`BridgeAssemblyStateStore.TryLoad`) и применяет
  helper во всех трёх repeat-путях.
- Если sidecar отсутствует/нечитаем, helper возвращает `null`, и Sync выдаёт собственный
  диагностический код (`SW-SYNC-106`/`SW-SYNC-107`), а не маскирует проблему board-конфликтом.
- `CheckBoard` не изменён: owned board + изменённая геометрия → `SW-SYNC-117`, изменённый
  placement → `SW-SYNC-148`. Проверка ownership не отключалась.

### 3.3 Невалидные состояния (service boundary и runtime)

| Состояние | Результат | Доказательство |
|---|---|---|
| Нет sidecar | `SW-SYNC-106`, 0 документов открыто/закрыто | runtime на копии, `docs_before=0 docs_after=0`; тест `MissingState_FailsBeforeAnyCadCall` |
| Чужая Assembly | `SW-SYNC-107` | runtime на копии; тест `ForeignState_FailsBeforeAnyCadCall` |
| Дублированный `solidWorksComponentId` | `SW-SYNC-106`: «identity map is invalid: A SOLIDWORKS component ID is duplicated» | runtime на копии; тест `DuplicateIdentityMap_FailsBeforeAnyCadCall` |
| Package fingerprint mismatch | `Rejected` / `StalePreview` / «package changed» | `BridgeSyncApplyTests.StalePackage_IsRejectedWithoutCadMutation` (executorCalls=0, sidecar не изменён) |
| Изменённая composition в Apply | `Rejected` / `StalePreview` / «assembly inventory changed» | `BridgeSyncApplyTests.ChangedAssembly_IsRejectedWithoutCadMutation` |
| Удалённый компонент при repeat-sync | помечается `Stale`, не удаляется | `RemovedComponent_IsMarkedStale_AndNeverDeleted` |
| Неизвестный/пользовательский occurrence | `SW-SYNC-149`, мутации нет | `UnrelatedUserOccurrence_FailsClosed`, `UnownedOccurrenceMatchingNewBody_FailsClosed` |
| Owned board, изменённая геометрия/placement | `SW-SYNC-117` / `SW-SYNC-148` | `ChangedBoardPlacement_FailsBeforeGeometryReplacementOrSave` |

Package fingerprint относится к Preview→Apply; repeat-sync не использует preview fingerprint,
а проверяет live composition и sidecar. Эта проверка не ослаблена и остаётся в Apply.

## 4. Workstream B — Preview reader lifecycle

### 4.1 Что изменено

- `SolidWorksAssemblyDiagnosticsReader.Read` фиксирует baseline открытых документов и
  открывает Assembly только если она ещё не открыта.
- `TrackOpenAssemblyComponents` регистрирует документы компонентов по нормализованному
  `Component2.GetPathName()`; `GetModelDoc2` не вызывается, lightweight-компоненты не
  форсируются. Подавленные и неразрешённые пути не трекаются.
- `TrackOpenDocuments` трекает только реально открытые документы, которых не было в baseline
  и которые не защищены.
- `CloseCreated` закрывает корневой документ первым, затем детей (Part до Assembly), и
  работает fail-closed: при любом post-baseline документе без доказанного ownership массовое
  закрытие не выполняется.
- `CloseOwned` — отдельный fallback: закрывает ровно один положительно отслеженный документ
  (инспектируемую Assembly), если fail-closed cleanup отказался закрывать пачку.
- Assembly, открытая до операции или самим пользователем, никогда не закрывается.
- При потере COM/RPC дальнейшие COM-вызовы не выполняются; процесс SOLIDWORKS не
  завершается.
- Добавлены коды: `SW-DOC-160` (baseline недоступен), `SW-DOC-161` (неразрешённые пути
  компонентов), `SW-DOC-162` (cleanup не подтверждён), `SW-DOC-163` (COM/RPC недоступен),
  `SW-DOC-164` (Assembly закрыта отдельно/осталась открыта), `SW-DOC-165` (Assembly уже была
  открыта).

### 4.2 Runtime

| Сценарий | Baseline | Created | Closed | Remaining | Final | Cleanup | Warnings |
|---|---|---|---|---|---|---|---|
| Preview 371, чистый | 0 | 106 | 106 | 0 | 0 | `Verified` | 0 (было 214 в BRIDGE-000099) |
| Preview с blocking issues (371 conflict) | 0 | 106 | 106 | 0 | 0 | `Verified` | 0 |
| Preview при открытом пользовательском Part | 1 | 106 | 106 | 0 | 1 | `Verified` | 0 |

В третьем сценарии копия `USER-OPEN.SLDPRT` была открыта до Preview: после Preview она
осталась открыта (`user_part_still_open=True`), SHA-256 не изменился
(`8747BFFD…F90228` до и после). Документ закрыт только тестовым harness после проверки.

Lightweight/unresolved компоненты в runtime отсутствовали (`UnresolvedComponentPaths=0`), но
путь обработки покрыт тестом `Read_UnresolvedComponentPath_IsReportedAndLeftUntouched`
(`SW-DOC-161`, cleanup `Verified`). Отмена Preview не реализована в продукте (нет
cancellation API/UI), поэтому сценарий отмены не применим; исключения и ошибки покрыты
fail-closed cleanup и тестами.

## 5. Workstream C — regression acceptance

### 5.1 Identity

- sidecar: `schema=ecad-mcad-bridge/solidworks-bridge-assembly`, `schemaVersion=1.1.0`,
  `identitySchemaVersion=1.0.0`, `entities=371`, `identities=371`, `board=false`,
  `confirmedSyncId=ab6b53b8-375a-4faf-9299-a436592d3274`.
- 371 уникальный `solidWorksComponentId`, 371 уникальный `bridgeOccurrenceId`.
- Восстановление — `AssemblyDoc.GetComponentByID` в `SolidWorksAssemblySyncService`
  (`ResolveOccurrence`/`RestoreIdentity`), контракт BRIDGE-000096 не менялся.

### 5.2 Preview

`C:\Users\Anton\AppData\Local\Temp\bridge-100-runtime\preview-good\smoke-result.json`:

- `canApply=true`, `preserve=371`, `add=0`, `replaceGeometry=0`, `conflict=0`,
  `blockingReasons=0`, `warnings=0`;
- `documentScope={occurrences=371, paths=105, unresolved=0, tracked=105}`;
- `documentLifecycle={baseline=0, created=106, closed=106, remaining=0, cleanup=Verified, final=0}`;
- package fingerprint `959ba3cf…be85`, plan fingerprint `cf959ede…6630`.

### 5.3 CLI repeat-sync

```
--repeat-sync BRIDGE-000092-owned.SLDASM --package 1ef17806-… --output repeat-full
assets=105 imported=105
bodyReferences=371 mapped=371
repeatSync.status=ok success=true
added=0 updated=0 markedStale=0 skipped=371 conflicts=0
cleanup=Verified created=106 closed=106 remaining=0 warnings=0
elapsed=2106.0 s
```

`imported=105` — штатное поведение CLI: перед repeat-sync он читает пакет и импортирует STEP
(полный повторный import не инициировался отдельно сверх этого обязательного шага).

### 5.4 Mutation proof (NoOp)

| Артефакт | До | После CLI repeat-sync и Preview |
|---|---|---|
| Assembly SHA-256 | `7A2BDBB45F72D305D08AA509F4A1C63B90B59CCA2017AEA876E695B25A8EBC10` | тот же |
| Sidecar SHA-256 | `14A24219ECAEDC03F2C9BE8CB85C3F608C3CC2C95D9B63CBBBDD6EB84177826B` | тот же |

Composition: 371 entity/371 identity до и после, `confirmedSyncId` не изменился. Geometry
fingerprints в sidecar не пересчитывались и остались прежними (NoOp не выполнял замену
геометрии: `updated=0`, `markedStale=0`).

## 6. Resource lifecycle

| Метрика | CLI repeat-sync | Preview | Preview + user Part |
|---|---|---|---|
| Документов до операции | 0 | 0 | 1 (пользовательский) |
| Bridge-owned создано | 106 | 106 | 106 |
| Закрыто | 106 | 106 | 106 |
| Осталось Bridge-owned | 0 | 0 | 0 |
| Итог открытых документов | 0 | 0 | 1 (пользовательский) |
| Cleanup | `Verified` | `Verified` | `Verified` |

Peak memory не инструментировался; после всех прогонов SOLIDWORKS (PID 31484) занимал
~5.8 ГБ, процесс отвечал, документов не осталось. Второй экземпляр SOLIDWORKS не запускался,
процесс не завершался.

## 7. Изменённые файлы

| Файл | Изменение |
|---|---|
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` | `RequestedBoardForRepeatSync`; `TrackOpenAssemblyComponents` без `GetModelDoc2`; `TrackReopenedComponents` использует его |
| `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblyDiagnosticsReader.cs` | baseline/ownership tracking, scope, cleanup, коды `SW-DOC-160…165`, `CloseOwned` fallback |
| `src/EcadMcadBridge.SolidWorks/Interop/SolidWorksDocumentTracker.cs` | `TrackOpenDocuments` возвращает число трекнутых; `CloseOwned` |
| `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs` | board resolution для repeat/retry/rollback; `baselineError`, `documentScope`, `documentLifecycle`, `preview-progress` |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncExecutionTests.cs` | boardless repeat NoOp и owned changed board через helper |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncServiceTests.cs` | missing/foreign/duplicate identity fail-closed до CAD |
| `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblyDiagnosticsReaderTests.cs` | новый файл: clean cleanup, unknown post-baseline документ, уже открытая Assembly, unresolved path |

`SolidWorksAssemblySyncExecutionTests` дополнительно проверяет, что helper возвращает
изменённый board только для owned state.

## 8. Проверки

- `dotnet build EcadMcadBridge.sln -c Release` — **0 предупреждений, 0 ошибок**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build` — **956 пройдено, 0 не пройдено**
  (Core 241, SOLIDWORKS 418, Altium 297). Рост с 949 на 7 новых тестов.
- Runtime: §5.2–§5.4, §6.
- Ручной smoke в CAD: Preview 371, CLI repeat-sync, Preview с открытым пользовательским Part,
  три невалидных состояния — на Bridge-owned копиях в
  `C:\Users\Anton\AppData\Local\Temp\bridge-100-runtime\`.
- Исходная PCB не открывалась и не изменялась; пользовательских документов в SOLIDWORKS не
  было (baseline Preview = 0).

## 9. Риски и ограничения

1. Полный CLI repeat-sync обязательно импортирует 105 STEP (2106 с) — это свойство CLI, не
   регрессия; повторный импорт сверх этого не выполнялся.
2. Peak memory не измерялся; зафиксирован рабочий набор после прогонов.
3. Отмена Preview в продукте отсутствует; сценарий «cancel» неприменим, fail-closed cleanup
   покрывает ошибки и исключения.
4. Lightweight/unresolved компоненты в runtime не встретились; путь покрыт unit-тестом.
5. Runtime-проверки невалидных состояний выполнены прямым production `Sync` на копиях (тот же
   сервис и тот же ownership-контракт, что у CLI); package fingerprint проверен на уровне
   Apply-теста, поскольку repeat-sync этот контракт не использует.
6. D-035 остаётся `Proposed`; production Bottom, Native/External placement, Add-in host,
   Registry, installer и reverse sync не затрагивались.

## 10. Git

- Base (интеграционный HEAD): `932708e16c776a2f5453f3d94438e2e4b1b881f6`.
- Ветка: `agent/BRIDGE-000100-workflow-reliability`.
- Implementation SHA: `0bc9cdc527fcba3d460d1a13da4659bc2aeefbab`.
- Report SHA: `51a9011ab016bf5e0f105510891444eeb6cc41f5`.
- Link SHA: коммит, добавляющий PR-ссылку и этот SHA (HEAD ветки, PR #63).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/63 → `source`. Не смержен, `source` не изменялся.
