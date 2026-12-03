---
id: BRIDGE-000137
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-04T06:30:00+03:00
updated: 2026-12-04T06:30:00+03:00
base: source
branch: agent/BRIDGE-000137-getid-identity
commit: f7e5e51
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/98
related: [BRIDGE-000136, BRIDGE-000135, BRIDGE-000134, BRIDGE-000128, BRIDGE-000094]
---

# BRIDGE-000137 — Remove Durable Occurrence Name Dependency

## 1. Итог

**Status: `passed`.**

V-27 устранена: occurrence display name больше не является identity.
Durable identity — `GetID` из sidecar mapping. Repeat Sync для BRIDGE-000136
вернул **NoOp**; Assembly и Sidecar SHA не изменились.

- Cold Preview после Reopen: **0 blockers**;
- 7/7 top-level occurrences восстановлены через `GetComponentByID`;
- 18/18 components (7 top-level + 11 внутри T1);
- add=0, replace=0, conflict=0, preserve=7/7;
- Assembly SHA `e4f82940…08f9b8` до и после;
- Sidecar SHA `b8dd0167…603374` до и после.

Preview имеет статус **Warning** только из-за сообщения о display name
(`EMB-DIAG-010`). Это разрешённое предупреждение, не блокер.

## 2. Точная причина EMB-DIAG-007/008

Evidence: `.agent/calibrations/BRIDGE-000137/root-cause.json`.

| Место | Было | Стало |
|---|---|---|
| `BridgeSyncChangeDetector.Collect` | `OccurrenceName != BuildOccurrenceName(...)` → `IdentityUnresolved` | имя не проверяется; отсутствие `ComponentId` — единственный in-memory identity fail |
| `BridgeSyncChangeDetector.Detect` | изменение `OccurrenceName` → `IdentityUnresolved`; имя входило в `Preserved` | сравниваются только designator, native part, transform |
| `BridgeSyncChangeDetector.EquivalentBoard` | требовал одинаковый `OccurrenceName` | часть + transform |
| `BridgeSyncDiagnosticsService.BuildComponents` | ownership и поиск actual по имени | ownership из GetID-map; actual — по GetID |
| `BridgeSyncDiagnosticsService.AddActualInventoryFindings` | сущности сопоставлялись по имени; duplicate name — блокер | сопоставление по GetID; duplicate/mismatch имени — warning |
| `BridgeSyncDiagnosticsService.AddIdentityFindings` | только `Reconcile` по GetID | дополнительно `Validate()` + per-entity/board identity |

`EMB-DIAG-007` возникал потому, что `Collect` отвергал файловые имена
(`ec63…-1`, `sub-T1-…-1`) и порождал `IdentityUnresolved`, а затем
Removed/Added. `EMB-DIAG-008` — тот же отказ на recorded inventory.
`AddIdentityFindings` при этом не вызывал `Validate()` и не проверял
наличие identity у каждой сущности/board.

## 3. Новый identity contract

Evidence: `.agent/calibrations/BRIDGE-000137/identity-contract.json`.

`solidWorksComponentId → BridgeOccurrenceId → BridgeComponentId`

Проверяется:

- уникальность `GetID`;
- уникальность `BridgeOccurrenceId`;
- `BridgeComponentId + BodyOrdinal` — ключ occurrence;
- наличие identity у каждого top-level occurrence и у board;
- соответствие Part/Subassembly через `PartFileName`;
- `BodyOrdinal`;
- непустой `BridgeSyncId`;
- suppression (подавленный bridge-owned occurrence — блокер);
- корректность sidecar mapping.

`Name2` читается только для UI/диагностики:

- не durable identity;
- не условие Repeat Sync;
- не ключ восстановления occurrence;
- не основание для блокировки при несовпадении.

Пользовательские имена не изменялись.

### Сохранённые fail-closed проверки

- missing identity;
- duplicate GetID;
- duplicate BridgeOccurrenceId;
- unknown occurrence;
- missing Part/Subassembly;
- stale sidecar;
- composition mismatch;
- geometry mismatch.

## 4. Изменённые участки кода

Evidence: `.agent/calibrations/BRIDGE-000137/code-changes.json`.

- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncHistory.cs`
  - `Collect`: убрана проверка имени;
  - `Detect`: имя больше не identity и не входит в `Preserved`;
  - `EquivalentBoard`: имя убрано из сравнения.
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncDiagnosticsService.cs`
  - `BuildComponents`: ownership/lookup по GetID;
  - `AddActualInventoryFindings`: сопоставление по GetID, name warnings;
  - `AddIdentityFindings`: `Validate()` + per-entity/board identity checks;
  - helpers `IdentityByKey`, `FindActual`, `FindBoard`, `IsDeterministicName`.
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncDiagnosticsTests.cs` — 8 новых тестов.
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeSyncHistoryOperationsTests.cs` — name-only различие больше не `IdentityUnresolved`.

## 5. Регрессионные тесты

Evidence: `.agent/calibrations/BRIDGE-000137/regression-tests.json`.

| Тест | Ожидание |
|---|---|
| Name2 изменился после Reopen, GetID прежний | RepeatSyncAllowed, identity valid |
| Name2 != BRIDGE-имя | warning, не блокер |
| GetID отсутствует | blocked |
| GetID duplicate | blocked (`EMB-DIAG-002`) |
| BridgeOccurrenceId отсутствует | blocked (`EMB-DIAG-002`) |
| BridgeOccurrenceId duplicate | blocked (`EMB-DIAG-002`) |
| Unknown GetID | blocked (`EMB-DIAG-013`) |
| Geometry mismatch | blocked (`EMB-DIAG-009`) |
| Composition mismatch | blocked (`EMB-DIAG-009`/`013`) |
| Sidecar stale | blocked (`EMB-DIAG-007`) — существующий тест |

Итог: Core **282/282**, Altium **321/321**, SOLIDWORKS **447/447**,
всего **1050/1050**.

## 6. Cold Preview после Reopen

Evidence: `.agent/calibrations/BRIDGE-000137/runtime-acceptance.json`.

- runtime PID **31372**, `Responding=True`, COM connected;
- открыта только Bridge-owned `BRIDGE-000136\tht-pcb-assembly.SLDASM`
  (read-only), пользовательские документы не затрагивались;
- top-level: **7**;
- all components: **18**;
- `GetComponentByID` восстановил **7/7**:
  - board ID 27;
  - P1 28, P2 29, P3 30, P4 31, P5 32;
  - T1 33;
- у всех 7: `found=true`, part match, transform match, не suppressed;
- preview status: **Warning**, blockers **0**, warnings 6 (display name);
- `ActualAssemblyVerified=true`;
- `RepeatSyncAllowed=true`.

## 7. Repeat Sync

```text
add      = 0
preserve = 7/7 top-level (18/18 total)
replace  = 0
conflict = 0
noOp     = true
```

Повторный Preview после NoOp: тот же результат, blockers 0.

## 8. SHA до/после

| Артефакт | Before | After |
|---|---|---|
| Assembly | `e4f82940bee32fe9ac6427b7872cec379713b4c4662859c60c5aa3d7cb08f9b8` | тот же |
| Sidecar | `b8dd01678021ad1edd887ee488db2886db9aead34d10118a739729a063603374` | тот же |

Assembly и Sidecar не изменялись; sidecar BRIDGE-000136 не переписывался.

## 9. Ограничения

- P2/P4 drill center по-прежнему не подтверждён; смещения не применялись.
- Визуальная посадка не доказывает физическое прохождение выводов.
- Preview остаётся `Warning` из-за display name; это ожидаемо и не блокирует.
- Bottom placement не активировался.

## 10. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**, SOLIDWORKS **447/447**,
  всего **1050/1050**.
- Исходный PcbDoc SHA: `0B3D67B6…D167F` — не изменена.
- Board STEP SHA: `8fd153c2…b2fc` — не изменён.
- Артефакты 119–136 не изменялись.
- Persistent asset SHA не изменялись.
- Merge PR #95–#97 не выполнялся.

## 11. Commit SHA и PR

- Ветка: `agent/BRIDGE-000137-getid-identity`.
- Implementation commit: `f7e5e51`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/98 (base `source`).
- Ветка стоит поверх BRIDGE-000136 (PR #97); merge не выполнялся.
