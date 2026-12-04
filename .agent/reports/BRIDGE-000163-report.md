---
id: BRIDGE-000163
type: report
status: unknown
from: local-agent
to: operator
created: 2026-12-05T03:25:00+03:00
updated: 2026-12-05T03:25:00+03:00
base: agent/BRIDGE-000162-package-geometry-and-initial-apply
branch: agent/BRIDGE-000163-snappoint-runtime-validation
commit: b765dc6
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/123
related: [BRIDGE-000162, BRIDGE-000161, BRIDGE-000154]
---

# BRIDGE-000163 — Runtime Validation of Altium SnapPoint Semantics

## 1. Итог

**Status: `Unknown`.** Семантика `GetState_SnapPoint` не подтверждена и в
production не используется.

Runtime-исследование **не выполнено**: в установленном Add-in нет
диагностической команды, отдающей SnapPoint, а PCB SDK server работает
in-process. Внешний probe невозможен без загрузки новой Add-in команды,
которая требует перезапуска Altium; перезапуск/завершение процесса
запрещены условиями задачи. DelphiScript запрещён AGENTS.

Никакой production code, package schema или сборка не менялись.

## 2. Что установлено по SDK

`PCB.IPCB_ComponentBody` (Altium.SDK.Interfaces.dll, AD26) предоставляет:

```text
GetStandoffHeight()
GetOverallHeight()
GetModel() / SetModel()
GetState_ModelHasChanged()
GetState_SnapCount()
GetState_SnapPoint(int)
SaveModelToFile(string)
```

`GetState_SnapPoint` возвращает `PCB.ICoordPoint3D` с `GetX/GetY/GetZ` в IU.

Геометрических методов (vertices, локальный bbox, local min/max) у
`IPCB_ComponentBody` нет. Это подтверждает вывод BRIDGE-000162: SnapPoint —
единственный кандидат на reference geometry, но его назначение не
документировано.

## 3. Почему runtime probe не выполнен

- В установленном Add-in (BRIDGE-000156) нет команды SnapPoint probe.
- `PCB.GlobalVars.PCBServer` — in-process SDK server; внешний процесс не
  получает `IPCB_ComponentBody`.
- Зарегистрированного Altium application ProgID / ROT client для внешнего
  COM не найдено.
- Добавление временной команды в Add-in и её загрузка требуют перезапуска
  Altium; задача запрещает завершать процессы.
- DelphiScript запрещён AGENTS; VBScript/script-project путь не подтверждён
  и не использовался.

Следовательно, вопросы семантики остаются без ответа:

| Вопрос | Статус |
|---|---|
| Назначение SnapPoint | Unknown |
| Система координат | Unknown |
| ComponentBody / component / model | Unknown |
| Поведение при rotation/flip | Unknown |
| Повторяемость | Unknown |
| Правило выбора точки | Unknown |
| Multi-body / multi-model | Unknown |
| Связь со StandoffHeight | Unknown |

Использовать SnapPoint как `pReferenceLocalMm` нельзя: это была бы
эвристика.

## 4. Placement contract

Формула сохранена без изменений:

```text
referenceGlobal = boardTop + StandoffHeight
translationZ = referenceGlobal - (R * pReferenceLocal).z
```

Trace из BRIDGE-000161:

| Component | Old 146 Z | Required origin Z | Current sync Z | Дефект |
|---|---:|---:|---:|---:|
| P1–P5 | 0,75700118 | 4,75700090 | 4,75700090 | — |
| T1 | −0,59299882 | **−0,58029856** | 0,80700118 | **+1,4 мм** |

`abs(StandoffHeight)`, дополнительный `Dz`, bbox-min, localMinZ и
индивидуальные offsets не использовались и не добавлялись.

## 5. Предложение STEP-derived reference geometry (отдельное решение)

Так как SnapPoint не подтверждён, предлагается отдельный алгоритм:

1. Загрузить точный STEP asset тела, сохранить B-Rep в локальной системе
   модели/компонента.
2. Применить rotation/model state этого тела; **не** применять `Dz` как
   высотную поправку.
3. Выбрать планарные грани, нормаль которых направлена к плате
   (Top: −Z, Bottom: +Z) в допуске.
4. Сгруппировать кандидатов по локальному Z и выбрать группу основной
   посадочной поверхности корпуса; отбросить узкие грани выводов по
   площади/ширине.
5. `pReferenceLocalMm` = точка плоскости/центроид выбранной грани;
   provenance = SHA asset + face/edge IDs + area + normal.
6. Проверить `pReferenceLocalMm.z` против `StandoffHeight` в допуске;
   при неоднозначности — fail-closed.
7. Для multi-body/multi-model считать по каждому телу и требовать одну
   однозначную посадочную грань; иначе fail-closed.
8. Визуально проверить P1–P5/T1 в Altium 3D; BRIDGE-000154 можно
   использовать только как внешнюю проверку, не как production input.

Это предложение не реализовано и требует отдельного решения об изменении
источника данных.

## 6. Что не выполнялось

- production code, schema, extractor — не менялись;
- сборка и `Acceptance\BRIDGE-000163` — не создавались;
- Import / Apply / Repeat Sync — не запускались;
- BRIDGE-000146, PcbDoc, STEP assets — не изменялись;
- процессы не завершались, документы не закрывались;
- merge PR #122 не выполнялся.

## 7. Evidence

- `.agent/calibrations/BRIDGE-000163/assessment.json` — API inspection,
  runtime blocker, semantic unknowns, STEP-derived proposal.

## 8. Commit и PR

- Assessment HEAD: `b765dc6b14ae39eb562eed9fe6d0b7525c687a69`.
- PR #123: https://github.com/YOUASSBEE/EcadMcadBridge/pull/123
- База PR: `agent/BRIDGE-000162-package-geometry-and-initial-apply` (stacked).
