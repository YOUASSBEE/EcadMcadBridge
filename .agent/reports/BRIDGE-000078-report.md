---
id: BRIDGE-000078
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T03:30:00+03:00
updated: 2026-12-01T03:30:00+03:00
base: agent/BRIDGE-000077-incremental-planner
branch: agent/BRIDGE-000078-dependency-prep
commit: ec737bd
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/42
related: [BRIDGE-000078, BRIDGE-000077, BRIDGE-000076]
---

## 1. Итог

### Сделано

- Ветка `agent/BRIDGE-000078-dependency-prep` создана от `5b1bdfb` (BRIDGE-000077 report commit;
  содержит PR #33–41 dependency commits и BRIDGE-000073…077). `source` не менялся.
- Добавлен `BridgeSyncDependencyGraphBuilder`: узлы occurrence/geometry artifact/preparation task/
  CAD mutation/verification, рёбра `RequiresGeometry/RequiresPreparation/RequiresMutation/
  RequiresVerification/DependsOn/SharesArtifact`, проверка циклов и отсутствующих зависимостей,
  детерминированная топологическая сортировка, независимые groups, критический путь, graph fingerprint.
- Добавлен `BridgeGeometryArtifactRegistry` (content-addressed SHA-256, reference counting, проверка
  целостности, безопасная очистка неиспользуемых записей).
- Добавлен `BridgeGeometryPreparationScheduler` с `MaxDegreeOfParallelism` (2 по умолчанию),
  дедупликацией общих artifacts, cancellation, timeout, retry только идемпотентных задач и частичными
  ошибками. SOLIDWORKS не вызывается из preparation workers.
- Добавлен `BridgePreparedGeometryArtifact` и store с проверкой fingerprints/версии/provenance.
- `BridgeIncrementalSyncPlanner` расширен `artifactFingerprint` (content SHA-256) для shared artifacts.
- Apply выполняет preparation phase до первой CAD-мутации; цикл/неполная подготовка блокируют Apply.
- Smoke CLI: `--sync-dependencies`, `--sync-prepare`, `--sync-preparation-status`,
  `--sync-preparation-list`, `--sync-preparation-validate` (без SOLIDWORKS).
- Добавлены 23 regression-теста и 1 synthetic benchmark.
- Обновлены `.agent/DECISIONS.md` (D-027 п.15) и `.agent/ARCHITECTURE.md` (§9.13).

### Не сделано / вне scope

- CAD runtime smoke/benchmark, deployment и реальные recovery actions не выполнялись.
- Журнал/checkpoint расширены preparation manifest fingerprint в существующем поле; отдельные
  preparation-события journal не добавлялись (см. риски).
- `source` не менялся; PR не мерджился.
- Незатреканные отчёты `BRIDGE-000039…000077` не трогались.

## 2. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000078-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeGeometryPreparation.cs` (новый)
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncDependencyGraph.cs` (новый)
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeIncrementalSyncPlanner.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncApplyService.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeDependencyPreparationTests.cs` (новый, 23 теста)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgePreparationBenchmarkTests.cs` (новый, benchmark)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncExecutionJournalTests.cs`
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`

## 3. Принятые решения и обоснование

- **Две фазы.** Preparation — параллельная, pure, без SOLIDWORKS; CAD execution — последовательная
  через существующий сервис.
- **Graph как gate.** Цикл/отсутствующая зависимость/непроверенная identity блокируют CAD-операции.
- **Shared artifacts по content hash.** Одинаковый STEP artifact подготавливается один раз, но не
  означает одинаковую identity компонентов.
- **Retry только идемпотентных.** Неидемпотентная задача не повторяется.
- **Apply блокируется при неполной подготовке.**

## 4. Неподтверждённые вопросы и риски

- **Требуется реальный CAD smoke.** Code-level тесты используют fake preparation executor.
- **Зависимость стека PR.** Ветка основана на `5b1bdfb` (BRIDGE-000077). Порядок merge: #33 → … →
  BRIDGE-000077 → BRIDGE-000078.
- **Preparation journal events.** Добавление отдельных preparation-событий в journal/checkpoint
  ограничено manifest fingerprint в существующем поле; полная event-модель — возможное расширение.
- **Реальная STEP-обработка.** Default preparation executor — safe metadata-only preparation; реальный
  STEP pipeline остаётся вне scope.

## 5. Проверки

### Среда

- Windows, workspace `D:\Git\Projects\EcadMcadBridge`.
- .NET SDK `10.0.404`
- Ветка: `agent/BRIDGE-000078-dependency-prep` (от `5b1bdfb`)

### Build / Test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 742 passed, 0 failed:
  - Core.Tests — 229;
  - Altium.Tests — 249;
  - SOLIDWORKS.Tests — 264 (из них BridgeDependencyPreparationTests — 23, benchmark — 1).

### Synthetic performance benchmark

- 8 fake preparation tasks, 20 ms each, `MaxDegreeOfParallelism = 4`:
  - sequential (`MaxDegree = 1`): **247.0 ms**;
  - parallel (`MaxDegree = 4`): **62.5 ms**;
  - effective parallelism: 4.
- Измерение относится к fake-нагрузке, не к CAD/STEP-обработке.

### Smoke

- Реальный CAD smoke/benchmark **не выполнялся** (нет разрешения оператора).

## 6. Commit SHA и PR

- Commit: `ec737bd` (`BRIDGE-000078: add dependency graph and parallel preparation`)
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/42
- Dependency: ветка основана на `5b1bdfb` (BRIDGE-000077). Порядок merge: #33 → … → BRIDGE-000077 → BRIDGE-000078.

## 7. История изменений

- 2026-12-01: реализация BRIDGE-000078 (dependency graph, registry, parallel preparation, apply gate, CLI, 23 tests + benchmark) — `ec737bd`.
- 2026-12-01: PR #42 создан; commit SHA и URL добавлены в отчёт.
