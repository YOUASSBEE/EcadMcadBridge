---
id: BRIDGE-000080
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T06:30:00+03:00
updated: 2026-12-01T06:30:00+03:00
base: agent/BRIDGE-000079-e2e-component-sync
branch: agent/BRIDGE-000080-step-geometry-pipeline
commit: 248ba16
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/44
related: [BRIDGE-000080, BRIDGE-000079, BRIDGE-000078]
---

## 1. Итог

### Сделано

- Ветка `agent/BRIDGE-000080-step-geometry-pipeline` создана от `12711a2` (BRIDGE-000079 report commit;
  содержит PR #33–43 dependency commits и BRIDGE-000073…079). `source` не менялся.
- Реализован `StepGeometryPreparationPipeline` и изолированный `IStepGeometryParser`.
- Реализован `StepStructuralParser` (ISO-10303-21): envelope, FILE_SCHEMA/редакция, сущности и ссылки,
  единицы длины, manifold bodies, cartesian points, bounding box (mm), body count, representation types.
- Пайплайн: нормализация STEP, SHA-256 source/prepared, geometry fingerprint, атомарная запись контента и
  metadata, проверка SHA повторным чтением, provenance и версия пайплайна.
- `BridgePreparedGeometryArtifact` расширен source/prepared SHA, kernel identity/version, schema, units,
  body count, bounding box, validation status; store хранит `.step` контент и проверяет его SHA.
- Apply и `--sync-prepare` используют STEP pipeline как preparation executor; metadata-only больше не
  считается успешной подготовкой для Apply.
- Planner/dependency graph передают source path артефакта в preparation task.
- Добавлены 16 тестов STEP pipeline; общий тестовый package-fixture переведён на валидный STEP.
- Обновлены `.agent/DECISIONS.md` (D-027 п.17) и `.agent/ARCHITECTURE.md` (§9.15).

### Не сделано / вне scope

- Полная B-rep топологическая/watertight валидация требует геометрического ядра, которого нет в
  зависимостях репозитория; adapter contract реализован, зависимость не добавлена.
- Реальный SOLIDWORKS import/apply и CAD runtime smoke не выполнялись.
- `source` не менялся; PR не мерджился.
- Незатреканные отчёты `BRIDGE-000039…000079` не трогались.

## 2. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000080-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/StepGeometryPipeline.cs` (новый)
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeGeometryPreparation.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeIncrementalSyncPlanner.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncDependencyGraph.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncApplyService.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/StepTestFixtures.cs` (новый)
- `tests/EcadMcadBridge.SolidWorks.Tests/StepGeometryPipelineTests.cs` (новый, 16 тестов)
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncServiceTests.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncApplyTests.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncExecutionJournalTests.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeDependencyPreparationTests.cs`
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`

## 3. Parser / kernel и лицензия

- Выбран **in-repository structural STEP parser** (`StepStructuralParser`) без внешних зависимостей.
  Он выполняет реальный разбор ISO-10303-21, проверку схемы/сущностей/ссылок/единиц/тел/точек и
  извлекает bbox и body count, но не выполняет B-rep топологическую/watertight валидацию.
- Полноценный геометрический kernel (например, OpenCascade) не добавлен: нативные CAD-библиотеки
  нельзя коммитить, а внешняя зависимость с неясной лицензией/размером не добавлялась. Adapter contract
  (`IStepGeometryParser`) позволяет подключить kernel без изменения пайплайна и Apply.
- Лицензия: реализация — код проекта; сторонние STEP-библиотеки не добавлялись.

## 4. Реальные STEP fixtures

- `StepTestFixtures.OneBody` — валидный AP214 STEP с одним `MANIFOLD_SOLID_BREP`, mm, тремя точками.
- `StepTestFixtures.TwoBodies` — два тела.
- `Empty`, `Corrupt`, `UnsupportedSchema`, `MissingUnits`, `NoBodies` — негативные fixtures.
- Fixtures созданы в рамках проекта, не являются пользовательскими или сторонними проприетарными
  данными и не добавляют бинарные CAD-артефакты.

## 5. Результаты геометрической валидации

- Валидный один/два body STEP: распознаны schema AP214, units `mm`, body count 1/2, bounding box.
- Пустой/повреждённый/неподдерживаемая schema/без units/без bodies STEP: отклонены с конкретной ошибкой.
- Подготовленный артефакт: SHA-256 source/prepared совпадают после повторного чтения; reuse при
  неизменном источнике; изменённый STEP даёт новый artifact/fingerprint.
- Apply с недоступным/непровалидированным STEP: `PreparationIncomplete`, CAD не вызывается.

## 6. Проверки

### Среда

- Windows, workspace `D:\Git\Projects\EcadMcadBridge`.
- .NET SDK `10.0.404`
- Ветка: `agent/BRIDGE-000080-step-geometry-pipeline` (от `12711a2`)

### Build / Test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 769 passed, 0 failed:
  - Core.Tests — 229;
  - Altium.Tests — 249;
  - SOLIDWORKS.Tests — 291 (из них `StepGeometryPipelineTests` — 16 и полная регрессия 073–079).

### Smoke

- Реальный CAD smoke **не выполнялся** (нет разрешения оператора).

## 7. Commit SHA и PR

- Commit: `248ba16` (`BRIDGE-000080: add real STEP geometry preparation pipeline`)
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/44
- Dependency: ветка основана на `12711a2` (BRIDGE-000079). Порядок merge: #33 → … → BRIDGE-000079 → BRIDGE-000080.

## 8. История изменений

- 2026-12-01: реализация BRIDGE-000080 (STEP pipeline, parser adapter, prepared artifact content, 16 tests, docs) — `248ba16`.
- 2026-12-01: PR #44 создан; commit SHA и URL добавлены в отчёт.
