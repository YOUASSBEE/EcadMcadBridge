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
commit: 7e1660b
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/95
related: [BRIDGE-000132, BRIDGE-000131, BRIDGE-000130]
---

# BRIDGE-000133 — SOLIDWORKS API body persistence

## 1. Итог

**Status: `blocked`** — требуется чистая SOLIDWORKS-сессия.

BRIDGE-000132 завершился `RPC_E_SERVERFAULT (0x80010105)` на
`IBody2.CreateBaseFeature`. Единственный процесс SOLIDWORKS —
PID 13464 — это та же сессия. По правилу задачи после RPC нельзя делать
дальнейшие COM-вызовы в этой сессии. Поэтому persistence fixture не
запускался, COM-вызовов в 133 не было.

Документированный кандидат найден: **`IPartDoc.CreateFeatureFromBody4`**.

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

## 4. Что не выполнялось

- Persistence fixture не создан и не запущен.
- Один cut и 15 cuts не пересохранялись.
- Save/Reopen не выполнялись.
- Скриншоты не создавались.
- Assembly не создавалась.
- Исходный PcbDoc/STEP и артефакты 119–132 не изменялись.
- Bottom placement не включался.

## 5. Требуемое действие оператора

1. Вручную закрыть/перезапустить SOLIDWORKS (PID 13464).
2. Сообщить, что чистая сессия готова.
3. После этого выполнить fixture:
   - новый Part;
   - `Copy2(true)` исходного board body;
   - один `Operations2(SWBODYCUT)`;
   - `IPartDoc.CreateFeatureFromBody4(apiBody, true, 0)`;
   - Save/Close/Reopen;
   - проверить bbox, 4 corner holes, 1 тестовое отверстие.
4. Если один cut сохранится — повторить для 15 отверстий.

## 6. Blockers

| ID | Область | Что нужно |
|---|---|---|
| B1 | clean session | PID 13464 — сессия после RPC; нужен ручной restart. |
| B2 | runtime fixture | Не запускался; нет COM-вызовов в 133. |
| B3 | persistence | `CreateFeatureFromBody4` ещё не проверен. |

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
