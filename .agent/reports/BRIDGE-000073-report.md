---
id: BRIDGE-000073
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T21:30:00+03:00
updated: 2026-11-30T21:30:00+03:00
base: source
branch: agent/BRIDGE-000073-sync-apply
commit: eb26cfd
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/37
related: [BRIDGE-000073, BRIDGE-000072, BRIDGE-000071, BRIDGE-000070]
---

## 1. Итог

### Сделано

- Создана ветка `agent/BRIDGE-000073-sync-apply` от `source` с зависимостями PR #33/#34/#35 и code baseline BRIDGE-000071/BRIDGE-000072 (`cf9d457` на момент реализации).
- Добавлен read-only loader/apply сервис `BridgeSyncApplyService`: строгая загрузка сохранённого preview
  (`ecad-mcad-bridge/solidworks-sync-preview`, schema version `1.0.0`, planner version `1.0.0`, preview id,
  package/inventory/ownership/plan fingerprints, summary, timestamp), read-only preflight и применение
  через существующий `SolidWorksAssemblySyncService` без нового mutation engine.
- Preview persistence (`BridgeSyncPreviewReport`) расширен fingerprint-ами и inventory/ownership записями;
  side-car `BridgeAssemblyState` получил необязательное поле `appliedPreviewId` (state schema `1.1.0`).
- Smoke CLI расширен режимом `--sync-apply <existing.SLDASM> --preview <preview-json>`; результат пишется в
  `smoke-result.json`, вывод содержит preview ID, package ID, применённые действия, verified result,
  conflicts, warnings, blocking reasons и статус `Applied`, `Verified`, `Rejected` или `Uncertain`.
- Обновлены `.agent/DECISIONS.md` (D-027 п.10) и `.agent/ARCHITECTURE.md` (§9.8).

### Не сделано / вне scope

- Реальный CAD smoke не выполнялся: нет отдельного разрешения на запуск/деплой SOLIDWORKS и подготовку
  реальной bridge-сборки.
- PR #33/#34/#35, BRIDGE-000071 и BRIDGE-000072 не изменялись и не мерджились.
- Production Bottom/Native/External placement, recovery activation и reverse sync не активировались; D-027
  остаётся `Proposed`.
- `.agent/tasks/BRIDGE-000073*.md` не найден — scope определён запросом оператора.

## 2. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000073-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeAssemblyState.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncApplyService.cs` (новый)
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncPreviewFingerprints.cs` (новый)
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncPreviewService.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncPlanner.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncApplyTests.cs` (новый, 10 тестов)
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`

## 3. Принятые решения и обоснование

- **Один mutation engine.** Apply переиспользует `SolidWorksAssemblySyncService`; параллельного пути
  применения нет, поэтому fail-closed проверки и save/reopen verification сохраняются без дублирования.
- **Fingerprint-based stale detection.** Preview хранит стабильные SHA-256 fingerprints (package id + файлы,
  live inventory, ownership, planner output) и preview id; preflight сравнивает их с текущим состоянием и
  отклоняет mismatch с `StalePreview` до любой CAD-мутации.
- **Повторное применение запрещено.** Side-car `appliedPreviewId` (state schema `1.1.0`) блокирует повтор
  применения уже подтверждённого preview (`AlreadyApplied`).
- **Fail-closed.** Apply требует `canApply=true`, отсутствие конфликтов, полный inventory, доказанную
  ownership, отсутствие незавершённой операции; неполный inventory блокирует применение.

## 4. Неподтверждённые вопросы и риски

- **Требуется реальный CAD smoke.** Code-level tests покрывают preflight/apply/rejection пути на fake
  inventory; поведение live reader и реальная save/reopen verification требуют отдельного разрешения
  оператора.
- **Зависимость от стека PR.** BRIDGE-000073 построен поверх cherry-picked code baseline PR #33/#34/#35 и
  BRIDGE-000071/BRIDGE-000072; перед merge необходимо соблюсти порядок: #33 → #34 → #35 → BRIDGE-000071 →
  BRIDGE-000072 → BRIDGE-000073 (или эквивалентный rebase).

## 5. Проверки

### Среда

- Windows, workspace `D:\Git\Projects\EcadMcadBridge`.
- .NET SDK `10.0.404`
- Git `2.55.0.windows.5`
- Ветка: `agent/BRIDGE-000073-sync-apply` (от `source@0549a80` + dependency commits)

### Build / Test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 651 passed, 0 failed:
  - Core.Tests — 229;
  - Altium.Tests — 249;
  - SOLIDWORKS.Tests — 173 (из них BridgeSyncApplyTests — 10; BridgeSyncPreviewTests — 10).
- `git diff --check` — выполнено после commit.

### Smoke

- Реальный CAD smoke **не выполнялся** (нет разрешения на запуск SOLIDWORKS/deploy). Code-level regression
  tests на fake inventory проверяют отсутствие state mutation при preflight rejection и повторное применение.

## 6. Commit SHA и PR

- Commit: `eb26cfd`
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/37

## 7. История изменений

- 2026-11-30: реализация BRIDGE-000073 (preview persistence, apply preflight, smoke `--sync-apply`, 10 regression tests).
- 2026-11-30: commit `e57b41f` — реализация.
- 2026-11-30: commit `eda9f6d` — финализация отчёта (commit SHA и PR URL).
- 2026-11-30: commit `153e6b3` — финальное обновление отчёта.
- 2026-11-30: commit `bc90374` — финальное обновление отчёта (Commit SHA и PR URL).
- 2026-11-30: commit `7951ba1` — финальное обновление отчёта (Commit SHA и PR URL).
- 2026-11-30: commit `a20484e` — финальное обновление отчёта (Commit SHA и PR URL).
- 2026-11-30: commit `ef34fa6` — финальное обновление отчёта (Commit SHA и PR URL).
- 2026-11-30: commit `9848217` — финальное обновление отчёта (Commit SHA и PR URL).
- 2026-11-30: commit `6b48c97` — финальное обновление отчёта (Commit SHA и PR URL).
- 2026-11-30: commit `6e5abc3` — финальное обновление отчёта (Commit SHA и PR URL).
- 2026-11-30: commit `eb26cfd` — финальное обновление отчёта (Commit SHA и PR URL).
