---
id: BRIDGE-000110
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-03T04:30:00+03:00
updated: 2026-12-03T04:30:00+03:00
base: source
branch: agent/BRIDGE-000110-two-sided-assembly
commit: 1e4d736296b478f0d02e9cdf49e3f271ff4960ec
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/73
related: [BRIDGE-000108, BRIDGE-000109]
---

# BRIDGE-000110 — Two-sided assembly of `Dev_board.PcbDoc`

## 1. Итог и статус

**Статус: `blocked`.** Инвентаризация платы выполнена, координатный контракт
восстановлен для Top и для Bottom по D-024, но двухсторонняя сборка не может быть
построена текущим production-пайплайном без нарушения двух жёстких контрактов:

1. Экспорт Exchange Package **жёстко Top-only** — Bottom-компоненты и Bottom-тела
   отбрасываются до записи пакета.
2. SOLIDWORKS placement **жёстко Top-only** — Bottom требует per-footprint
   калибровки по D-024, записей калибровки для этой платы нет.

Дополнительно: у 33 компонентов отсутствует явная высота, у 114 высота Altium
расходится с STEP bbox, у 2 компонентов нет STEP-модели (только basic 3D).

Runtime не запускался: Top-only экспорт молча исключил бы 18 Bottom-компонентов, что
запрещено разделом 8 задачи. Исходная плата не изменялась; SHA подтверждён.

## 2. Git и зависимости

- Ветка: `agent/BRIDGE-000110-two-sided-assembly` от `576465d` (BRIDGE-000109).
- `source` не изменялся, merge не выполнялся, PR #67–#72 открыты.
- Текущий код не менялся (только отчёт): `dotnet build -c Release` — 0 errors,
  0 warnings; `dotnet test` — 996 passed (Core 241, Altium 320, SOLIDWORKS 435).
- Рабочая копия платы: `%TEMP%\bridge-110-runtime\Dev_board.working.PcbDoc`
  (byte-identical; после инспекции закрыта в Altium без сохранения).

## 3. Целостность исходной платы

| Проверка | Значение |
|---|---|
| Путь | `D:\Git\Projects\mdm15-1v05m_electric\Dev_board.PcbDoc` |
| SHA-256 до | `0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F` |
| SHA-256 после инспекции | `0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F` |
| LastWriteTime | 24.11.2026 02:44:59 (не изменился) |
| Рабочая копия | SHA совпадает с оригиналом; открывалась только копия, оригинал не сохранялся |

## 4. Инвентаризация платы

Источник значений: Altium SDK через `pcb_get_board_statistics`,
`pcb_get_board_outline`, `pcb_get_board_regions`, `pcb_get_components`,
`pcb_get_layer_stackup`, `pcb_get_vias`, `pcb_get_pad_properties`.

| Свойство | Значение | Тип |
|---|---|---|
| Размер | 70.00001 × 50.000002 мм | явное (outline bbox) |
| Outline | 4 линейных сегмента, замкнут; прямоугольник (25.4,25.4)→(95.4,75.4) | явное |
| Внутренние cutouts | не найдены: `pcb_get_board_regions` — один Layer Stack Region, без cutout-регионов | явное |
| Слои | 4 copper (Top / Mid2 / Mid3 / Bottom) | явное |
| Толщина | ~1.614 мм: dielectrics 0.327+0.830001+0.327 + copper 4×0.030–0.035 | **derived** (stackup) |
| Vias | 1304: 1301×Ø0.2 мм, 3×Ø0.3 мм | явное |
| Pads | 352: 337 SMD без отверстия; 15 THT (3×1.2, 10×1.4, 2×1.5 мм); plating (PTH/NPTH) этим API не различается | явное / plating unknown |
| Tracks / polygons / fills / texts | 2240 / 33 / 10 / 262 | явное |
| Монтажные отверстия в подложке | не найдены (нет cutout-регионов; среди vias нет Ø≥1 мм) | явное (по regions/vias) |

**Ограничение:** board STEP этой платы в рамках задачи не экспортировался
(Top-only пакет не создавался), поэтому подложка независимо в SOLIDWORKS не
проверялась. Отверстия THT-падов — отверстия компонентов, не подложки.

### Компоненты

| Показатель | Значение |
|---|---|
| Всего | 130 |
| Top | 112 |
| Bottom | **18** |
| Уникальных footprint | 27 |
| С STEP-моделью | 128 |
| Без STEP (basic 3D) | 2: **T2** (`PA0173NL`), **L2** (`SMD3x3(1212)`) |
| Явная высота = 0 (нет) | 33 |
| Высота Altium ≠ STEP bbox | 114 |
| Высота Altium = STEP bbox | 16 |

**Bottom-компоненты (18):**

| Designator | Footprint | X | Y | Rot | height_mm | model_height_mm |
|---|---|---:|---:|---:|---:|---:|
| C34 | CAP 0402_1005 | 81.950 | 66.375 | 180 | 0.520 | 0.524 |
| C35 | CAP 0402_1005 | 68.298 | 68.500 | 270 | 0.520 | 0.524 |
| C36 | CAP 0402_1005 | 74.404 | 67.300 | 270 | 0.520 | 0.524 |
| C37 | CAP 0402_1005 | 82.000 | 70.031 | 180 | 0.520 | 0.524 |
| D9 | SOD323 | 70.776 | 65.271 | 180 | 1.100 | 1.100 |
| R43…R53 (11 шт.) | RES 0402_1005 | 68.298…81.800 | 63.946…68.804 | 0/90/180 | 0.400 | 0.350 |
| U11 | WDFN-8(2x2) | 79.177 | 65.650 | 270 | **0** | 0.920 |
| U12 | WDFN-8(2x2) | 79.200 | 68.150 | 270 | **0** | 0.920 |

## 5. Высоты и origin: подтверждённое и отсутствующее

### 5.1 Нет явной высоты (33) — не подставлять догадку

`C3, C4, C5, J1, J2, L1, P1, P2, P3, P4, P5, Q1, Q2, Q3, Q4, Q5, Q6, T1, T2,
U1, U10, U11, U12, U2, U3, U4, U5, U6, U7, U8, U9, UA1, UA2`

Для них известна только STEP bbox-высота (`model_height_mm`), но связь bbox с
посадочной плоскостью не подтверждена. По разделу 4 задачи такие компоненты не
получают «придуманную» высоту и не считаются геометрически подтверждёнными.

### 5.2 Высота Altium расходится с STEP bbox (114)

Все, кроме 16 совпадений `C1, C2, C6, C11, D1–D9, L2, R27, R35`:
`C3,C4,C5,C7…C37, J1,J2, L1, P1…P5, Q1…Q6, R1…R53, T1,T2, U1…U12, UA1,UA2`
(полный список — 114 designators; примеры: R×0402 0.400 vs 0.350; C×0402 0.520 vs
0.524; P1–P5 height=0 при model 8.55; T1 4.513 vs 0; J1/J2 1.25 vs 0).
Расхождение ≤0.1 мм для пассивных, но источник истины для Z не установлен.

### 5.3 STEP bbox как высота

Допустим только при доказанной связи model origin с посадочной плоскостью. Для этой
платы такая связь не измерялась; Top-формула использует per-component origin из
пакета, но Bottom-калибровка (D-024) отсутствует.

## 6. Координатный контракт

### 6.1 Подтверждено

- Board-local right-handed, мм; XY origin — минимум Outer-контура (25.4, 25.4) →
  локальные (0,0); оси +X/+Y совпадают с Altium; Z — вверх от Top.
- `TopSurfaceZ = +T/2`, `BottomSurfaceZ = −T/2`, T — толщина из snapshot
  (`BoardSnapshot.Properties.Thickness.Mm`); для этой платы derived ~1.614 мм.
- 1 IU = 0.00000254 мм; в матрицу идут только мм.
- Board occurrence — в начале координат assembly (identity transform), компоненты
  задаются относительно board origin, а не временного origin.
- Top: `d_top = Rz(−θ) · (ModelOrigin_XY − ComponentPosition_XY)`; model origin
  **не** совпадает с footprint origin (offset вычисляется per component из
  `sdkOrigin`; пример C32: origin (53.4,56.84) при position (53.4,56.84) и
  footprint bbox — offset зависит от body, не константа).
- Top transform: `T(P+d_top, T/2+Standoff) · Rz(θ) · T(−AssetOrigin)` (BRIDGE-000017/18).
- Bottom (D-024, контракт): `d_bottom_local = Rz(−θ)·(ModelOrigin_bottom − P_bottom)`;
  `d_bottom_board = (d_bottom_local.X, −d_bottom_local.Y)`; `e = d_bottom_board − d_top`;
  `M = T(P+e)·Rz(θ)·T(−P−e) · T(P+d_bottom_board, −T/2−Standoff)·Rx(180)·T(−AssetOrigin)`.
  Bottom rotation — только 0/90/180/270; model state должен быть нулевым.

### 6.2 Не подтверждено (блокер)

- Для Bottom нет записей D-024 (footprint/body/STEP SHA → offsets). Derived offsets
  из `sdkOrigin` не являются измеренной калибровкой; D-024 прямо запрещает
  использовать формулу без измерения и принимать `e.y=0` по умолчанию.
- Не подтверждена применимость знака Y и отсутствие скрытого Z-offset для
  произвольных library bodies этой платы.
- Толщина из stackup (1.614) не сверена с `BoardSnapshot.Properties.Thickness`
  (пакет не создавался) и с STEP-геометрией подложки.

## 7. Точные блокеры пайплайна

1. **Экспорт Top-only.**
   - `src/EcadMcadBridge.Altium/Application/ExportBoardSnapshotHandler.cs:152-153`
     всегда применяет `TopOnlySelectionFilter.Apply(...)`.
   - `src/EcadMcadBridge.Altium/Application/TopOnlySelection.cs:75-91` отбрасывает
     компоненты с `Side != Top` и тела с `!BodyTopOnly`;
     `TopOnlyPackageVerifier` (строки 127-163) отклоняет пакет с любым non-Top
     компонентом/телом.
   - `AltiumTopOnlySelectionReader` также помечает Bottom как `topOnly=false`.
   - Это не настройка: изменение требует правки Add-in, пересборки и **перезапуска
     Altium** (агент не перезапускает; нужно действие оператора).
2. **Placement Top-only.**
   - `src/EcadMcadBridge.SolidWorks/Placement/SolidWorksPlacementRequestBuilder.cs:315-325`
     — `SW-PLC-006`/`SW-PLC-007` для Bottom side/projection.
   - Строки 413/450 жёстко задают `ComponentSide.Top` и `BoardSide.Top`.
   - `PlacementTransformBuilder.BuildBottom` (Core, строки 142-193) требует
     `FootprintCalibration` с Top/Bottom offsets и отвергает ненулевой model state.
   - Model catalog остаётся `1.1.0`; `footprintCalibration` не реализован
     (D-024 §4: schema `1.2.0` только зарезервирована).
3. **Нет STEP для T2, L2.** `step_body_count=0`, только basic 3D bodies; в
   production STEP-импорт их не получит. Нужно либо заменить модели (изменение
   библиотеки/платы — не разрешено), либо явно исключить с пометкой unsupported.
4. **Высоты.** 33 без явной высоты, 114 mismatched; authoritative height для них
   отсутствует. Подстановка bbox-высоты без измерения посадки нарушает разделы 4/8.

## 8. Runtime acceptance: не выполнялся

Причина: без (а) двухстороннего экспорта и (б) калибровки Bottom нельзя собрать
двухстороннюю сборку. Запуск Top-only исказил бы результат (18 Bottom-компонентов
молча исключены), поэтому он не выполнялся; критерии Board geometry/placement/
Save/Reopen/NoOp остаются не подтверждёнными.

Состояние среды на момент инспекции: Altium Designer 26.12.2 (PID 10216, bridge
перезапущен через `app_recover_script` после внешнего рестарта), SOLIDWORKS 2026
SP3.2 (PID 7940, 488 МБ, чистая сессия). Рабочая копия PCB закрыта без сохранения;
исходная плата не изменялась.

## 9. Что требуется для продолжения (решение оператора)

1. **Разрешить изменение Add-in для two-sided export** (Top+Bottom компоненты и
   тела) и перезапустить Altium после установки новой сборки. Без этого пакет
   физически не может содержать Bottom.
2. **Дать/разрешить D-024 калибровку** для 4 Bottom-footprint'ов
   (`CAP 0402_1005`, `RES 0402_1005`, `SOD323`, `WDFN-8(2x2)`) с ключом
   footprint/body/STEP SHA и измеренными Top/Bottom offsets, либо отдельным ADR
   разрешить derived-калибровку с обязательной runtime-проверкой bbox/landmark.
   Также нужно решение по model state Bottom (U11/U12 имеют rotation 270 и
   sdkState; BuildBottom сейчас требует нулевой state).
3. **Утвердить источник высоты** для 33 designators (J1,J2,P1–P5,Q1–Q6,U1–U12,
   UA1/UA2,T1/T2,C3–C5,L1) и правило для 114 расхождений Altium/STEP.
4. **Решение по T2 (PA0173NL) и L2 (SMD3x3)**: заменить basic 3D на STEP
   (изменение библиотеки/платы) или явно исключить как unsupported в отчёте.

После этих решений реализация: (a) two-sided selection/export без ослабления
ownership, (b) Bottom placement с калибровкой и fail-closed, (c) проверки
side/Z/пересечений и bbox/landmark, (d) save/reopen, NoOp и полный acceptance.

## 10. Проверки и артефакты

- Build: `dotnet build EcadMcadBridge.sln -c Release` — 0 warnings / 0 errors.
- Tests: `dotnet test EcadMcadBridge.sln -c Release --no-build` — 996 passed
  (Core 241, Altium 320, SOLIDWORKS 435).
- Инвентаризация: сырые ответы EDA сохранены в
  `C:\Users\Anton\.local\share\opencode\tool-output\` (компоненты, vias, pads,
  regions); сводка — в этом отчёте.
- Рабочая копия PCB: `%TEMP%\bridge-110-runtime\Dev_board.working.PcbDoc`.
- Финальной сборки и side-car нет — runtime не выполнялся.

## 11. Commit и PR

- Ветка: `agent/BRIDGE-000110-two-sided-assembly` (от `576465d`).
- Commit: `1e4d736296b478f0d02e9cdf49e3f271ff4960ec` (только отчёт; кода нет).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/73 (база `source`, stack поверх #72).

## 12. История

- 2026-12-03: инспекция платы, инвентаризация 130 компонентов, анализ Top-only
  gate'ов и D-024; runtime не запускался; статус blocked.
