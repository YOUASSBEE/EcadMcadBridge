---
id: BRIDGE-000064
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T11:31:45+03:00
updated: 2026-11-30T11:35:00+03:00
base: source
branch: agent/BRIDGE-000064-repeat-sync
commit: 7b2b6453331c7345a4dc9a32bfb8d49184cd5d0c
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/33
related: [BRIDGE-000035, BRIDGE-000058, BRIDGE-000063, D-010, D-022, D-025]
task_file: absent
runtime_cad_smoke: false
---

# BRIDGE-000064 — Repeat import into an existing SOLIDWORKS bridge assembly

## 1. Итог

Реализован code contract повторного импорта обновлённого Exchange Package в уже существующую
Bridge-сборку SOLIDWORKS без её пересоздания:

- `SolidWorksAssemblySyncService` открывает существующую `.SLDASM`, сравнивает её с локальным
  Bridge-state, применяет только безопасные изменения и сохраняет сборку на месте.
- `SolidWorksAssemblySyncPlanner` вычисляет действия до любого CAD-изменения: `Preserve`,
  `ReplaceGeometry`, `Add`, `MarkStale`, `Conflict`. Любая неоднозначность или изменение
  пользовательским состоянием блокирует применение до первого изменяющего CAD-вызова.
- `BridgeAssemblyState` / `BridgeAssemblyStateStore` фиксируют Bridge-владение occurrence:
  имя occurrence, часть геометрии и применённую матрицу. Файл состояния — side-car рядом со
  сборкой (`.bridge-sync.json`), вне Git runtime-данных.
- Первичное создание Top assembly теперь записывает bridge-state и имена occurrence;
  state пишется только при успешной сборке.
- Smoke harness получил режим `--repeat-sync <existing.SLDASM>` и печатает операторский
  статус: `updated`, `added`, `stale`, `skipped`, `conflicts`, `warnings`.

Не сделано: реальный CAD smoke, production UI/Add-in команда, reverse sync, Bottom/Native/External
placement, удаление компонентов, изменение Altium export workflow и изменение `.PcbDoc`.
Файл задачи `.agent/tasks/BRIDGE-000064.md` в репозитории отсутствует; scope взят из постановки
Оператора.

## 2. Изменённые файлы

### Новые

- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeAssemblyState.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncPlanner.cs`
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncPlannerTests.cs`
- `.agent/reports/BRIDGE-000064-report.md`

### Изменённые

- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksPlacedAssemblyService.cs`
  — детерминированные имена occurrence/board, запись bridge-state только после успеха.
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`
  — режим `--repeat-sync`, отчёт и консольный статус.
- `.agent/SDK_API_LEDGER.md`
  — S-019 `IComponent2.ReplaceReference`, S-020 `IComponent2.Name2`, S-021 `IModelDoc2.Save3`
  с пометкой, что CAD-поведение не проверялось.

## 3. Принятые решения и обоснование

1. **Идентичность.** Не используется filename, Pattern, checksum, PackageSpecificHash,
   `sourceUniqueId`, raw `UniqueID` или designator как стабильная идентичность. Повторное
   сопоставление идёт только по явно сохранённому Bridge-ownership ключу
   `ComponentId + BodyOrdinal + occurrence name`, который был записан этим же Bridge при
   создании сборки. Это не повышает `ComponentId` до стабильной library identity (D-010 остаётся
   Proposed).
2. **Fail closed при ECO-неоднозначности.** Если пакет одновременно содержит новые ключи и
   ключи, отсутствующие в пакете из state, операция отвергается (`SW-SYNC-013`) до CAD-изменений.
   Это предотвращает «add + stale» вместо корректного обновления при изменении нумерации ID.
3. **Защита пользовательских изменений.** Перед мутацией проверяются имя occurrence, путь part,
   матрица и `Active`-статус из state. Расхождение даёт `Conflict`/ошибку; `ReplaceReference`
   дополнительно проверяется повторным `GetPathName()`. Никаких delete/unfix/override вызовов нет.
4. **Удалённые компоненты.** Меньше не удаляются: occurrence остаётся в сборке, получает
   `MarkStale` в state и статус `completed_with_stale` в результате.
5. **Геометрия.** При неизменной части occurrence сохраняется без записи трансформа; при
   изменённой части заменяется ссылка, а bridge-owned placement сохраняется. Изменение board part
   блокируется: board в repeat import не заменяется.
6. **Top-only.** Повторный импорт использует существующий `SolidWorksPlacementRequestBuilder` и не
   активирует Bottom, projection mismatch, Native/External или reverse sync.
7. **Архитектура.** Новые классы остаются в `EcadMcadBridge.SolidWorks`; Core, Altium, Add-in host,
   export workflow, D-023/D-024 и границы компонентов не изменены. Новый ADR не потребовался:
   это расширение backend/smoke внутри существующей границы.

## 4. Неподтверждённые вопросы и риски

- **Cross-package стабильность `ComponentId` не доказана.** D-010 Proposed; при ECO, который
  меняет ключи, повторный импорт остановится как неоднозначный вместо угадывания соответствия.
  Это намеренный fail-closed режим, но требует операторского решения для production identity.
- **CAD smoke не выполнялся.** Сигнатуры `ReplaceReference`, `Name2`, `Save3` подтверждены
  метаданными interop 34.3.2.3; поведение в реальном SOLIDWORKS 2026 SP3.2 не проверялось.
- Ограничения длины/уникальности `Name2` в CAD-хосте не измерялись.
- Реальный `--repeat-sync` прогон требует подготовленного пакета, исходной bridge-сборки с
  `.bridge-sync.json` и авторизации запуска SOLIDWORKS; в рамках задачи это не выполнялось.
- Smoke harness не является production UI: режим добавлен как диагностический PR-ready entry point,
  не как зарегистрированная Altium/SOLIDWORKS Add-in команда.

## 5. Проверки

| Проверка | Результат |
|---|---|
| `dotnet build EcadMcadBridge.sln -c Release --no-restore` | Успешно, 0 предупреждений, 0 ошибок |
| `dotnet test EcadMcadBridge.sln -c Release --no-build` | Успешно: Core 229, Altium 249, SolidWorks 103 (итого 581), провалов 0 |
| `git diff --check` | Чисто |
| CAD smoke | Не выполнялся: нет авторизованного runtime-прогона и подготовленной bridge-сборки |
| PCB/registry/установка/merge | Не выполнялись |
| Секреты/DLL/данные заказчика | Не добавлялись |

Среда: SOLIDWORKS interop 34.3.2.3 (метаданные), .NET 10 / `net10.0-windows`, ветка
`agent/BRIDGE-000064-repeat-sync` от `source` (`0549a80`).

## 6. Commit и PR

- Implementation commit: `7b2b6453331c7345a4dc9a32bfb8d49184cd5d0c`
- PR head before report-only commit: `d0075855fb86a4db278072e72302303aee8596fe`
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/33
- Merge: не выполнялось; PR ожидает проверки.

## 7. История изменений

1. Первоначальная реализация: state file, planner, sync service, smoke mode, тесты, ledger.
2. Усиление fail-closed: одновременные новые/отсутствующие ключи, stale/designator mismatch,
   зафиксированная occurrence перед заменой геометрии.
3. State запись первичной сборки только после успешной верификации.
4. Push ветки, создание PR #33, фиксация PR URL и commit SHA в отчёте.
5. Post-review исправления BRIDGE-000066: полный inventory в smoke, exception boundary,
   reopen-проверка после save, детерминированное имя из state, reactivation stale, отказ от
   молчаливого игнорирования изменения placement. Подробности — в
   `.agent/reports/BRIDGE-000066-report.md`.
