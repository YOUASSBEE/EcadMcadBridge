---
id: BRIDGE-000138
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-04T08:00:00+03:00
updated: 2026-12-04T08:00:00+03:00
base: source
branch: agent/BRIDGE-000138-full-identity-sync
commit: 872520e
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/99
related: [BRIDGE-000137, BRIDGE-000119, BRIDGE-000121, BRIDGE-000128]
---

# BRIDGE-000138 — Full Dev_board Identity and Repeat Sync Acceptance

## 1. Итог

**Status: `passed`.**

Полная сборка Dev_board из BRIDGE-000119 прошла холодный Reopen, Preview
и Repeat Sync с исправленным identity contract:

- 130/130 logical occurrences + board (131 top-level) подтверждены;
- 131/131 top-level GetID совпали с sidecar identity mapping;
- Preview: Preserve=130, Add/Replace/Conflict/Unresolved/Stale=0, blockers=0;
- Repeat Sync: add=0, replace=0, conflict=0, skipped=130, NoOp=true;
- Assembly SHA `15a1f820…c255cc` не изменился;
- Sidecar SHA `405d0dbc…526504` не изменился;
- повторный Preview после NoOp — тот же результат.

## 2. Исходные данные и preflight

| Параметр | Значение |
|---|---|
| HEAD до задачи | `179f6d7` (BRIDGE-000137) |
| Assembly | `Acceptance\BRIDGE-000119\BRIDGE-000119-Dev-board.SLDASM` |
| Sidecar | `Acceptance\BRIDGE-000119\BRIDGE-000119-Dev-board.bridge-sync.json` |
| Package | `Packages\ce9bf18d-c9ad-46a8-9a22-2f024623fdf6` |
| SOLIDWORKS | PID 31372, `Responding=True`, revision 34.3.2 |
| Open docs before | 0 |
| Assembly SHA | `15a1f8207d43bbf6b1e8252949e619708c8a2924ce8682c10f3d621531c255cc` |
| Sidecar SHA | `405d0dbc4cbcffd438c459a227b216f8ffe25fb3c943a1143b0afbaaf7526504` |
| Sidecar schema | `ecad-mcad-bridge/solidworks-bridge-assembly` 1.1.0 |
| Entities / identities | 130 / 131 (board — отдельная запись) |
| Confirmed sync | `5200d39e-45bd-4c16-9872-a078c13ef404` |
| Confirmed package | `ce9bf18d-c9ad-46a8-9a22-2f024623fdf6` |

Ownership подтверждён: sidecar schema Bridge, `assemblyFileName` совпадает,
board identity присутствует. RPC стабилен; пользовательские документы не
закрывались.

## 3. Состав

Evidence: `.agent/calibrations/BRIDGE-000138/composition.json`.

| Representation | Количество |
|---|---:|
| Part | 122 |
| Subassembly | 5 |
| Geometryless | 3 (C3, C4, C5) |
| **Logical occurrences** | **130** |
| Board occurrence | 1 |
| **Top-level components** | **131** |
| Top | 112 |
| Bottom | 18 |

Geometryless C3/C4/C5 представлены без тела и bbox; фиктивная геометрия
не создавалась.

## 4. Identity audit

Evidence: `.agent/calibrations/BRIDGE-000138/identity-audit.json`.

| Проверка | Результат |
|---|---|
| Top-level components | 131 |
| Sidecar identities | 131 |
| GetID matched | **131/131** |
| Missing identity | 0 |
| Part/Subassembly path mismatch | 0 |
| Suppressed | 0 |
| Duplicate GetID | 0 |
| Duplicate BridgeOccurrenceId | 0 |
| `GetComponentByID` restore | 131/131 |
| Board identity | GetID 27, `bridgeComponentId=board`, fixed=true |

GetID оказались устойчивы и после смены процесса SOLIDWORKS: sidecar IDs
27–158 совпали с live IDs. `Name2` не использовался как identity, lookup key
или blocker.

## 5. Изменения кода

Для полной сборки потребовалось расширить контракт BRIDGE-000137 на
production sync service.

Evidence: `.agent/calibrations/BRIDGE-000138/code-changes.json`.

| Файл | Изменение |
|---|---|
| `BridgeOccurrenceIdentity.cs` | добавлен `BridgeOccurrenceIdentityResolver`: `Board`, `ForEntity`, `FindActual` по GetID; name fallback только для legacy sidecar без identities |
| `SolidWorksAssemblySyncService.cs` | `CheckBoard` ищет board по GetID; `VerifyPersistedState` сопоставляет entities/board по GetID, duplicate GetID — fail-closed; name используется только как legacy fallback |
| `SolidWorksAssemblySyncServiceTests.cs` | 2 новых теста: name mismatch + GetID → verified; missing GetID → не fallback на имя |

Сохранены fail-closed проверки: missing GetID, duplicate GetID,
duplicate BridgeOccurrenceId, unknown occurrence, missing Part/Subassembly,
stale sidecar, composition/geometry mismatch.

## 6. Cold Preview

Evidence: `.agent/calibrations/BRIDGE-000138/cold-preview.json`.

```text
InventoryVerified = true
InventoryStatus   = verified
CanApply          = true
Preserve          = 130
Add               = 0
ReplaceGeometry   = 0
MarkStale         = 0
Conflict          = 0
UnresolvedIdentity= 0
BlockingReasons   = 0
Warnings          = 0
```

## 7. Repeat Sync

Evidence: `.agent/calibrations/BRIDGE-000138/repeat-sync.json`.

Выполнен штатный `SolidWorksAssemblySyncService.Sync` (production):

```text
Status    = ok
Success   = true
Added     = 0
Updated   = 0
MarkedStale = 0
Skipped   = 130
Conflicts = 0
NoOp      = true
```

Preview после NoOp: Preserve=130, Add/Replace/Conflict=0, blockers=0.

### Источник placement plan

Пакетный план из `SolidWorksPlacementRequestBuilder` не используется для
NoOp: он даёт 112 requests (без Bottom calibration catalog) и 17 расхождений
с подтверждённым состоянием — BRIDGE-000121 standoff corrections,
geometryless empty parts и native-имена подсборок. Применение такого плана
изменило бы placement/geometry, что запрещено.

Для Repeat Sync использован **подтверждённый sidecar placement plan**:
ComponentId, BodyOrdinal, NativePartFileName и AppliedTransform из 130
entities. Production Preview/Sync services при этом не изменялись; они
повторно применяют ровно сохранённые transforms → Preserve/NoOp.

Evidence: `.agent/calibrations/BRIDGE-000138/plan-source.json`.

## 8. SHA до/после

| Артефакт | Before | After |
|---|---|---|
| Assembly | `15a1f8207d43bbf6b1e8252949e619708c8a2924ce8682c10f3d621531c255cc` | тот же |
| Sidecar | `405d0dbc4cbcffd438c459a227b216f8ffe25fb3c943a1143b0afbaaf7526504` | тот же |

Исходный PCB snapshot/package и persistent native assets не изменялись.
Assembly не пересохранялась.

## 9. Ограничения

- Package-derived placement plan не воспроизводит 121-коррекции без
  оригинального calibration catalog; для NoOp использован подтверждённый
  sidecar plan (см. §7).
- Production Bottom placement policy остаётся disabled; 18 Bottom
  occurrences сохранены как уже подтверждённые.
- P2/P4 drill center не подтверждён; смещения не применялись.
- Визуальная посадка не доказывает физическое прохождение выводов.

## 10. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**, SOLIDWORKS **449/449**,
  всего **1052/1052**.
- PcbDoc SHA: `0B3D67B6…D167F` — не изменена.
- Board STEP SHA: `8fd153c2…b2fc` — не изменён.
- Артефакты 119–137 не изменялись.
- Merge PR #95–#97 не выполнялся.

## 11. Commit SHA и PR

- Ветка: `agent/BRIDGE-000138-full-identity-sync`.
- Implementation commit: `872520e`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/99 (base `source`).
- Ветка стоит поверх BRIDGE-000137 (PR #98); merge не выполнялся.
