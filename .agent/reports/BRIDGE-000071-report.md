---
id: BRIDGE-000071
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T18:30:00+03:00
updated: 2026-11-30T19:10:00+03:00
base: source
branch: agent/BRIDGE-000071-diagnostics
commit: 2664309
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/new/agent/BRIDGE-000071-diagnostics
related: [BRIDGE-000071, BRIDGE-000070, BRIDGE-000069, BRIDGE-000068]
---

## 1. Итог

### Сделано

- Создана локальная ветка `agent/BRIDGE-000071-diagnostics` от `source@0549a80`; cherry-pick baseline `6848634` подтянул код BRIDGE-000068/069/070 из PR #33/#34/#35 без `.agent/reports/BRIDGE-000070-report.md`.
- Добавлен read-only диагностический сервис `BridgeSyncDiagnosticsService`:
  - статусы `Healthy` / `Warning` / `Blocked` / `Uncertain`, каждый с конкретной причиной;
  - проверка side-car: наличие/читаемость, schema version, `activeSyncId`/`confirmedSyncId`/`confirmedPackageId`, незавершённые операции, расхождение confirmed inventory и текущего inventory, конфликты/неразрешённая identity;
  - per-component диагностика: `ComponentId`/`BodyOrdinal` только при доказанной identity, package state, assembly state, ownership, has changes, safe update, причины;
  - recovery capabilities: retry/reject/rollback availability + точная причина недоступности; автоматическое восстановление не выполняется;
  - отсутствие live assembly inventory/baseline не даёт `Healthy` — `Uncertain` с причиной; повреждённый/неподдерживаемый state не чинится.
- Добавлен read-only CAD reader `SolidWorksAssemblyDiagnosticsReader` для smoke-диагностики: подключение только к уже запущенному SOLIDWORKS, чтение inventory существующей сборки без save/add/replace/delete, закрытие только документов, открытых самим чтением. При недоступном SOLIDWORKS/baseline диагностика возвращает file-only отчёт с `Uncertain`.
- Расширен smoke CLI `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`:
  - `--diagnose <existing.SLDASM>` — read-only режим, отдельный output `%TEMP%\EcadMcadBridge\BRIDGE-000071\diagnose-<guid>`;
  - нельзя комбинировать с `--repeat-sync`, `--retry-unfinished`, `--rollback`, `--placed-assembly`, `--assembly`, `--sample`, package/template/designators/max-components и history-only опциями;
  - JSON/console отчёт содержит UTC timestamp, assembly/state path, schema version, overall status, confirmed sync/package, component diagnostics, history diagnostics, recovery capabilities, blocking reasons, warnings, uncertainties, actualAssemblyVerified, repeatSyncAllowed.
- Добавлены тесты `BridgeSyncDiagnosticsTests`: Healthy, missing state, corrupted state, unknown schema, unfinished operation, identity conflict, stale occurrence, inconsistent inventory, unavailable baseline, no state mutation.
- Обновлены `.agent/DECISIONS.md` (D-027 п.8) и `.agent/ARCHITECTURE.md` (§9.6).

### Не сделано / вне scope

- Реальный CAD smoke не выполнялся: нет разрешения на запуск/деплой SOLIDWORKS.
- PR #33/#34/#35 не мерджились и не изменялись.
- Production recovery/Bottom/Native/External placement не активировались; D-027 остаётся `Proposed`.
- `.agent/tasks/BRIDGE-000071*.md` не найден — scope определён запросом оператора.
- Незатреканные отчёты `BRIDGE-000039-report.md`…`BRIDGE-000070-report.md` не трогались.

## 2. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000071-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncDiagnosticsService.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblyDiagnosticsReader.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` (минимальный change: `ReadComponents` стал `internal static` для read-only диагностики без дублирования CAD inventory parsing)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncDiagnosticsTests.cs`
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`

## 3. Принятые решения и обоснование

- **Read-only по умолчанию.** Диагностика не пишет side-car, не вызывает recovery, не создаёт/не сохраняет CAD-документы. Live inspection использует `SolidWorksDocumentTracker` и закрывает только документы, открытые самим чтением.
- **No-guess identity.** В component diagnostics `ComponentId`/`BodyOrdinal` выставляются только из доказанного Bridge state/recorded entity. Для unrecorded/live-only occurrences identity остаётся `null/unproven`; filename/checksum/Pattern/UniqueID не используются как identity.
- **Fail-closed на недоступном baseline.** Если actual assembly inventory не передан или SOLIDWORKS/baseline недоступен, отчёт получает `Uncertain` с `EMB-DIAG-011/012`; `RepeatSyncAllowed=false`, `ActualAssemblyVerified=false`. Это не маскирует отсутствие доказательства.
- **Stale occurrence = Warning, не silent Healthy.** Если stale bridge-owned occurrence присутствует в actual assembly и не конфликтует с confirmed inventory, это `Warning` (`EMB-DIAG-010`), а не блокер; удаление пользовательских/stale объектов не предлагается автоматически.
- **Recovery capabilities без мутаций.** Доступность retry/reject/rollback вычисляется по тем же правилам, что и recovery preflight (unfinished/confirmed/ancestor), но без вызова recovery service и без записи state.
- **Schema/TFM/API границы не менялись.** Новых SDK/COM вызовов нет; используется существующий `GetOpenDocument/OpenDoc6/GetDocuments` контракт чтения. D-027 остаётся `Proposed`.

## 4. Неподтверждённые вопросы и риски

- **Real CAD smoke не выполнен.** Требуется операторское разрешение на запуск SOLIDWORKS и прогон `--diagnose` на реальной bridge-сборке с side-car; без этого live inventory path подтверждён только code-level/fake tests.
- **Live inspection зависит от open-document baseline.** При недоступном/неполном baseline диагностика сознательно возвращает `Uncertain`; это безопасно, но требует внимания оператора в среде с нестабильным COM snapshot.
- **PR #33/#34/#35 остаются открытыми.** BRIDGE-000071 построен поверх их code baseline cherry-pick; merge/rebase порядок должен учитывать стек PR.

## 5. Проверки

### Среда

- Windows, workspace `D:\Git\Projects\EcadMcadBridge`
- .NET SDK `10.0.404`
- Git `2.55.0.windows.5`
- Ветка: `agent/BRIDGE-000071-diagnostics` (от `source@0549a80`)

### Build / Test

- `dotnet build src/EcadMcadBridge.SolidWorks/EcadMcadBridge.SolidWorks.csproj -c Release --no-restore` — **OK**, 0 warnings, 0 errors.
- `dotnet build tools/EcadMcadBridge.SolidWorks.Smoke/EcadMcadBridge.SolidWorks.Smoke.csproj -c Release --no-restore` — **OK**, 0 warnings, 0 errors.
- `dotnet test tests/EcadMcadBridge.SolidWorks.Tests/EcadMcadBridge.SolidWorks.Tests.csproj -c Release --no-restore --filter BridgeSyncDiagnosticsTests` — **OK**, 10 passed, 0 failed.
- `dotnet build EcadMcadBridge.sln -c Release --no-restore` — **OK**, 0 warnings, 0 errors.
- `dotnet test EcadMcadBridge.sln -c Release` — **OK**, 631 passed, 0 failed (Altium 249, SOLIDWORKS 153, Core 229).

### Дополнительные проверки

- `git diff --check` — выполнить перед коммитом; новые файлы нормализованы в CRLF.
- CAD smoke `--diagnose` — **не выполнялся** (нет разрешения на деплой/запуск SOLIDWORKS).

## 6. Commit SHA и ссылка на PR

- Baseline cherry-pick: `6848634`
- BRIDGE-000071 implementation commit: `2664309`
- PR: создать через GitHub compare link — https://github.com/YOUASSBEE/EcadMcadBridge/pull/new/agent/BRIDGE-000071-diagnostics (`gh` CLI в окружении недоступен)

## 7. История изменений

- 2026-11-30: создана ветка, cherry-pick baseline PR #33/#34/#35, реализована read-only диагностика, CLI `--diagnose`, тесты, docs и report; ожидаются финальные build/test, commit, push, PR.