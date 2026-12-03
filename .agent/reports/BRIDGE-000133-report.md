---
id: BRIDGE-000133
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-04T02:30:00+03:00
updated: 2026-12-04T02:30:00+03:00
base: source
branch: agent/BRIDGE-000133-api-body-persistence
commit: 3e927ef
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/95
related: [BRIDGE-000132, BRIDGE-000131, BRIDGE-000130]
---

# BRIDGE-000133 — SOLIDWORKS API body persistence

## 1. Итог

**Status: `blocked`** — persistence method не найден.

Preflight чистой сессии прошёл: PID **33356**, revision 34.3.2, 0 документов.
Один persistence fixture выполнен: `Operations2(SWBODYCUT)` успешен
(5 цилиндров), но `CreateFeatureFromBody3` создал surface-imported feature
с **0 solid bodies**. После Save/Reopen Part содержит 0 solid bodies.
Масштабирование до 15 отверстий не выполнялось.

## 2. Проверенные API-методы

Evidence: `.agent/calibrations/BRIDGE-000133/api-persistence-methods.json`.

| Метод | Доступен | Комментарий |
|---|---|---|
| `IPartDoc.CreateFeatureFromBody4(IBody2, bool makeSolid, int options)` | да | **Основной кандидат**; принимает Body2 и создаёт Part feature. |
| `IPartDoc.CreateFeatureFromBody3(object, bool, int)` | да | Альтернативный кандидат. |
| `IPartDoc.CreateFeatureFromBody2(object, bool)` | да | Альтернативный кандидат. |
| `IPartDoc.CreateFeatureFromBody(object)` | да | Старейший вариант. |
| `IBody2.CreateBaseFeature(object)` | да | **Уже дал RPC_E_SERVERFAULT** в 132; не повторять. |
| `IFeatureManager.InsertImportedFeature(string, out int)` | да | Принимает путь к файлу, не API body. |

Контракт: target — Part; body — валидный `Body2` текущей API-сессии;
`makeSolid=true` создаёт solid feature.

## 3. Состояние сессии

Evidence: `.agent/calibrations/BRIDGE-000133/session-state.json`.

- PID 13464, запущен 2026-12-03 11:30:48;
- процесс отвечает;
- это та же сессия, где 132 получил RPC на `CreateBaseFeature`;
- чистой сессии нет;
- COM-вызовов в 133 не выполнялось.

## 4. Что выполнено в runtime

- Preflight: PID 33356, revision 34.3.2, 0 документов.
- Persistence fixture создан и запущен.
- Один cut выполнен: `error=0`, 5 цилиндров на API body.
- `CreateFeatureFromBody3` создал feature, но Part содержит 0 solid bodies.
- Save/Reopen выполнен: 0 solid bodies, 0 цилиндров.
- Скриншоты и Assembly не создавались.
- Исходный PcbDoc/STEP и артефакты 119–132 не изменялись.
- Bottom placement не включался.

## 5. Следующее необходимое действие

1. Найти документированный способ передать API body в Part с сохранением
   solid body (текущий `CreateFeatureFromBody3/2` даёт surface feature).
2. Проверить `CreateFeatureFromBody4` в версии interop, где он доступен,
   либо другой документированный вариант.
3. После успешного одного cut — масштабировать до 15.

## 6. Blockers

| ID | Область | Что нужно |
|---|---|---|
| B1 | persistence method | `CreateFeatureFromBody3/2` создаёт surface-imported feature с 0 solid bodies; `CreateBaseFeature` ранее дал RPC; `CreateFeatureFromBody4` недоступен в compile-time interop. |
| B2 | runtime fixture | Выполнен: один cut успешен, но Part сохраняет 0 solid bodies. |
| B3 | scaling | 15 отверстий не масштабировались, пока не работает persistence. |

## 6a. Runtime fixture (продолжение)

- Preflight: PID **33356** (отличается от 13464), revision 34.3.2, 0 документов.
- Исходное тело: 4 цилиндра, bbox `0,0,-1.614002 … 70,50,0`.
- `Copy2(true)` + один `Operations2(SWBODYCUT)`: `error=0`, 5 цилиндров.
- `CreateFeatureFromBody3(apiBody,true,0)`: feature
  `Поверхность-Импортированный1`, **0 solid bodies**.
- Save/Reopen: Part открылся, но **0 solid bodies**, 0 цилиндров, bbox null.
- RPC не возник; COM-сессия осталась доступной.

Evidence:

- `.agent/calibrations/BRIDGE-000133/runtime-preflight.json`
- `.agent/calibrations/BRIDGE-000133/one-hole-fixture.json`

Part/STEP сохранены как диагностические:

- `persistence-one-hole.SLDPRT`;
- `persistence-one-hole.step`.

Они **не являются валидной PCB** и не используются.

## 7. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- Исходная PCB SHA: `0B3D67B6…D167F` — не изменена.

## 8. Deliverables

- `.agent/calibrations/BRIDGE-000133/api-persistence-methods.json`
- `.agent/calibrations/BRIDGE-000133/session-state.json`
- `.agent/calibrations/BRIDGE-000133/blockers.json`
- `.agent/reports/BRIDGE-000133-report.md`

## 9. Commit SHA and PR

- Implementation/report commit: `7e1660b`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/95 (base `source`).
- Ветка стоит поверх BRIDGE-000132 (#94); merge не выполнялся.

## 10. История

1. Подтвердил наличие `CreateFeatureFromBody4` и альтернатив.
2. Проверил, что SOLIDWORKS PID 13464 — сессия после RPC 132.
3. По правилу безопасности не делал COM-вызовов.
4. Запросил ручной restart сессии.
