---
id: BRIDGE-000132
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-04T01:30:00+03:00
updated: 2026-12-04T01:30:00+03:00
base: source
branch: agent/BRIDGE-000132-boolean-holes
commit: c4e0194
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/94
related: [BRIDGE-000131, BRIDGE-000130, BRIDGE-000129, BRIDGE-000128]
---

# BRIDGE-000132 — PCB Boolean hole construction

## 1. Итог

**Status: `blocked`.**

Булево вычитание работает:

- один тест-отверстие T1/5 успешно вырезано;
- все 15 `Operations2(SWBODYCUT)` вернули `error=0`;
- итоговое тело содержит 19 цилиндров (4 corner + 15 THT), bbox не изменился.

Но **сохранение результата невозможно**: `IBody2.CreateBaseFeature`
вызвал `RPC_E_SERVERFAULT (0x80010105)`. Все COM-вызовы немедленно
остановлены; повтор не выполнялся, процесс не завершался.

## 2. Проверенный API и контракт

- `IBody2.Copy2(true)` — получает API body из импортированного тела.
- `IModeler.CreateBodyFromCyl(double[])` — цилиндрический tool body
  в глобальных координатах:
  `[cx, cy, cz, ax, ay, az, radius, height]`.
- `IBody2.Operations2((int)swBodyOperationType_e.SWBODYCUT, tool, out error)`.

Применение `Operations2` напрямую к импортированному телу возвращает
`swBodyOperationNonApiBody (1)`. Поэтому используется `Copy2`.

## 3. Тест одного отверстия

Evidence: `.agent/calibrations/BRIDGE-000132/boolean-single-hole-test.json`.

- Pad T1/5: (41.775471, 38.104265) mm, r=0.75 мм;
- tool: axis −Z, height 3 мм, center Z +0.5 мм;
- before: 4 cylinders, bbox `0,0,-1.614002 … 70,50,0`;
- operation error: **0**;
- after: **5 cylinders**, bbox не изменился.

## 4. Все 15 отверстий

Evidence: `.agent/calibrations/BRIDGE-000132/boolean-all-holes.json`.

- 15/15 cut operations: `error=0`;
- cylinders = **19** (4 corner + 15 THT);
- bbox исходной платы сохранён.

## 5. RPC на сохранении

Evidence: `.agent/calibrations/BRIDGE-000132/rpc.json`.

```text
IBody2.CreateBaseFeature -> RPC_E_SERVERFAULT (0x80010105)
```

Действия:

- COM-вызовы остановлены немедленно;
- повторного вызова не было;
- процесс SOLIDWORKS не завершался;
- документы автоматически не закрывались;
- пользовательские документы не затрагивались.

Из-за RPC не созданы:

- native Part;
- STEP;
- verification после Reopen;
- скриншоты;
- Assembly.

## 6. Blockers

| ID | Область | Что нужно |
|---|---|---|
| B1 | persistence | `CreateBaseFeature` падает с RPC; нужен другой документированный способ сохранить API body в Part. |
| B2 | imported body | Прямой `Operations2` на импортированном теле = NonApiBody; обязателен `Copy2`. |
| B3 | verification | Без persisted PCB нет проверки отверстий и Save/Reopen. |
| B4 | drill center | SDK даёт Pad origin, не независимый drill center. |

## 7. Ограничения

- Исходный PcbDoc/STEP не изменялись.
- Baseline 119–131 не изменялись.
- Assembly не создавалась.
- Bottom placement не включался.
- Merge не выполнялся.

## 8. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- Исходная PCB SHA: `0B3D67B6…D167F` — не изменена.

## 9. Deliverables

- `.agent/calibrations/BRIDGE-000132/boolean-single-hole-test.json`
- `.agent/calibrations/BRIDGE-000132/boolean-all-holes.json`
- `.agent/calibrations/BRIDGE-000132/rpc.json`
- `.agent/calibrations/BRIDGE-000132/blockers.json`
- `.agent/reports/BRIDGE-000132-report.md`

## 10. Commit SHA and PR

- Implementation/report commit: `c4e0194`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/94 (base `source`).
- Ветка стоит поверх BRIDGE-000131 (#93); merge не выполнялся.

## 11. История

1. Проверил один cut на copied API body — успех, 5 цилиндров.
2. Выполнил 15 cut — успех, 19 цилиндров.
3. `CreateBaseFeature` вызвал RPC_E_SERVERFAULT.
4. Немедленно остановил COM; повтор и завершение процесса не выполнялись.
