---
id: BRIDGE-000135
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-04T04:20:00+03:00
updated: 2026-12-04T04:20:00+03:00
base: source
branch: agent/BRIDGE-000135-tht-components
commit: 21ce8ef
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/96
related: [BRIDGE-000134, BRIDGE-000133, BRIDGE-000128, BRIDGE-000121, BRIDGE-000119]
---

# BRIDGE-000135 — THT Components on Persisted Perforated PCB

## 1. Итог

**Status: `partial`.**

Создана новая Bridge-owned SOLIDWORKS Assembly
`Acceptance\BRIDGE-000135\tht-pcb-assembly.SLDASM` из проверенной PCB
BRIDGE-000134 и шести компонентов:

- PCB (перфорированная плата, 19 отверстий);
- T1;
- P1, P2, P3, P4, P5.

Результат:

- 7 top-level components (PCB + 6);
- все 7 transforms совпали с ранее подтверждёнными (7/7);
- Save/Reopen: 7/7 components, IDs `27–33` стабильны;
- второй Reopen: 7/7 components, transforms 7/7 стабильны, ничего не suppressed;
- 6 скриншотов реального окна SOLIDWORKS.

`partial`, а не `passed`: независимый drill center P2/P4 не подтверждён,
и физическое прохождение выводов через отверстия не доказано. Assembly
является визуально проверяемой, но не доказательством полной THT-посадки.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000135/preflight.json`.

- PID **33356**, `Responding=True`, revision **34.3.2**;
- второй экземпляр SOLIDWORKS не запускался;
- пользовательские документы не закрывались;
- PCB Part SHA-256:
  `3ade78d5301c30ec375a96627a6ad523ca54ca46e85b798ffd22f6e5e06e1441`
  (совпадает с BRIDGE-000134);
- PCB STEP SHA-256:
  `f67fa09972f5de86f7041530e7e883f01952f41be4a3560ae0dd5ad2788c8c59`;
- PCB geometry: **1 solid body, 19 цилиндров**,
  bbox `0,0,-1.614002 … 70,50,0`.

PCB не перестраивалась и не изменялась: в 135 скопирован бинарно тот же Part.

## 3. Состав Assembly

Evidence: `.agent/calibrations/BRIDGE-000135/assembly-composition.json`.

| Designator | Роль | Модель |
|---|---|---|
| PCB | перфорированная плата BRIDGE-000134 | `Acceptance\BRIDGE-000135\solid-fifteen-holes.SLDPRT` |
| T1 | трансформатор | `sub-T1.SLDASM` (та же модель, что в 128) |
| P1 | 2-pin THT | `ec63f305…SLDPRT` (та же модель, что в 128) |
| P2 | 2-pin THT | `ec63f305…SLDPRT` |
| P3 | 2-pin THT | `ec63f305…SLDPRT` |
| P4 | 2-pin THT | `ec63f305…SLDPRT` |
| P5 | 2-pin THT | `ec63f305…SLDPRT` |

Модели не заменялись аналогами: использованы ровно те native Part/Sub-assembly,
что и в проверенной сборке BRIDGE-000128.

## 4. Placement transforms

Evidence: `.agent/calibrations/BRIDGE-000135/placement-transforms.json`.

Источник — `MathTransform.ArrayData` из BRIDGE-000128, применён без изменений.
Формат: 0–8 rotation, 9–11 translation (метры), 12 scale, 13–15 zero.

| Designator | ID | Translation, мм |
|---|---|---|
| PCB | 27 | `0, 0, +0.807001` |
| P1 | 28 | `3.900007, 29.599999, 4.757001` |
| P2 | 29 | `66.100007, 33.710001, 4.757001` |
| P3 | 30 | `3.900007, 21.990000, 4.757001` |
| P4 | 31 | `66.100007, 26.100001, 4.757001` |
| P5 | 32 | `3.900007, 14.390000, 4.757001` |
| T1 | 33 | `33.585480, 42.544263, +0.807001` |

Все 7/7 transforms совпали с ожидаемыми с допуском `1e-9`.

## 5. P2/P4

P2/P4 размещены по текущим **Pad-origin** координатам:

- P2 `(66.100007, 33.710001)`;
- P4 `(66.100007, 26.100001)`.

Коррекция `0.3 мм`, зеркальная коррекция и любые эмпирические смещения
**не применялись**. Независимый drill center P2/P4 не подтверждён:
Altium SDK даёт только Pad origin.

## 6. Save / Reopen

Evidence: `.agent/calibrations/BRIDGE-000135/save-reopen.json`.

| Проверка | Результат |
|---|---|
| Первый Reopen | 7/7 components, transforms 7/7 |
| Второй Reopen | 7/7 components |
| Component IDs | `27,28,29,30,31,32,33` — стабильны |
| Transforms после второго Reopen | 7/7 стабильны |
| Suppressed components | нет |
| Случайные перемещения | не обнаружены |

Assembly сохранена и открыта повторно дважды.

## 7. Скриншоты

Evidence: `.agent/calibrations/BRIDGE-000135/screenshots.json`.
BMP 1600×1000, PNG-превью 1000×625.

| Вид | Файл |
|---|---|
| Изометрия | `asm-isometric.bmp` / `.png` |
| Сверху (план) | `asm-top.bmp` / `.png` |
| Снизу | `asm-bottom.bmp` / `.png` |
| Сбоку | `asm-side.bmp` / `.png` |
| Крупно T1 | `asm-t1.bmp` / `.png` |
| Крупно P1–P5 | `asm-p1-p5.bmp` / `.png` |

На изометрии и плане видно, что корпуса T1 и P1–P5 стоят над своими
отверстиями; на виде снизу видны ответные отверстия/выводы.
На close-up P1–P5 видно совмещение контактов с отверстиями.

## 8. SHA-256 артефактов

| Артефакт | SHA-256 |
|---|---|
| `tht-pcb-assembly.SLDASM` | `fe554c14e27ee8936b6a4799c3ea25e4b406c97d989f4d08ba3066eec75f25e1` |
| `solid-fifteen-holes.SLDPRT` | `3ade78d5301c30ec375a96627a6ad523ca54ca46e85b798ffd22f6e5e06e1441` |
| `assembly-result.json` | `6473e6fd8ab6a35cac4efdf6bda217eeda812d1eeed6c7b2859b5090f77207c7` |
| `second-reopen.json` | `a697b02486c47a1920f08aafa0de06387509de36bb736b4bfc338ab958229633` |
| `pcb-preflight.json` | `335663411cdbba4c5a0c386d56b2a47a5a24fc16931d2b6c9998cf4bbfae919c` |

## 9. Известные ограничения

Evidence: `.agent/calibrations/BRIDGE-000135/limitations.json`.

| ID | Ограничение | Причина |
|---|---|---|
| L1 | drill center | Altium SDK даёт Pad origin, не независимый drill center |
| L2 | P2/P4 | Размещены по Pad origin без коррекции; drill center не подтверждён |
| L3 | lead geometry | Визуальная посадка не доказывает физическое прохождение выводов |
| L4 | external refs | T1/P1–P5 ссылаются на те же native-модели, что 128, из Temp-папок; identity сохранена, но ссылки внешние |
| L5 | scope | Bottom placement и production не активировались |

## 10. Изменённые файлы

- `.agent/SDK_API_LEDGER.md` — S-026.
- `.agent/calibrations/BRIDGE-000135/preflight.json`
- `.agent/calibrations/BRIDGE-000135/assembly-composition.json`
- `.agent/calibrations/BRIDGE-000135/placement-transforms.json`
- `.agent/calibrations/BRIDGE-000135/save-reopen.json`
- `.agent/calibrations/BRIDGE-000135/limitations.json`
- `.agent/calibrations/BRIDGE-000135/screenshots.json`
- `.agent/reports/BRIDGE-000135-report.md`

## 11. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**, SOLIDWORKS **439/439**,
  всего **1042/1042**.
- Исходный PcbDoc SHA: `0B3D67B6…D167F` — не изменена.
- Board STEP SHA: `8fd153c2…b2fc` — не изменён.
- Артефакты 119–134 не изменялись.
- Bottom placement не включался; merge не выполнялся.

## 12. Commit SHA и PR

- Ветка: `agent/BRIDGE-000135-tht-components`.
- Implementation commit: `21ce8ef`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/96 (base `source`).
- Ветка стоит поверх BRIDGE-000133/000134 (PR #95); merge не выполнялся.

## 13. История

1. Preflight: PID 33356, PCB 1 solid / 19 cylinders, SHA совпал с 134.
2. Извлёк точные модели и transforms из проверенной сборки 128.
3. Создал Assembly, добавил PCB + T1 + P1–P5.
4. Save/Reopen ×2: 7/7 components, IDs 27–33, transforms стабильны.
5. Сделал 6 скриншотов.
