---
id: BRIDGE-000123
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-03T17:40:00+03:00
updated: 2026-12-03T17:40:00+03:00
base: source
branch: agent/BRIDGE-000123-tht-hole-alignment
commit: 2653911
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/86
related: [BRIDGE-000122, BRIDGE-000121, BRIDGE-000120, BRIDGE-000119]
---

# BRIDGE-000123 — THT PCB holes and component pin alignment

## 1. Итог

**Status: `blocked`.**

Цель — совместить выводы T1/P1–P5 с отверстиями PCB и поставить корпус на
плату — **не достигнута**. Два обязательных источника геометрии отсутствуют:

1. В текущем exchange package **нет данных о сверлении**: 352 pad,
   `padsWithHoleField = 0`.
2. STEP-модели T1/P1–P5 **не содержат выводов ниже монтажной плоскости
   корпуса**; контактные тела находятся выше housing bottom.

Поэтому нельзя ни построить корректные отверстия, ни доказать совмещение
выводов. Фиктивные отверстия, длины выводов и Z-offset не создавались.

## 2. Что сделано

- Подтверждены документированные методы Altium SDK 4.0.1:
  - `IPCB_Pad.GetState_HoleSize()`;
  - `IPCB_Pad.GetState_HoleWidth()`;
  - `IPCB_Pad.GetState_HoleRotation()`;
  - `IPCB_Pad.GetState_Plated()`.
- В Core добавлен контракт `Pad.Hole` (`Diameter`, `SlotWidth`,
  `RotationDeg`, `Plated`) и JSON round-trip.
- Altium adapter теперь экспортирует hole-поля из `IPCB_Pad`; старое
  предупреждение «Core Pad contract has no hole fields» удалено.
- Добавлен тест `Serialize_PadHole_RoundTrips`.
- Проверен текущий package snapshot и STEP-геометрия T1/P1–P5.

## 3. Точные blockers

Evidence: `.agent/calibrations/BRIDGE-000123/blockers.json`.

| ID | Область | Блокер |
|---|---|---|
| B1 | Hole geometry | Текущий package: 352 pad, 0 с hole-полями. Нужна повторная генерация package новым адаптером. |
| B2 | Lead geometry | STEP T1/P1–P5 не содержит выводов ниже housing bottom. Нужна модель с полной геометрией выводов или документированные данные производителя. |
| B3 | Altium runtime | Altium polling loop не запущен; новый экспорт PcbDoc без вмешательства в сессию выполнить нельзя. |
| B4 | Hole cut | Производная PCB с отверстиями не создавалась, так как нет подтверждённых диаметров/координат сверления. |

## 4. Данные по целевым компонентам

### Отверстия/площадки

| Компонент | Pads в snapshot | Pads с hole | Статус |
|---|---:|---:|---|
| T1 | 5 | 0 | `ProvenanceIncomplete` |
| P1 | 2 | 0 | `ProvenanceIncomplete` |
| P2 | 2 | 0 | `ProvenanceIncomplete` |
| P3 | 2 | 0 | `ProvenanceIncomplete` |
| P4 | 2 | 0 | `ProvenanceIncomplete` |
| P5 | 2 | 0 | `ProvenanceIncomplete` |

Дополнительно: у T1 в STEP 9 контактных тел, а pads — 5; у P1–P5 —
15 контактных тел и 2 pads. Даже при наличии hole-полей потребуется
явное доказательство соответствия, а не nearest-neighbour.

### Выводы

| Компонент | STEP bodies | Контакты | Положение контактов | Lead below housing |
|---|---:|---:|---|---|
| T1 | 10 | 5 pin bodies | assembly Z +1.0706…+5.5880 | нет |
| P1–P5 | 17 | 15 contact bodies | local Z 0.000…6.669 | нет |

Для P1–P5 housing bottom = local Z −3.95; контакты расположены выше.
Для T1 нижний structural body = 0.807001 (PCB top), pin-тела выше.
Полноценной геометрии сквозных выводов нет.

## 5. Что не выполнялось

- Не создавалась новая Assembly: без отверстий и выводов она не доказывает
  физическое совмещение.
- Не создавалась производная PCB с отверстиями.
- Не выполнялись разрезы/снимки совмещения выводов.
- Не применялись индивидуальные Z-offset.
- Не изменялись исходный PcbDoc, STEP, baseline 119–122 и PR #83.

## 6. Что нужно для продолжения

1. Перегенерировать exchange package новым Altium adapter-ом, чтобы
   `Pad.Hole` содержал реальные diameter/slot/rotation/plated.
2. Получить STEP или документированную механическую геометрию выводов
   T1/P1–P5 ниже монтажной плоскости.
3. После этого:
   - явно сопоставить `ComponentId → Pad Designator → Hole`;
   - построить производную PCB с отверстиями;
   - разместить компоненты по осям выводов;
   - выполнить Save/Reopen, Repeat Sync и разрезы.

## 7. Проверки

- Build: **0 warnings / 0 errors**.
- Tests:
  - Core **282/282** (включая новый hole round-trip),
  - Altium **321/321**,
  - SOLIDWORKS **439/439**,
  - всего **1042/1042**.

## 8. Deliverables

- `.agent/calibrations/BRIDGE-000123/altium-hole-api.json`
- `.agent/calibrations/BRIDGE-000123/hole-provenance.json`
- `.agent/calibrations/BRIDGE-000123/lead-provenance.json`
- `.agent/calibrations/BRIDGE-000123/blockers.json`
- `.agent/reports/BRIDGE-000123-report.md`
- `src/EcadMcadBridge.Core/Model/Components.cs`
- `src/EcadMcadBridge.Core/Serialization/BoardSnapshotJson.cs`
- `src/EcadMcadBridge.Altium/Adapter/AltiumBoardSnapshotAdapter.cs`
- `tests/EcadMcadBridge.Core.Tests/BoardSnapshotJsonTests.cs`
- `.agent/SDK_API_LEDGER.md`

## 9. Commit SHA and PR

- Implementation/report commit: `2653911`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/86 (base `source`).
- Ветка стоит поверх BRIDGE-000122 (#85); merge не выполнялся.

## 10. История

1. Подтвердил документированные hole-поля `IPCB_Pad`.
2. Добавил `Pad.Hole` в Core и экспорт в Altium adapter, тест round-trip.
3. Проверил текущий package: 0 pads с hole-полями.
4. Проверил STEP T1/P1–P5: выводы ниже housing bottom отсутствуют.
5. Зафиксировал blockers; никаких фиктивных отверстий/выводов/offset.
