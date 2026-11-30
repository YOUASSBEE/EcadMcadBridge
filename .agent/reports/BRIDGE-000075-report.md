---
id: BRIDGE-000075
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T23:30:00+03:00
updated: 2026-11-30T23:30:00+03:00
base: agent/BRIDGE-000074-sync-apply-recovery
branch: agent/BRIDGE-000075-sync-execution-journal
commit: 65b028e
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/39
related: [BRIDGE-000075, BRIDGE-000074, BRIDGE-000073, BRIDGE-000072]
---

## 1. Итог

### Сделано

- Ветка `agent/BRIDGE-000075-sync-execution-journal` создана от `9ced8e9` (BRIDGE-000074 report
  commit; содержит PR #33–37 dependency commits и BRIDGE-000073/074). `source` не менялся.
- Добавлен `BridgeSyncExecutionJournal` (модель, store, service): операция с `executionId`, `previewId`,
  `packageId`, schema version, creation timestamp, статусом, шагами и итоговым статусом/причиной.
- Шаги: уникальный `stepId`, монотонный `ordinal`, тип `Add/Remove/Replace/Transform/Save/Reopen/Verify`,
  доказанная identity (`ComponentId`/`BodyOrdinal`), ожидаемое состояние до/после, время начала/завершения,
  результат `Started/Completed/Failed/Uncertain/Skipped`, ошибка/диагностика.
- Хранение: отдельный каталог `%TEMP%/EcadMcadBridge/journals`, один файл на execution. Абсолютный путь
  сборки не хранится — только SHA-256 `assemblyKey` и имя файла. Запись атомарная (temp + move); чтение
  проверяет schema/version, JSON, уникальность `stepId`, монотонность `ordinal`, связь
  `executionId`/`previewId`/`packageId`.
- Интеграция с `BridgeSyncApplyService`: журнал создаётся и шаги переводятся в `Started` до CAD-мутации;
  ошибка записи до мутации блокирует apply (`JournalWriteFailed`), после мутации даёт `Uncertain`;
  `Save`/`Reopen`/`Verify` записываются отдельными шагами по результату sync service; операция становится
  `Verified` только после успешной проверки. Повторный apply с завершённым preview не создаёт нового
  execution. Подтверждённое состояние обновляется только существующим sync service после верификации.
- Reconciliation расширен evidence: `LastCompletedStep`, `FirstUncertainStep`, `ExecutionJournalStatus`,
  `ExecutionJournalConsistent`, `RecoveryEvidence`; журнал — дополнительное evidence, при расхождении с
  live inventory результат `Conflict`/`Unverifiable`.
- Smoke CLI: `--sync-journal <execution-id>`, `--sync-journal-list <existing.SLDASM>` (без подключения к
  CAD), `--sync-reconcile` дополняет отчёт сведениями журнала.
- Добавлены 15 regression-тестов журнала (успешный apply, preflight без журнала, прерывание после
  Started, ошибка между шагами, Save/Reopen/Verify ошибки, отказ записи до мутации, повреждённый журнал,
  неизвестная schema, duplicate stepId, несовпадение executionId, повторный completed preview,
  расхождение journal/live inventory, отсутствие мутаций при чтении, пустой каталог).
- Обновлены `.agent/DECISIONS.md` (D-027 п.12) и `.agent/ARCHITECTURE.md` (§9.10).

### Не сделано / вне scope

- CAD runtime smoke, deployment и реальные recovery actions не выполнялись (нужно отдельное разрешение).
- `source` не менялся; PR не мерджился.
- Незатреканные отчёты `BRIDGE-000039…000074` не трогались.

## 2. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000075-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncApplyService.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncExecutionJournal.cs` (новый)
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncReconciliationService.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncExecutionJournalTests.cs` (новый, 15 тестов)
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`

## 3. Принятые решения и обоснование

- **Отдельное хранилище.** Журнал не смешивается с confirmed sync state; связь только через
  `executionId`/`previewId` (D-027).
- **Атомарная запись и валидация.** Каждый переход пишется отдельным атомарным файлом; повреждённый или
  неизвестный журнал отклоняется, а не «исправляется».
- **Started ≠ Completed.** Шаг `Started`/`Uncertain` никогда не считается завершённым; reconciliation
  получает `FirstUncertainStep`/`LastCompletedStep`.
- **Write-before-mutation.** Ошибка журнала до мутации блокирует apply; ошибка после мутации даёт
  `Uncertain` и не превращается в success.
- **Journal как evidence, не доказательство.** Классификация reconciliation опирается на live inventory;
  журнал может только ужесточить результат до `Conflict`.

## 4. Неподтверждённые вопросы и риски

- **Требуется реальный CAD smoke.** Code-level тесты используют fake inventory/sync result; фактическое
  поведение live reader и реальных recovery actions требует разрешения оператора.
- **Зависимость стека PR.** Ветка основана на `9ced8e9` (BRIDGE-000074). Порядок merge: #33 → #34 → #35 →
  #36 → #37 → BRIDGE-000074 → BRIDGE-000075.
- **Гранулярность шагов.** Apply-интеграция журналирует шаги на уровне preview actions + Save/Reopen/Verify;
  более тонкая per-occurrence телеметрия внутри sync service не добавлялась, чтобы не менять архитектуру.

## 5. Проверки

### Среда

- Windows, workspace `D:\Git\Projects\EcadMcadBridge`.
- .NET SDK `10.0.404`
- Ветка: `agent/BRIDGE-000075-sync-execution-journal` (от `9ced8e9`)

### Build / Test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 679 passed, 0 failed:
  - Core.Tests — 229;
  - Altium.Tests — 249;
  - SOLIDWORKS.Tests — 201 (из них BridgeSyncExecutionJournalTests — 15).

### Smoke

- Реальный CAD smoke **не выполнялся** (нет разрешения на запуск SOLIDWORKS/deploy).

## 6. Commit SHA и PR

- Commit: `65b028e` (`BRIDGE-000075: add durable sync apply execution journal`)
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/39
- Dependency: ветка основана на `9ced8e9` (BRIDGE-000074). Порядок merge: #33 → #34 → #35 → #36 → #37 → BRIDGE-000074 → BRIDGE-000075.

## 7. История изменений

- 2026-11-30: реализация BRIDGE-000075 (execution journal, apply/reconciliation integration, CLI, 15 tests) — `65b028e`.
- 2026-11-30: PR #39 создан; commit SHA и URL добавлены в отчёт.
