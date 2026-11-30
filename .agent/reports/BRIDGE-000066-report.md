---
id: BRIDGE-000066
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-11-30T12:01:15+03:00
updated: 2026-11-30T12:04:22+03:00
base: source
branch: agent/BRIDGE-000064-repeat-sync
commit: 44be75d0ea9adb3c56a1a98c52ecbb747f5597fb
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/33
related: [BRIDGE-000064, BRIDGE-000065, D-010, D-020, D-022, D-024]
task_file: absent
runtime_cad_smoke: false
---

# BRIDGE-000066 — Fix review findings for repeat synchronization (PR #33)

## 1. Итог

Все 16 замечаний `BRIDGE-000065` рассмотрены: 15 устранены кодом/документацией,
одно (RV-64-007) имеет смягчение и явно зафиксированный остаточный риск, который не является
дефектом текущего диагностического scope. PR #33 обновлён в той же ветке; новый отдельный PR не
создавался, `source` не изменялась, merge не выполнялся.

Главные исправления:

- `--repeat-sync` больше не создаёт новую placed assembly и не смешивает её отчёт с целевой
  сборкой; inventory всегда полный, фильтры `--designators`/`--max-components` явно запрещены.
- `SolidWorksAssemblySyncService.Sync` имеет единый exception boundary с закрытием зарегистрированных
  документов; все ветки после открытия сборки завершаются cleanup.
- После `Save3` сборка закрывается, повторно открывается и проверяется по количеству occurrence,
  именам, путям native part, матрицам и fixed-состоянию board до записи side-car и возврата успеха.
- State side-car проверяется на доступность записи до CAD-мутаций; при отказе записи после сохранения
  возвращается отдельный статус `state_update_required` с сохранёнными счётчиками применённых действий.
- Добавлены проверки детерминированного Bridge-имени, защита от уже открытой сборки по baseline
  путям и `AlreadyOpen`-warning, reactivation `Stale → Active`, отказ от молчаливого игнорирования
  изменения placement.

## 2. Статус всех замечаний BRIDGE-000065

| ID | Уровень | Статус | Что сделано / обоснование |
|---|---|---|---|
| RV-64-001 | High | fixed | Создание `SolidWorksPlacedAssemblyResult` выполняется только при `--placed-assembly`; подготовка occurrences/board отделена от `Create`. |
| RV-64-002 | High | fixed | Smoke использует полный inventory (`null`, `int.MaxValue`) и reject фильтры; сервис дополнительно проверяет `Requests.Count == SupportedBodyReferences` (`SW-SYNC-137`). |
| RV-64-003 | High | fixed | Весь workflow после baseline в `try/catch`; исключение даёт `SW-SYNC-136`, вызывает cleanup и возвращает `Failure`, а не уходит наружу. |
| RV-64-004 | High | fixed | После save — close/reopen и `VerifyPersistedState`; успех требует совпадения и `CleanupStatus=Verified`. |
| RV-64-005 | High | fixed (mitigation) | Preflight записи state до мутаций, явный статус `state_update_required`, сохранение `updated/added/stale/skipped/conflicts`. Pending-протокол владения не вводится: это изменение контракта и требует отдельного решения/ADR. |
| RV-64-006 | Medium | fixed | Planner отвергает имя, не равное `BuildOccurrenceName(ComponentId, BodyOrdinal)` (`SW-SYNC-017`), и коллизию с именем board; имя new occurrence читается обратно. |
| RV-64-007 | Medium | accepted limitation | Ключ остаётся per-package join key (D-010 Proposed); при `ReplaceGeometry` добавляется operator warning `SW-SYNC-147`. Production-активации нет, поэтому cross-package identity не выдаётся за подтверждённую. Требует отдельного решения до production. |
| RV-64-008 | Medium | fixed | Изменение `RequestedTransform` относительно сохранённой матрицы блокируется (`SW-SYNC-143`) как для `Preserve`, так и для `ReplaceGeometry`. |
| RV-64-009 | Medium | fixed | `TryLoad` ловит `UnauthorizedAccessException`, `ArgumentException`, `NotSupportedException`, `SecurityException`, `PathTooLongException`; сервис возвращает `SW-SYNC-106` до открытия CAD. |
| RV-64-010 | Medium | fixed | Любой ненулевой результат `ReplaceReference` — Error (`SW-SYNC-128`) и прекращение мутации до подтверждения семантики в CAD. |
| RV-64-011 | Low | fixed | После `Name2 = ...` значение читается обратно и должно точно совпадать (`SW-SYNC-141`). |
| RV-64-012 | Low | fixed | `Failure()` больше не подсчитывает error-диагностики как `Conflicts`; передаются фактические `plan.Conflicts`. |
| RV-64-013 | Low | fixed | Добавлены service-level тесты с инертным ISldWorks double: truncated inventory, corrupt state, COM exception, mismatched saved state, reactivation, failure statuses. |
| RV-64-014 | Medium | fixed | Добавлено действие `Reactivate` для `Stale`, если сохранённые имя/часть/матрица совпадают с пакетом; `BuildNextState` переводит entity в `Active`. |
| RV-64-015 | Medium | fixed | Guard использует и `GetOpenDocument(path)`, и baseline-пути `GetDocuments()`; `AlreadyOpen`-warning при открытии и повторном открытии сейчас ошибка (`SW-SYNC-139`). |
| RV-64-016 | Low | fixed | Side-car и in-place sync зафиксированы в `.agent/ARCHITECTURE.md` §9.4; отчёт BRIDGE-000064 получил ссылку на пост-ревью исправления. |

## 3. Изменённые файлы

- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs`
  — exception boundary, preflight state, full-inventory guard, AlreadyOpen/baseline guard,
  save/reopen verification, partial-failure statuses/counters, read-back `Name2`, nonzero
  `ReplaceReference`, `Reactivate` в `BuildNextState`, cleanup во всех fail-ветках.
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncPlanner.cs`
  — `Reactivate`, детерминированное имя и board-collision, блокировка изменения placement,
  warning cross-package identity, корректный `Skipped`.
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeAssemblyState.cs`
  — расширенный catch при чтении side-car.
- `src/EcadMcadBridge.SolidWorks/Interop/SolidWorksDocumentTracker.cs`
  — `IsBaselinePath` для проверки уже открытой целевой сборки.
- `tools/EcadMcadBridge.SolidWorks.Smoke/Program.cs`
  — `--repeat-sync` без создания placed assembly, полный inventory, запрет фильтров,
  поле `repeatSyncFullInventory` в отчёте.
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncPlannerTests.cs`
  — reactivation, placement mismatch, forged state name, cross-package warning.
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksAssemblySyncServiceTests.cs` (новый)
  — service-level fail-closed и partial-failure тесты.
- `.agent/ARCHITECTURE.md` — §9.4 про side-car/in-place sync.
- `.agent/SDK_API_LEDGER.md` — уточнение S-014/S-019/S-020 и запись истории BRIDGE-000066;
  новых interop-сигнатур нет.
- `.agent/reports/BRIDGE-000064-report.md` — ссылка на пост-ревью исправления.
- `.agent/reports/BRIDGE-000066-report.md` (новый) — текущий отчёт.

## 4. Принятые решения и обоснование

1. **Никаких новых архитектурных границ.** Все изменения остаются в backend/smoke SOLIDWORKS.
   D-020/D-022/D-024, Top-only политика, Core/Altium и Add-in host не затронуты.
2. **Не добавляется pending-протокол владения.** Он изменил бы формат side-car и семантику
   "ownership proof" и требует отдельного ADR/решения Оператора. Вместо этого MVП: preflight
   доступности записи и явный статус при post-save отказе.
3. **Изменение placement блокируется, а не применяется.** Подтверждённой политики применения
   новой матрицы к уже созданному bridge-owned occurrence нет; fail closed исключает молчаливую
   потерю ECAD-изменения.
4. **`Stale → Active` только при полном совпадении.** Reactivation не создаёт дубликат и не меняет
   матрицу; при расхождении часть/матрица/fixed — `Conflict`.
5. **Тестовый ISldWorks double.** `DispatchProxy` используется только в тестах как инертный COM
   double; в production-коде reflection/dynamic не добавлены и новые SDK-вызовы не появлялись.
6. **Отчёт BRIDGE-000065 не изменялся и не коммитился**, как и другие untracked-отчёты.

## 5. Поведение при частичных отказах

- До CAD-мутаций: `failed`, счётчики нулевые, side-car не перезаписан, сборка не изменялась.
- После применённых мутаций, но до успешного save: `uncertain`, счётчики сохранены, документы
  закрыты/error cleanup сообщается отдельно.
- После успешного `Save3`, но до записи state (или при неуспешной верификации после reopen):
  `state_update_required`. На диске может быть новая геометрия, а side-car остаётся прежним;
  следующий прогон fail closed как user-modified. Автовосстановление side-car не выполняется.
- Успех возвращается только если нет error-диагностик, saved/reopen verification совпала и cleanup
  имеет статус `Verified`. Никакой ветки с `Success=true` при неподтверждённом состоянии нет.

## 6. Неподтверждённые вопросы и риски

- CAD runtime smoke не выполнялся: нет явного разрешения на deployment/запуск SOLIDWORKS и
  подготовленной bridge-сборки. Следовательно, реальная семантика `ReplaceReference`, ограничения
  `Name2`, персистентность `Save3`, поведение `CloseDoc` при изменённом документе и
  `GetOpenDocument(path)`/`AlreadyOpen` остаются неподтверждёнными; код теперь fail closed при
  каждом из наблюдаемых признаков, но метаданные interop не заменяют CAD-прогон.
- RV-64-007 остаётся открытым до решения по кросс-пакетной identity (D-010 Proposed).
- Pending-протокол владения не реализован: при отказе записи side-car требуется ручная
  реконструкция состояния сборки оператором.
- Тесты с ISldWorks double проверяют code-level guard'ы, но не реальные COM-вызовы.

## 7. Проверки

| Проверка | Результат |
|---|---|
| `dotnet build EcadMcadBridge.sln -c Release --no-restore` | Успешно, 0 предупреждений, 0 ошибок |
| `dotnet test EcadMcadBridge.sln -c Release` | Успешно: Core 229, Altium 249, SolidWorks 112 (итого 590), провалов 0 |
| `dotnet test EcadMcadBridge.sln -c Release --no-build` | Успешно, 590/590 |
| `git diff --check <base>..HEAD` | Чисто |
| CAD runtime smoke | Не выполнялся: нет авторизованного runtime-прогона |
| Секреты/DLL/данные заказчика | Не добавлялись |
| `source`, merge, force-push | Не выполнялись; PR #33 остаётся открытым |

Среда: .NET SDK 10, `net10.0-windows` для SOLIDWORKS backend/tests/smoke, interop 34.3.2.3
(только метаданные), ветка `agent/BRIDGE-000064-repeat-sync` от `source` (`0549a80`).

## 8. Commit и PR

- Implementation commit: `44be75d0ea9adb3c56a1a98c52ecbb747f5597fb`
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/33
- Merge: не выполнялось.

## 9. История изменений

1. Разбор 16 замечаний BRIDGE-000065 и приоритизация 5 High.
2. Исправления smoke, service, planner, state store, tracker, документации и ledger.
3. Регрессионные тесты planner и service-level fail-closed сценариев.
4. Release build и полный прогон тестов; подготовка отчёта BRIDGE-000066.
