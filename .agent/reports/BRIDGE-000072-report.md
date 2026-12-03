---
id: BRIDGE-000072
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T20:00:00+03:00
updated: 2026-11-30T20:00:00+03:00
base: source
branch: agent/BRIDGE-000072-sync-preview
commit: 158ff59
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/36
related: [BRIDGE-000072, BRIDGE-000071, BRIDGE-000070, BRIDGE-000069, BRIDGE-000068]
---

## 1. Итог

### Сделано

- Создана ветка `agent/BRIDGE-000072-sync-preview` от `agent/BRIDGE-000071-diagnostics`; коммиты PR #33/#34/#35 и BRIDGE-000071 сохранены без дублирования.
- Добавлен read-only `BridgeSyncPreviewService` — операторский preview повторной синхронизации поверх существующего `SolidWorksAssemblySyncPlanner`. Новый планировщик, новые правила identity и новые действия не введены.
- Preview загружает/проверяет exchange package, import plan и полный placement inventory, читает side-car, принимает live inventory существующей сборки, вызывает существующий `BridgeSyncDiagnosticsService` для проверки confirmed baseline/change tracking и существующий deterministic planner, после чего возвращает полный per-occurrence план с blocked/warning reasons.
- Per-occurrence отчёт показывает доказанные `ComponentId + BodyOrdinal`, designator, occurrence, текущее состояние, целевое состояние пакета, ownership, planned action, placement preservation/change, geometry change, `willChangeAssembly` и список причин.
- Summary содержит package ID, confirmed sync/package, inventory verification status, action counts (`Preserve`, `Reactivate`, `ReplaceGeometry`, `Add`, `MarkStale`, `Conflict`), unresolved identity, blocking reasons, warnings и `canApply`.
- `canApply=true` возможно только при полном package inventory, проверенном live inventory/baseline, корректном side-car без незавершённой операции и отсутствии blocking conflicts. Недостаток доказательства всегда даёт конкретную причину.
- smoke CLI расширен read-only режимом `--sync-preview <existing.SLDASM> --package <package-path>`; режим не комбинируется с импортом, repeat sync, recovery, placement, history или diagnose и не открывает PCB.
- JSON/console smoke-отчёт содержит UTC timestamp, assembly/package paths, package ID, confirmed sync/package, inventory status, все действия, summary counts, blocking reasons, warnings, `canApply` и итоговую причину.
- Добавлены 10 regression-тестов: unchanged assembly, geometry change, placement change, component add, component removal, identity conflict, incomplete inventory, missing live baseline, missing confirmed baseline, repeatability + no mutation.
- Обновлены `.agent/DECISIONS.md` (D-027 п.9) и `.agent/ARCHITECTURE.md` (§9.7).

### Не сделано / вне scope

- Реальный CAD smoke не выполнялся: нет отдельного разрешения на запуск/деплой SOLIDWORKS и подготовку реальной bridge-сборки.
- PR #33/#34/#35 и BRIDGE-000071 не мерджились и не изменялись.
- Production Bottom/Native/External placement, recovery activation и reverse sync не активировались; D-027 остаётся `Proposed`.
- `.agent/tasks/BRIDGE-000072*.md` не найден — scope определён запросом оператора.
- Незатреканные отчёты `BRIDGE-000039-report.md`…`BRIDGE-000071-report.md` не трогались.

## 2. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000072-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncPreviewService.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncPreviewTests.cs`
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`

## 3. Принятые решения и обоснование

- **Один planner.** Preview вызывает `SolidWorksAssemblySyncPlanner.Build` и показывает его действия; отдельного планировщика нет. Это исключает расхождение между preview и реальной повторной синхронизацией.
- **Identity только из доказательства.** Для unrecorded occurrence `ComponentId`/`BodyOrdinal` остаются `null`. Filename/checksum/Pattern/UniqueID не используются как identity; несовпадение occurrence name с deterministic Bridge name помечается как `unproven`.
- **Fail-closed.** Полный inventory пакета, live inventory/baseline, читаемый side-car и отсутствие незавершённой операции — обязательные условия `canApply`. Ошибки package/import/planner/inventory становятся блокерами с кодами `EMB-PREVIEW-001…009`.
- **Read-only smoke.** `--sync-preview` разбирается до CAD mutation paths и не пишет state. Если SOLIDWORKS недоступен, создаётся отчёт с `inventoryVerified=false`, `canApply=false` и причиной, без попытки открыть или изменить сборку.
- **Совместимость действий.** Внутри планера сохраняется `Reactivate` как уже существующее действие; summary и CLI явно показывают все действия, включая requested set.
- **Границы не менялись.** SDK/TFM/зависимости не добавлялись; PCB не открывается.

## 4. Неподтверждённые вопросы и риски

- **Требуется реальный CAD smoke.** Code-level tests подтверждают отсутствие мутаций assembly/side-car и корректность planner-driven preview; поведение live reader на реальной SOLIDWORKS-сборке требует отдельного разрешения оператора.
- **Зависимость от стека PR.** BRIDGE-000072 построен поверх BRIDGE-000071 и cherry-pick code baseline PR #33/#34/#35. Перед merge необходимо соблюсти порядок: #33 → #34 → #35 → BRIDGE-000071 → BRIDGE-000072 (или эквивалентный rebase).
- **Отчёт smoke пишется в result path.** Это файл отчёта инструмента, а не side-car; assembly и `.bridge-sync.json` не изменяются.

## 5. Проверки

### Среда

- Windows, workspace `D:\Git\Projects\EcadMcadBridge`
- .NET SDK `10.0.404`
- Git `2.55.0.windows.5`
- Ветка: `agent/BRIDGE-000072-sync-preview` (от `agent/BRIDGE-000071-diagnostics`)

### Build / Test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 641 passed, 0 failed:
  - Core.Tests — 229;
  - Altium.Tests — 249;
  - SOLIDWORKS.Tests — 163 (из них BridgeSyncPreviewTests — 10).
- `git diff --check` — см. финальное обновление отчёта после commit.

### Smoke

- Реальный CAD smoke **не выполнялся** (нет разрешения на запуск SOLIDWORKS/deploy). Вместо него выполнены read-only service/fake-inventory tests, включая проверку отсутствия изменений assembly bytes/mtime и side-car bytes/mtime.

## 6. Commit SHA и PR

- Commit: `158ff59` (`BRIDGE-000072: add read-only sync preview and CLI`)
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/36

## 7. История изменений

- 2026-11-30: первая реализация BRIDGE-000072 на базе BRIDGE-000071 (`158ff59`).
- 2026-11-30: добавлены URL PR #36 и commit SHA в отчёт.
