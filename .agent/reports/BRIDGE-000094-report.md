---
id: BRIDGE-000094
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-01T16:30:00+03:00
updated: 2026-12-01T16:30:00+03:00
base: source
branch: agent/BRIDGE-000094-bounded-part-loading
commit: 5a78d987d7491542e0a074e503817f0c695ddb53
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/57
related: [BRIDGE-000091, BRIDGE-000092, BRIDGE-000093]
---

# BRIDGE-000094 — Bounded Part Loading for Assembly Sync

## 1. Итог

**Passed = false.** Bounded Part loading реализован: native Parts загружаются группами по 8
уникальных документов, Assembly сохраняется между группами, после чего группа закрывается и
Assembly повторно открывается. Runtime прошёл все 371 occurrence и сохранил Assembly без
исходного `0x800706BA` preload-падения. Однако финальная проверка после Save/Reopen выявила
фундаментальный блокер: deterministic occurrence names `BRIDGE-<hash>` не сохраняются в
SOLIDWORKS 2026 SP3.2; после reopen они возвращаются к именам native Part. Поэтому identity
mapping и side-car contract не подтверждены, повторный `NoOp` не выполнен.

После проверки тестовая Assembly восстановлена в подтверждённое пустое состояние
(`entities=0`, `appliedPreviewId=null`); частичный файл сохранён только в `%TEMP%`.
Пользовательские документы и настройки не изменялись.

## 2. Исходное состояние

- Base: `12864a6` (HEAD PR #56).
- Package: `1ef17806-a69c-48cc-9140-ada6cc556c2d`.
- Snapshot fingerprint:
  `6b94df3c36a64d9e697583161086a2f6e7e8f4f269381bcb3ba116b5e32434d6`.
- 368 components, 371 bodies, 105 unique STEP assets, Top=368, Bottom=0.
- Preview: `canApply=true`, `add=371`, `conflict=0`, `inventoryVerified=true`.
- Test assembly: `BRIDGE-000092-owned.SLDASM`.
- Sidecar before run: `entities=0`, `appliedPreviewId=null`,
  `confirmedSyncId=49cc4b18-ba5f-4dee-b8bf-20432392c1ca`.

## 3. Архитектура bounded loading

- Добавлен `SolidWorksPartGroupPlanner`:
  - группирует только `Add`/`ReplaceGeometry`;
  - один Part не разбивается между группами;
  - порядок детерминирован по первому появлению Part и исходному индексу decision;
  - `DefaultMaxOpenParts = 8`.
- `SolidWorksAssemblySyncService`:
  - больше не вызывает `LoadUniqueParts` для всех 105 Part;
  - для каждой группы открывает только её Part, вставляет все occurrences группы,
    проверяет имя/Part/transform/наличие solid body, сохраняет Assembly;
  - закрывает группу через `SolidWorksDocumentTracker.CloseCreated`, затем повторно открывает
    Assembly и регистрирует открытые component-документы как Bridge-owned;
  - сохраняет последовательный COM-порядок, без параллельных вызовов;
  - при `SolidWorksComFailure.IsUnavailable` прекращает cleanup через потерянное соединение.
- `SolidWorksDocumentTracker` увеличен retry-интервал закрытия до 10×250 ms, чтобы
  Assembly с большим числом components успевала закрыться.
- Диагностика `SW-SYNC-149` фиксирует `limit`, число групп и фактический максимум Part в группе.

## 4. Runtime-сценарий

Использовалась существующая Bridge-owned тестовая Assembly и пакет BRIDGE-000093. Новые
Assembly не создавались; пользовательские документы не открывались и не закрывались.

1. Preflight полного пакета — passed.
2. Геометрия — reused/prepared; 105 native Part уже были импортированы и проверены
   BRIDGE-000093 (`part-import` 105/105).
3. Bounded groups: 14 групп по ≤8 native Part; фактически вставлено 371 occurrence.
4. Assembly сохранялась после каждой группы; группы закрывались и Assembly повторно
   открывалась.
5. После финального Save/Reopen проверка имён и side-car composition не прошла:
   - `Component2.Name2` setter в SOLIDWORKS 2026 игнорируется без
     `swExtRefUpdateCompNames=false` + selection;
   - с этими условиями имя получает суффикс `-1` (например `BRIDGE-name2-1`), что не равно
     контрактному `BRIDGE-<hash>`;
   - `Feature.Name` обновляет `Component2.Name2` только в памяти; после `Save3`/reopen имя
     возвращается к имени native Part.
6. Итог: Assembly с 371 occurrence сохранилась, но с именами native Part; side-car остался
   с `entities=0`, `appliedPreviewId=null`. Финальная verification остановилась с
   `SW-SYNC-142` (reopened occurrence mismatch) и cleanup/identity diagnostics.
7. Повторный `NoOp` не выполнялся, поскольку сборка и side-car не подтверждены.

Ключевой runtime-вывод: bounded loading устранил preload/RPC-предел, но не устранил
неподтверждённый durable occurrence naming contract (V-27).

## 5. Критерии

| Критерий | Результат |
|---|---|
| 1. Preview полного пакета `canApply=true` | PASS |
| 2. Реальный Apply | PARTIAL: 371 occurrences вставлены/сохранены, но verification failed |
| 3. 368 компонентов / 371 body occurrence mapping | FAIL: имена после reopen не `BRIDGE-<hash>` |
| 4. Нет Bottom/дубликатов identity/лишних occurrences | Не подтверждено полностью из-за FAIL п.3 |
| 5. Геометрия и identity проверки | FAIL: identity names не сохраняются; body/part/transform проверялись в группах |
| 6. Лимит одновременно открытых Part | PASS по плану и группам: limit=8, maxPartsInGroup=8 |
| 7. Save/Reopen Assembly | Assembly сохранилась/открылась, но verification FAIL |
| 8. Повторный Preview/Apply = NoOp | NOT RUN |
| 9. Sidecar соответствует составу | NOT CONFIRMED; `entities=0`, `appliedPreviewId=null` |
| 10. Пользовательские документы/процессы | Не затрагивались; тестовая сборка восстановлена |

## 6. Изменённые файлы

- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksPartGroupPlanner.cs` — bounded-группы.
- `src/EcadMcadBridge.SolidWorks/Assemblies/SolidWorksAssemblySyncService.cs` — групповая
  загрузка/вставка/сохранение/reopen, диагностика RPC, rename path и verification группы.
- `src/EcadMcadBridge.SolidWorks/Interop/SolidWorksDocumentTracker.cs` — более длительное
  подтверждение закрытия больших Assembly; `ComUnavailable`.
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksPartGroupPlannerTests.cs` — лимит,
  переиспользование Part, детерминизм, фильтрация actions.
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksRpcFailureTests.cs` — RPC/disconnect
  error classification.
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksInteropFakes.cs` — feature/document fakes
  для нового lifecycle.
- `.agent/DECISIONS.md` — D-034 (Proposed).
- `.agent/ARCHITECTURE.md` — bounded loading и naming limitation.
- `.agent/SDK_API_LEDGER.md` — C-123 и V-27.
- `.agent/reports/BRIDGE-000094-report.md` — этот отчёт.

## 7. Проверки

- `dotnet build -c Release` — OK, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build` — OK: 925 passed, 0 failed
  (Core 241, Altium 297, SOLIDWORKS 387).
- Runtime: SOLIDWORKS 2026 SP3.2, interop 34.3.2; тестовая Assembly и sidecar только в
  `%TEMP%\bridge-092-runtime` / `%TEMP%\bridge-093-runtime`.

## 8. Отклонения и ограничения

- **Durable occurrence naming не подтверждён.** Это главный блокер; требуется отдельное
  решение: документированный persistent rename API либо новый identity contract, не
  использующий `BRIDGE-<hash>` в имени. Ослаблять проверку имён, использовать filename как
  identity или подменять side-car нельзя.
- В ходе отладки Assembly несколько раз сохранялась частично; после каждой попытки
  тестовая Assembly восстанавливалась из пустого baseline, частичные файлы сохранялись в
  `%TEMP%` для диагностики. Исходная PCB не изменялась.
- Повторный `NoOp` не выполнялся из-за FAIL identity/verification.
- Runtime не запускал и не завершал пользовательские процессы, не менял пользовательские
  документы, настройки и установленные расширения.

## 9. Commit SHA и PR

- Implementation commit: `5a78d98` (`BRIDGE-000094: bound part loading for assembly sync`).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/57 (base `source`, без merge).
- Финальный commit отчёта — см. историю PR.
