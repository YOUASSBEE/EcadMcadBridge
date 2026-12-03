---
id: BRIDGE-000095
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T17:20:00+03:00
updated: 2026-12-01T17:20:00+03:00
base: source
branch: agent/BRIDGE-000095-persistent-occurrence-identity
commit: 4c6d3fea73bc6cc8e28b0d042e09cb4c07975816
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/58
related: [BRIDGE-000091, BRIDGE-000092, BRIDGE-000093, BRIDGE-000094]
---

# BRIDGE-000095 — Persistent Occurrence Identity for SOLIDWORKS

## 1. Итог

**Passed = true (PoC scope).** Документированный механизм найден и проверен в реальном
SOLIDWORKS 2026 SP3.2: durable identity occurrence строится на `IComponent2.GetID()` и
`IAssemblyDoc.GetComponentByID(int)`, а Bridge identity хранится в side-car mapping, а не в
`Name2`/`Feature.Name`/имени Part.

Production integration, sidecar schema migration и изменение существующих Assembly в рамках
BRIDGE-000095 **не выполнялись**. Исходный пакет и BRIDGE-000092-owned Assembly не изменялись;
PoC работал в отдельной новой Assembly в `%TEMP%\bridge-095-poc`.

## 2. Исходное состояние

- Base: `bd7a42b` (HEAD PR #57).
- Package: `1ef17806-a69c-48cc-9140-ada6cc556c2d`.
- Snapshot fingerprint:
  `6b94df3c36a64d9e697583161086a2f6e7e8f4f269381bcb3ba116b5e32434d6`.
- 368 components, 371 occurrence/body, 105 unique STEP assets; preview `canApply=true`.
- BRIDGE-000092-owned Assembly проверена как пустая: `entities=0`, `appliedPreviewId=null`,
  `confirmedSyncId=49cc4b18-ba5f-4dee-b8bf-20432392c1ca`.
- SOLIDWORKS 2026 SP3.2, interop 34.3.2; пользовательские документы не затрагивались.

## 3. Исследованные документированные API

Использовались installed SOLIDWORKS API Help и interop assemblies 34.3.2.3.

| Механизм | Документация / интерфейс | Привязка | Save/Reopen | Multiple occurrences | Замечание |
|---|---|---|---|---|---|
| SOLIDWORKS component ID | `IComponent2.GetID()`; `IAssemblyDoc.GetComponentByID(int)` | Component occurrence в Assembly | ID persistent across sessions; проверено PoC | Разные occurrence одного Part имеют разные ID (27/28) | Выбран; ID top-level component; не является именем/Part path |
| Persistent reference | `IModelDocExtension.GetPersistReference3(object)`; `GetObjectByPersistReference3(object, out int)` | Object/entity/document | Portable; PoC round-trip вернул те же component IDs | Различимы, т.к. ссылка на конкретный component | Рабочий альтернативный механизм; opaque array, internal representation может меняться между rebuild/release |
| Attribute | `ISldWorks.DefineAttribute`; `IAttributeDef.AddParameter`; `Register`; `CreateInstance5(OwnerDoc, OwnerObj, ...)`; `IAttribute.GetParameter`; `IComponent2.FindAttribute` | `ICOMPONENT2` допускается как `OwnerObj`; attributes хранятся в документе | Документировано; отдельный runtime PoC не выполнялся | Может различать occurrences при привязке к component | Документированная альтернатива для данных в SLDASM; больше кода и lifecycle |
| Component custom properties | `IComponent2.CustomPropertyManager` / referenced part docs | Обычно referenced Part/configuration, не occurrence-specific | Не гарантирует различение двух occurrences одного Part | Ограничено | Не выбран |
| `Name2` / `Feature.Name` | `IComponent2.Name2`; `IAssemblyDoc.FeatureByName`; `Feature.Name` | Display name | Не сохраняется после Save/Reopen (BRIDGE-000094/V-27) | Не доказано | Запрещён как identity |
| Filename / checksum / insertion order | — | — | Не identity | — | Запрещено контрактом |

Официальные документы, использованные для решения:

- `IComponent2.GetID` — component ID уникален в контексте Assembly, persistent across
  SOLIDWORKS Design sessions, не меняется при переименовании; использовать с
  `IAssemblyDoc.GetComponentByID`; не является persistent reference ID.
- `IAssemblyDoc.GetComponentByID` — получение top-level component по component ID.
- `IModelDocExtension.GetPersistReference3` / `GetObjectByPersistReference3` — persistent
  reference ID, portable; internal representation может меняться между rebuild/release.
- `IAttributeDef.CreateInstance5` — `OwnerObj` может быть `ICOMPONENT2`; attributes
  документированы для хранения параметров в модели.
- `IAttribute.GetParameter` / `IComponent2.FindAttribute` — чтение атрибутов.

## 4. Сравнение по обязательным критериям

| Критерий | Component ID | Persistent reference | Attribute on IComponent2 |
|---|---|---|---|
| Save/Close/Open | PASS (PoC) | PASS (PoC) | Документировано, runtime не проверялся |
| Multiple occurrences одного Part | PASS (27/28) | PASS | Ожидаемо, runtime не проверялся |
| Rebuild | PASS | PASS | Требует PoC |
| Replace component | ID сохраняется (PoC) | Требует отдельного PoC | Требует PoC |
| Delete/reinsert | Новый ID, old missing (PoC) | Требует отдельного PoC | Требует PoC |
| Documented API | Да | Да | Да |
| Sidecar reconciliation | Однозначно по int ID | Однозначно по opaque reference | Однозначно по attribute value |
| Duplicate detection | По уникальности int ID | По сравнению reference | По уникальности parameter |
| Failure recovery | Sidecar + live IDs; missing/unknown обнаруживаются | Sidecar + reference validity | Sidecar + attribute lookup |
| Минимальность | Выбран: простой int key | Сложнее хранить/сравнивать | Больше lifecycle/кода |

Выбран **Component ID**: минимальный механизм, который закрывает все обязательные runtime
критерии и не зависит от имени/Part/порядка вставки.

## 5. PoC fixture и последовательность

Fixture создан отдельно, не в BRIDGE-000092-owned Assembly:

- Assembly: `%TEMP%\bridge-095-poc\<guid>\BRIDGE-000095-poc.SLDASM`.
- Два occurrence Part A и один occurrence Part B.
- Bridge identity в PoC — уникальные `BridgeOccurrenceId` для каждого occurrence.
- Component IDs в fixture: A1=27, A2=28, B1=29.

Последовательность:

1. `NewDocument` из `gost-assy.asmdot`, `SaveAs3` в PoC path.
2. Открыты Part A/B, вставлены A1, A2, B1 через `AddComponent5`.
3. `GetID()`: 27, 28, 29; A1 ≠ A2.
4. `GetPersistReference3` для каждого component сохранён в памяти.
5. Assembly сохранена, Assembly и тестовые Part закрыты.
6. Assembly повторно открыта; `GetComponentByID`/`GetID` вернули 27/28/29.
7. `GetObjectByPersistReference3` вернул те же components 27/28/29.
8. `EditRebuild3`: IDs остались 27/28/29.
9. Replace A1 (ID 27) на Part B: `ReplaceReference` вернул 1, ID остался 27,
   path изменился на Part B; Save/Reopen — ID 27 и Part B сохранились.
10. Delete A2 (ID 28) через selection + `DeleteSelections(swDelete_SelectedComponents)`;
    reinsert A дал новый ID 30. После Save/Reopen: 30 присутствует, 28 отсутствует.
11. Финальный набор IDs: 27, 29, 30; старого 28 нет, нового 30 есть.
12. Все созданные тестовые документы закрыты. Пользовательские документы и процессы не
    затрагивались.

Доказательство различимости двух occurrences одного Part: A1 и A2 оба ссылаются на Part A,
но имеют разные component IDs (27 и 28) до и после Save/Reopen/Rebuild; `GetComponentByID`
возвращает каждый отдельно.

## 6. Предлагаемый контракт (PoC, не production)

Минимальная схема future side-car:

```text
BridgeOccurrenceIdentity {
  schemaVersion: "1.0.0"
  solidWorksComponentId: int
  bridgeOccurrenceId: string (stable Bridge UUID)
  bridgeComponentId: string (ECAD ComponentId)
  bodyOrdinal: int
  bridgeSyncId: string
  partFileName: string
}
```

Правила:

- `solidWorksComponentId` — durable key; `bridgeOccurrenceId` — stable Bridge identity.
- `solidWorksComponentId` и `bridgeOccurrenceId` уникальны в Assembly.
- Save/Reopen/Rebuild: mapping должен совпасть с live `GetID`; иначе fail closed.
- Replace: ID и Bridge identity сохраняются, меняется `partFileName`; side-car обновляется
  только после подтверждённого Save/Reopen.
- Delete/reinsert: новый component ID; старый ID становится missing, новый — unknown;
  автоматическое переиспользование старой identity запрещено.
- Duplicate/missing/unknown identity — blocking reconciliation, без удаления пользовательских
  occurrence.
- Schema version проверяется до CAD-мутаций; неизвестная версия отклоняется.
- `GetComponentByID` применим к top-level component; вложенные subassembly occurrences требуют
  отдельного контракта (component ID не уникален между subassemblies).

## 7. Тесты

Добавлены `BridgeOccurrenceIdentityTests` (6 тестов):

- uniqueness component/Bridge occurrence IDs;
- два occurrence одного Part различимы;
- Replace сохраняет Bridge identity и меняет Part;
- Delete/reinsert — old missing/new unknown;
- duplicate identity отклоняется;
- missing identity/unknown schema version отклоняются;
- reconciliation duplicate/missing/unknown.

Общий прогон:

- `dotnet build -c Release` — OK, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build` — **931 passed, 0 failed**
  (Core 241, Altium 297, SOLIDWORKS 393).

Runtime PoC — реальный SOLIDWORKS 2026 SP3.2 (не mock), результаты в §5.

## 8. Ограничения и нерешённые вопросы

- `GetID` документирован как top-level Assembly component ID; вложенные subassembly
  occurrences и их ID-уникальность требуют отдельного исследования.
- Persistent reference также прошёл PoC, но выбран Component ID; attribute-on-component
  документирован, но не проверялся runtime в этой задаче.
- Production side-car schema не изменялась; существующие Assembly не мигрировались.
- Names остаются только диагностическими; BRIDGE-000094 naming blocker не используется как
  identity fallback.
- Migration старых side-car и planner/apply integration — отдельный ADR/PR после подтверждения
  контракта.

## 9. Commit SHA и PR

- Implementation commit: `4c6d3fe` (`BRIDGE-000095: prove persistent occurrence identity`).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/58 (base `source`, без merge).
- Финальный commit отчёта — см. историю PR.
