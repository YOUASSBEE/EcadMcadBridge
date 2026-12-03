---
id: BRIDGE-000074
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T22:30:00+03:00
updated: 2026-11-30T22:30:00+03:00
base: agent/BRIDGE-000073-sync-apply
branch: agent/BRIDGE-000074-sync-apply-recovery
commit: d7f6711
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/38
related: [BRIDGE-000074, BRIDGE-000073, BRIDGE-000072, BRIDGE-000071]
---

## 1. Итог

### Сделано

- Создана ветка `agent/BRIDGE-000074-sync-apply-recovery` от коммита `e57b41f` (BRIDGE-000073 implementation,
  который содержит dependency commits PR #33–37 и source `0549a80`). `source` не менялся.
- Добавлен read-only `BridgeSyncReconciliationService` с классификацией `VerifiedApplied`, `NotApplied`,
  `PartiallyApplied`, `Conflict`, `Unverifiable`. Reconciliation не сохраняет сборку, не меняет CAD-объекты,
  transforms или side-car и не исправляет повреждённое состояние автоматически.
- Классификация использует только `ComponentId`/`BodyOrdinal` и planner-выведенный occurrence name;
  filename/Pattern/checksum/непроверенный instance ID не заменяют identity. Недоступный live inventory даёт
  `Unverifiable`, неожидаемые/непроверенные occurrence — `Conflict`; `VerifiedApplied` невозможен без
  подтверждённых live inventory и identity.
- Добавлены явные recovery actions: `ConfirmApplied` (только при `VerifiedApplied`) и `ConfirmNotApplied`
  (только при `NotApplied`). Оба проверяют preview ID, package ID/fingerprints и связь с незавершённой
  операцией; повторное подтверждение отклоняется с `AlreadyResolved`; ошибка записи — `StateWriteFailed`
  без сообщения об успехе. `PartiallyApplied`/`Conflict`/`Unverifiable` не компенсируются автоматически и
  не запускают повторный apply.
- Side-car расширен минимальными полями: `reconciliationStatus`, `resolvedPreviewId`, `resolutionAction`,
  `resolvedAtUtc`, `actualInventoryFingerprint`, `reconciliationReason`. Подтверждённые history-записи не
  изменяются; решение оператора записывается новой записью, side-car пишется атомарно.
- Smoke CLI расширен режимами `--sync-reconcile`, `--sync-confirm-applied`, `--sync-confirm-not-applied`
  (каждый требует `--preview <preview-json>`). Отчёт содержит preview/package ID, статус, expected/actual
  inventory, классифицированные изменения, fingerprints, blockers/warnings/reasons, recovery actions и
  признак подтверждённого фактического состояния. Отчёт пишется в уникальный `reconcile-<guid>.json` в
  каталоге диагностики BRIDGE и не перезаписывает предыдущие отчёты.
- Добавлены 13 regression-тестов: полностью применённый preview, apply не выполнялся, частичное
  выполнение, неожидаемые изменения, недоступный live inventory, неподтверждённая identity, изменившийся
  package/preview, неизвестная schema side-car, confirm-applied не при `VerifiedApplied`,
  confirm-not-applied не при `NotApplied`, повторное подтверждение, сбой атомарной записи и отсутствие
  мутаций при read-only reconcile.
- Обновлены `.agent/DECISIONS.md` (D-027 п.11) и `.agent/ARCHITECTURE.md` (§9.9).

### Не сделано / вне scope

- Реальный CAD runtime smoke, deployment и реальные recovery actions не выполнялись: требуется отдельное
  разрешение оператора.
- `source` не менялся; PR не создавался и не мерджился в рамках этой работы (см. раздел 6).
- Production Bottom/Native/External placement, recovery activation и reverse sync не активировались;
  D-027 остаётся `Proposed`.
- Незатреканные отчёты `BRIDGE-000039…000073` не трогались.

## 2. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000074-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeAssemblyState.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncReconciliationService.cs` (новый)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncReconciliationTests.cs` (новый, 13 тестов)
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`

## 3. Принятые решения и обоснование

- **Dependency commit, не PR merge.** Ветка создана от `e57b41f` (BRIDGE-000073 implementation), потому что
  `source@0549a80` ещё не содержит code baseline PR #33–37. Это отдельный dependency commit, а не merge.
- **Read-only по умолчанию.** `Reconcile` только читает side-car/package/live inventory и возвращает
  классификацию; никаких CAD/state-мутаций нет.
- **Строгая классификация.** `VerifiedApplied` требует подтверждённого live inventory и identity;
  недостаток данных даёт `Unverifiable`, неожидаемые изменения — `Conflict`.
- **Confirm только по доказанному статусу.** `ConfirmApplied` разрешён только при `VerifiedApplied`,
  `ConfirmNotApplied` — только при `NotApplied`; остальные статусы требуют ручного разбора. Повторное
  подтверждение идемпотентно отклоняется с `AlreadyResolved`.
- **Атомарная запись.** Side-car пишется через существующий atomic `BridgeAssemblyStateStore.Write`;
  при исключении подтверждение не считается успешным.

## 4. Неподтверждённые вопросы и риски

- **Требуется реальный CAD smoke.** Code-level тесты используют fake inventory; поведение live reader и
  реальные recovery actions требуют отдельного разрешения оператора.
- **Зависимость от стека PR.** Ветка построена поверх BRIDGE-000073 (`e57b41f`); перед merge нужен порядок
  #33 → #34 → #35 → #36 → #37 → BRIDGE-000074 (или эквивалентный rebase).
- **Классификация частичного применения** оценивает отражение действий preview по live occurrence; сложные
  multi-body/board сценарии остаются за code-level contract.

## 5. Проверки

### Среда

- Windows, workspace `D:\Git\Projects\EcadMcadBridge`.
- .NET SDK `10.0.404`
- Ветка: `agent/BRIDGE-000074-sync-apply-recovery` (от `e57b41f`)

### Build / Test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 664 passed, 0 failed:
  - Core.Tests — 229;
  - Altium.Tests — 249;
  - SOLIDWORKS.Tests — 186 (из них BridgeSyncReconciliationTests — 13).

### Smoke

- Реальный CAD smoke **не выполнялся** (нет разрешения на запуск SOLIDWORKS/deploy).

## 6. Commit SHA и PR

- Commit: `d7f6711` (`BRIDGE-000074: add sync apply reconciliation and recovery`)
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/38
- Dependency: ветка основана на `e57b41f` (BRIDGE-000073 implementation; содержит dependency commits PR #33–37). Перед merge нужен порядок #33 → #34 → #35 → #36 → #37 → BRIDGE-000074.

## 7. История изменений

- 2026-11-30: реализация BRIDGE-000074 (reconciliation service, recovery actions, CLI, 13 tests) — `d7f6711`.
- 2026-11-30: PR #38 создан; commit SHA и URL добавлены в отчёт.
