---
id: BRIDGE-000166
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-05T02:00:00+03:00
updated: 2026-12-05T02:00:00+03:00
base: agent/BRIDGE-000165-step-reference-geometry
branch: agent/BRIDGE-000166-controlled-placement-fixture
commit: 580b81f
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/126
related: [BRIDGE-000165, BRIDGE-000164, BRIDGE-000163]
---

# BRIDGE-000166 — Controlled Altium Placement Semantics

## 1. Итог

**Status: `blocked` на `fixture-harness-not-available`.**

Контролируемый fixture **не создавался**, runtime-эксперименты не
выполнялись. Причина не в отсутствии идей, а в отсутствии безопасного
исполняемого harness:

- нет существующей команды, которая копирует PcbDoc, открывает копию,
  меняет только копию (`StandoffHeight`, rotation, flip), сохраняет
  варианты и экспортирует 3D STEP для измерения;
- добавление такой команды требует нового Add-in build и **ещё одного
  штатного перезапуска Altium**;
- production placement/schema/sync менять нельзя;
- измерение физического положения через STEP export технически возможно,
  но должно быть реализовано как отдельная временная команда.

Поэтому `production` не изменялся, оригинальный PcbDoc не тронут,
fixture не создан.

## 2. Что подтверждено по API

| Возможность | API | Статус |
|---|---|---|
| Читать/писать StandoffHeight | `IPCB_ComponentBody.Get/SetStandoffHeight` | confirmed |
| Читать/писать model state | `GetModel/SetModel`, `IPCB_Model.GetState/SetState` | confirmed |
| Вращать/переворачивать component | `IPCB_Component.SetState_Rotation`, `FlipComponent` | confirmed |
| Экспорт 3D | `Board3DModelExporter` (selected components) | confirmed |
| Парсинг STEP transforms | CadQuery/OCCT | confirmed (BRIDGE-000165) |
| Физическое положение через документированный property | — | **не подтверждено**; кандидат — STEP export |

То есть технически fixture возможен, но требует нового временного
Add-in harness и перезапуска. В рамках текущей задачи такого harness нет.

## 3. Предлагаемый fixture

Копия: `Acceptance\BRIDGE-000166\fixture.PcbDoc` (никогда не оригинал).

Компоненты:

- P1/P5 — THT с корпусом и выводами;
- T1 — трансформатор, multi-solid;
- C12 — SMD с двумя близкими нижними уровнями;
- L1 — multi-solid inductor;
- Q1 — multi-lead;
- J1 — STEP parse failure (контроль Unknown).

Тесты:

1. baseline;
2. rotation 0/90/180/270 для P1 и C12;
3. StandoffHeight ± известная дельта для P1/C12;
4. flip на Bottom (research only, не production);
5. T1 baseline + rotation;
6. L1/Q1 multi-solid;
7. J1 Unknown.

Измерение:

- выбрать **только один** компонент;
- экспортировать 3D STEP;
- восстановить selection;
- распарсить CadQuery и получить bbox/контактные грани в board frame;
- при необходимости — Altium 3D screenshots.

Это даст фактические координаты, а не догадки.

## 4. Почему это не выполнено сейчас

1. В установленном Add-in (BRIDGE-000163 diagnostic) нет команды
   создания/мутации fixture.
2. Добавление команды — изменение Add-in, требующее build + restart.
   Задача не даёт отдельного разрешения на ещё один перезапуск и не
   определяет, можно ли менять копию PcbDoc через Add-in.
3. Измерение через STEP export требует реализации выбора компонента,
   экспорта и восстановления selection; это новый harness.
4. Без harness любые «измерения» были бы симуляцией или догадкой, что
   запрещено.

## 5. Что нужно для разблокировки

Отдельное разрешение оператора на:

1. временную Add-in команду `BRIDGE-000166 fixture` (создать копию,
   менять только копию, сохранять варианты, экспортировать STEP);
2. один штатный перезапуск Altium;
3. запись вариантов в `Acceptance\BRIDGE-000166\variants`;
4. измерение через per-component STEP export + CadQuery.

После этого можно провести этапы A–D и ответить на вопросы о семантике
StandoffHeight.

## 6. Что не выполнялось

- fixture/PcbDoc-копия — не создавались;
- StandoffHeight/rotation/flip — не менялись;
- 3D STEP/SOLIDWORKS assembly — не создавались;
- Import/Apply/Repeat Sync — не запускались;
- Bottom placement — не активировался;
- production code/schema/placement/sync — не менялись;
- BRIDGE-000146, исходный PcbDoc, STEP assets — не изменялись;
- процессы не завершались, документы не закрывались;
- merge не выполнялся.

## 7. Evidence

- `.agent/calibrations/BRIDGE-000166/assessment.json` — API capability,
  blocker, proposed fixture plan.
- BRIDGE-000164/165 evidence — SnapPoint/STEP conclusions.

## 8. Commit и PR

- Assessment HEAD: `580b81fe0d7c88efb175c5f9aca63203f7e3650b`.
- PR #126: https://github.com/YOUASSBEE/EcadMcadBridge/pull/126
- База PR: `agent/BRIDGE-000165-step-reference-geometry` (stacked).
