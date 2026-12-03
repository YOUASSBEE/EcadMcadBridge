---
id: BRIDGE-000143
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-04T14:00:00+03:00
updated: 2026-12-04T14:00:00+03:00
base: source
branch: agent/BRIDGE-000143-transform-rpc-isolation
commit: 3e2fbf4
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/104
related: [BRIDGE-000142, BRIDGE-000141, BRIDGE-000140, BRIDGE-000139, BRIDGE-000136, BRIDGE-000119]
---

# BRIDGE-000143 — Isolate SOLIDWORKS transform RPC failure

## 1. Итог

**Status: `passed`.**

Причина BRIDGE-142 локализована до конкретного API и состояния документа:

1. `IComponent2.ReplaceReference(cacheP1)` на 119-based компоненте **P1**
   возвращает `rc=1` и очищает `GetPathName()` — компонент остаётся
   **unresolved**.
2. BRIDGE-142 не проверял `pathOk` перед следующим вызовом и выполнил
   `IComponent2.SetTransformAndSolve3` на unresolved компоненте.
3. Этот вызов и дал `RPC_E_SERVERFAULT (0x80010105)`.

RPC **не воспроизводился** повторно: после отказа `ReplaceReference`
fixture остановился, согласно правилу «после первого failure — стоп».

Безопасный способ подтверждён на изолированном fixture: `AddComponents3`
с cache-компонентом и готовым transform; residual X/Y/Z = 0; Save/Reopen
сохраняет transform.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000143/preflight.json`.

- база BRIDGE-000141, HEAD `a15e418`;
- failed experiment BRIDGE-000142, PR #103, HEAD `380b55b`;
- оператор предоставил свежую сессию SOLIDWORKS: PID **21836**,
  start `2026-12-03T20:00:09`, 0 открытых документов; прежний PID 31372
  отсутствует;
- PR #95–#103 открыты, не merged;
- исходный PcbDoc SHA `0B3D67B6…D167F` не изменялся.

## 3. Точная причина

Evidence: `.agent/calibrations/BRIDGE-000143/root-cause.json`.

Последовательность 142 в цикле по 7 целям:

```text
c = top.FirstOrDefault(GetID == target.Id)
rc = c.ReplaceReference(cachePath)
pathOk = c.GetPathName() == cachePath
mt = IMathUtility.CreateTransform(arrayData)
set = c.SetTransformAndSolve3(mt, false)
```

На изолированном P1 fixture:

```text
ReplaceReference(cacheP1) -> rc = 1
GetPathName()              -> "" (unresolved)
```

142 не проверял `pathOk` и вызвал `SetTransformAndSolve3` на этом
unresolved компоненте → `RPC_E_SERVERFAULT (0x80010105)`.

**Failing occurrence:** P1, 119 sidecar `solidWorksComponentId = 79`.
Точный per-target лог в 142 не сохранялся, поэтому P1 **выведен из порядка
вызовов** (первая цель) и подтверждён как failing target изолированно.
Механизм не зависит от конкретного designator.

## 4. Изолированные fixtures

| Fixture | Последовательность | Результат |
|---|---|---|
| A | AddComponents3(oldP1) → `Transform2 = newP1T` → readback → `ReplaceReference(cacheP1)` | transform setter **работает** (`matches=true`); `ReplaceReference` всё равно `rc=1`, path `""` |
| B | AddComponents3(oldP1) → `ReplaceReference(cacheP1)` → (resolve/Transform2 не выполнялись) | `ReplaceReference` `rc=1`, path `""`; **остановлено до SetTransform**, RPC не было |
| C | AddComponents3(cacheP1, newP1T) → readback → Save → Close → Reopen → readback | transform совпал до и после Reopen; residual **X=0, Y=0, Z=0** |

Evidence:
`.agent/calibrations/BRIDGE-000143/fixture-a.json`, `fixture-b.json`,
`fixture-c.json`. Screenshot: `Acceptance\BRIDGE-000143\fixture-C.png`.

- A показывает, что `IComponent2.Transform2` setter сам по себе безопасен
  на resolved компоненте; проблема — в `ReplaceReference`.
- B повторяет отказ замены без RPC.
- C показывает безопасный маршрут: не заменять reference, а собрать
  компонент с cache-part и готовым transform.

## 5. Безопасный способ

Evidence: `.agent/calibrations/BRIDGE-000143/safe-method.json`.

```text
AssemblyDoc.AddComponents3([pcb, cacheP1], [boardT, newP1T])
```

- transform читается ровно как `newP1T` до Save;
- после Save/Close/Reopen — тот же transform, residual 0;
- `ReplaceReference` не используется;
- 136/139 уже используют этот маршрут.

Рекомендация для 142: собрать 7 cache-компонентов в новой Assembly через
`AddComponents3` (паттерн 136) или добавить их в новую Assembly; **не**
делать `ReplaceReference` на полной 119-based Assembly.

**Успех P1 не доказывает остальные шесть.** T1 и P2–P5 нужно проверить
отдельными fixtures/readback до повторного запуска 142.

## 6. Проверки

- Build: **0 warnings / 0 errors** (fixtures — temp probes; repo build not changed).
- Tests: Core **283/283**, Altium **321/321**, SOLIDWORKS **449/449**,
  всего **1053/1053**.
- Исходный PcbDoc SHA `0B3D67B6…D167F` — не изменена.
- 119/136/139/140/141/142 acceptance artifacts не изменялись.
- Placement formula, identity/sidecar, Bottom placement не менялись.
- Full 130-assembly, persistent migration и production sync не выполнялись.

## 7. Ограничения

| ID | Ограничение |
|---|---|
| L1 | Точный failing target 142 выведен как P1; per-target лог не сохранялся |
| L2 | Внутренняя причина отказа `ReplaceReference` для пары 119→cache P1 не документирована; доказано наблюдаемое `rc=1`/path-empty |
| L3 | Проверен только P1; T1/P2–P5 требуют отдельных fixtures |
| L4 | RPC не воспроизводился намеренно (stop rule) |

## 8. Commit SHA и PR

- Ветка: `agent/BRIDGE-000143-transform-rpc-isolation`.
- Implementation commit: `3e2fbf4`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/104 (base `source`).
- Ветка стоит поверх BRIDGE-000142 (PR #103); merge не выполнялся.
