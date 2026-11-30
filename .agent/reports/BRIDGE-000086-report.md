---
id: BRIDGE-000086
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T00:00:00+03:00
updated: 2026-12-01T00:00:00+03:00
base: source
branch: agent/BRIDGE-000086-multi-component-changeset
commit: d13c0f5
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/50
related: [BRIDGE-000073, BRIDGE-000084, BRIDGE-000085, BRIDGE-000086]
---

# BRIDGE-000086 — Multi-Component ChangeSet Execution & Recovery

## 1. Итог

Реализован Stage A: явная модель ChangeSet, глобальный preflight, подготовка всех новых Part до первой
CAD-мутации, детерминированный порядок операций, журнал checkpoints, reconciliation-идемпотентность,
recovery и автоматические E2E-тесты на fake CAD boundary.

Stage B (реальный SOLIDWORKS) **не выполнялся** и запускается только после отдельного явного разрешения
оператора. Harness `tools/EcadMcadBridge.ChangeSetRuntimeValidation` без `--confirm-run` не подключается
к SOLIDWORKS и завершается с exit code 2, печатая
`Stage B: Not run — awaiting explicit operator authorization.`

Что не сделано намеренно: реальный multi-operation runtime, deployment, production-активация Top-only или
Bottom, любые merge/open PR. Runtime `Passed` не заявляется.

## 2. Изменённые файлы

- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeChangeSetExecutionService.cs` — новый ChangeSet
  orchestration service (модель операций, preflight, prepare, apply, journal, reconciliation, recovery).
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeInPlaceComponentUpdateService.cs` — в
  `BridgeOccurrenceSnapshot` добавлено поле `Suppressed` (trailing optional), `SolidWorksAssemblyAccess`
  читает `IComponent2.IsSuppressed()`. Существующие вызовы совместимы.
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeChangeSetExecutionTests.cs` — 29 E2E-тестов ChangeSet.
- `tools/EcadMcadBridge.ChangeSetRuntimeValidation/` — новый Stage B harness (Program.cs,
  TetrahedronStep.cs, .csproj).
- `EcadMcadBridge.sln` — добавлен harness project.
- `.agent/DECISIONS.md` — п. 22 (Stage A/B split и контракт ChangeSet).
- `.agent/reports/BRIDGE-000086-report.md` — этот отчёт.

## 3. ChangeSet operation model

`BridgeChangeSetOperation`:

| Поле | Назначение |
|---|---|
| `OperationId` | уникальный id операции |
| `Type` | `ReplaceOccurrence` / `AddOccurrence` / `RemoveOccurrence` / `KeepUnchanged` |
| `ComponentId`, `BodyOrdinal` | подтверждённая identity (D-010); единственная identity операции |
| `PreviousPartPath` | текущая Part-ссылка |
| `NewArtifactId`, `NewPartPath` | prepared artifact и его проверенный Part |
| `PreviousGeometryFingerprint` | `solidCount|boundingBox` до операции |
| `ExpectedGeometryFingerprint` | ожидаемый fingerprint после операции |
| `ExpectedTransform` | ожидаемый placement; обязателен для всех типов (D-026 fail-closed) |
| `ExpectedSuppressed` | ожидаемое suppression state |
| `Status` | `Pending` / `Applied` / `Verified` / `Failed` / `Skipped` |
| `OccurrenceName` | необязательный locator, подтверждённый baseline; **не** заменяет identity |

Итог выполнения — `BridgeChangeSetResult` со статусом `BridgeInPlaceUpdateStatus` (`Verified`, `NoOp`,
`Updated`, `Blocked`, `Conflict`, `ImportFailed`, `GeometryMismatch`, `IdentityMismatch`,
`RecoveryRequired`, `ImportedUnverified`), операциями, журналом, diagnostics/deviations, `Saved`,
`Reopened`, `Reason`.

Журнал — `BridgeChangeSetJournal` с состояниями `PreflightCompleted`, `PreparationCompleted`,
`MutationStarted`, `OperationApplied`, `OperationVerified`, `AssemblySaved`, `Reopened`, `FinalVerified`,
`RecoveryRequired`. Журнал advisory и может писаться в JSONL; recovery всегда сначала сверяет живую
Assembly и никогда не повторяет мутацию только по записи журнала.

## 4. Execution order и preflight

Порядок: `Changed → Added → Removed`; `Unchanged` — только verification. Внутри типа — порядок
`OperationId` (ordinal). CAD-мутации строго последовательны.

Preflight до первой мутации:

1. Assembly читается; иначе `Blocked`.
2. Все операции структурно валидны (identity, поля, fingerprint, transform).
3. Нет duplicate `OperationId`, duplicate identity и двух операций на один occurrence.
4. Нет unknown occurrences; исключение — occurrence, который является результатом уже применённого
   Replace (новый Part reference, BRIDGE-000085 rename).
5. `NewPartPath` уникален для Changed/Added; artifact доступен.
6. Preview fingerprint актуален для pending-операции; иначе `Blocked`.
7. Transform и suppression совпадают с ожидаемыми (D-026 fail-closed).
8. Reconciliation классифицирует операции как `Applied`, `Pending` или `Inconsistent`.
9. Journal не может быть «впереди» Assembly: если журнал говорит Applied, а Assembly показывает
   pre-state — `RecoveryRequired` без мутации.
10. Подготовка всех новых Part выполняется до первой мутации; fingerprint проверяется по фактически
    импортированному Part. Ошибка подготовки → `ImportFailed`, Assembly не изменена.

Контракт `prepare`: callback обязан импортировать и проверить Part (SHA, units, body counts, bbox) и
вернуть ровно `NewPartPath`; сервис дополнительно проверяет geometry fingerprint. В harness используется
`BridgeStepPartImportService` (BRIDGE-000081), поэтому SHA/body/bbox-проверки не дублируются.

## 5. Partial failure, recovery и idempotency

- После каждой мутации сервис перечитывает Assembly, проверяет результат и сохраняет документ.
- Ошибка мутации/проверки/сохранения → `RecoveryRequired`; уже применённые операции остаются
  зафиксированными, повторный запуск начинает с reconciliation.
- Повторный запуск: все операции Applied → `NoOp` (без CAD-мутации); часть Applied → выполняются только
  доказанно Pending операции, статус `Updated`; duplicate instances не создаются.
- Replace, переименовавший occurrence (BRIDGE-000085), распознаётся по Part reference + transform +
  geometry fingerprint, а не по прежнему имени.
- Journal lag (операция применена, запись отсутствует) обнаруживается reconciliation; journal ahead
  (запись есть, Assembly не изменена) → `RecoveryRequired`.
- Финальная проверка: count, identity/locators, Part references, geometry, transforms, suppression,
  отсутствие Removed, сохранность Unchanged; затем Save, Close, Reopen и повторная полная проверка.
- `Verified` возвращается только после успешной reopen-проверки. `Updated` — если часть операций была
  применена предыдущим прерванным запуском.

## 6. Автоматические тесты

`BridgeChangeSetExecutionTests` — 29 тестов на fake `IBridgeAssemblyAccess`:

- один Changed; два Changed; Changed+Added; Changed+Removed; Changed+Added+Removed;
- Unchanged part reference/transform/suppression preservation;
- global preflight блокирует весь ChangeSet (0 мутаций);
- duplicate identity, unknown occurrence, stale preview, отсутствие ExpectedTransform (D-024/D-026);
- ошибка подготовки не вызывает мутаций;
- ошибка первого Replace (последующие операции не выполняются), ошибка второго Replace после первого успешного, ошибка Add, ошибка Remove;
- ambiguous new Part рядом со старым occurrence (потеря журнала) блокируется без мутации;
- Add под фактическим именем Part распознаётся при повторе; повтор → `NoOp` без дубликата;
- ошибка Save → `RecoveryRequired`, повтор → `NoOp`;
- ошибка Reopen → `ImportedUnverified`;
- reconciliation обнаруживает применённую операцию без журнала;
- повтор после частичного восстановления не создаёт дубликаты;
- повтор завершённого ChangeSet → `NoOp` без мутаций;
- journal ahead of assembly → `RecoveryRequired`;
- журнал содержит последовательные checkpoints и читается с диска.

Fake CAD boundary — не доказательство реального multi-operation runtime.

## 7. Проверки

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**: 844 passed, 0 failed
  (Core 229, Altium 249, SOLIDWORKS 366; +29 новых ChangeSet-тестов).
- Harness guard: запуск без `--confirm-run` — exit code 2, сообщение
  `Stage B: Not run — awaiting explicit operator authorization.`, подключения к SOLIDWORKS нет.
- Реальный SOLIDWORKS не запускался; smoke-тест Stage B не выполнялся.

## 8. Stage B (не выполнено)

**Not run — awaiting explicit operator authorization.**

Подготовленный сценарий Stage B:

1. Изолированный workspace `%TEMP%/bridge-086-runtime-<guid>`.
2. Fixture: A1/A2 → PartA, B1 → PartB, C1 → PartC; ChangeSet заменяет A1 на PartA2, добавляет D1,
   удаляет C1, сохраняет A2/B1.
3. Проверки: count=4, A1 → PartA2, A2/B1 без изменений, C1 отсутствует, D1 присутствует, transforms
   сохранены, Save/Reopen, повтор → `NoOp`, отсутствие дубликатов.
4. Recovery: первый Replace выполняется вне ChangeSet (имитация прерывания), затем ChangeSet должен
   обнаружить его через reconciliation и выполнить только оставшиеся операции.
5. Placement D1 определяется пробным AddComponent5 до ChangeSet; проба удаляется и Assembly
   сохраняется, после чего стартует ChangeSet с четырьмя occurrences.
6. Cleanup: удаляются только тестовые STEP/SLDPRT/SLDASM; пользовательские документы не открываются.
7. B-rep kernel validation не выполняется.

Перед Stage B требуется явное разрешение оператора на controlled SOLIDWORKS session.

## 9. Ограничения и риски

- ChangeSet не является альтернативным mutation engine: все CAD-операции идут через существующий
  `IBridgeAssemblyAccess` BRIDGE-000084/085.
- `prepare` отвечает за SHA/body/bbox проверки; сервис проверяет только итоговый geometry fingerprint.
- Surface body count не входит в fingerprint ChangeSet; он проверяется на этапе импорта
  `BridgeStepPartImportService`.
- Один synthetic fixture; B-rep kernel/watertight validation отсутствует.
- `ExpectedSuppressed` проверяется, но suppression mutation не выполняется: ChangeSet не меняет
  suppression state.
- При shared `NewPartPath` у двух Changed/Added операций preflight блокирует ChangeSet: иначе
  невозможно однозначно доказать identity результата.
- D-024/D-026 сохранены: placement не автоматизируется, любой сдвиг transform блокирует ChangeSet.
- Production Bottom/Top-only, Native/External placement, Add-in host, reverse sync не затрагивались.
- Открытые PR #33–#49 не смержены; `source` не изменён.

## 10. Commit / PR

- Base: `8d8cbc8` (BRIDGE-000085 report commit).
- Implementation commit: `d13c0f5` (`BRIDGE-000086: add multi-component change-set execution and recovery`).
- Report commits: `7ac3d1f`, `bbd3183`, `6669e69`, `1a62a1a` и последующие уточняющие коммиты.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/50 (открыт, base `source`, без merge).

## 11. История изменений

- Итерация 1: ChangeSet service, 27 tests, harness, decisions, report.
- Итерация 2: first-Replace failure, ambiguous new Part, Add under actual Part name (29 tests).
