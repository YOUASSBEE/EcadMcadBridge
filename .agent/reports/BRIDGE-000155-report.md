---
id: BRIDGE-000155
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-04T02:20:00+03:00
updated: 2026-12-04T02:28:00+03:00
base: source
branch: agent/BRIDGE-000155-updated-pcb-models-appearance
commit: c978656
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/115
related: [BRIDGE-000154, BRIDGE-000153, BRIDGE-000146]
---

# BRIDGE-000155 — Updated PCB Import, Component Recovery and Material Appearance

## 1. Итог

**Acceptance: `passed`.** Актуальный `Dev_board.PcbDoc` повторно извлечён,
C3/C4/C5 получили реальные STEP-тела, толщина и цвет платы взяты из Altium,
собрана новая тестовая сборка.

- Источник обновлён: `Dev_board.PcbDoc` SHA-256
  `185acf37a95ea46917a2ff567911f345808eaa23c6b1ea31f51fc00379d927fa`
  (в BRIDGE-000154 было `0b3d67b6…`).
- C3/C4/C5: реальная модель
  `CAP-SMD_L7.3-W4.3-RD_177EC0013.step` (1 123 422 байт,
  SHA `edf10f8d…`), встроенная в PcbDoc. Старые 2 614-байтные
  generic-заглушки не используются.
- Толщина PCB: **1,614003 мм** из Layer Stack Manager (сумма меди и
  диэлектриков; solder mask исключён), сверено с телом board STEP
  (z 0…1,614) и Board API (1,61400236 мм).
- Цвет тела PCB: **#185021** (RGB 24, 80, 33) из `COLOUR_RGB` board STEP,
  применён к телу native Part. 2D-цвета слоёв и `BODYCOLOR3D`
  компонентов не использовались.
- PCB снова native Part с редактируемым деревом:
  `PCB_Outline_Extrude`, `PCB_TopNotch_Cut`, 15 pad holes, 4 mounting
  cutouts; 1 тело, 19 цилиндрических граней.
- Новая сборка: **131 occurrence** (130 компонентов + плата),
  Save/Reopen **131/131**, `GetComponentByID` **131/131**.
- 22 скриншота сборки + дерево PCB + отдельные close-up C3/C4/C5.

## 2. Source revision

Evidence: `source-revision.json`.

| Параметр | Значение |
|---|---|
| PcbDoc | `D:\Git\Projects\mdm15-1v05m_electric\Dev_board.PcbDoc` |
| SHA-256 (актуальный) | `185acf37a95ea46917a2ff567911f345808eaa23c6b1ea31f51fc00379d927fa` |
| SHA-256 (BRIDGE-000154) | `0b3d67b6144aa7d766c850daa797287319ca17aab8345be4557bd0d8807d167f` |
| Размер / mtime | 7 356 928 байт / 2026-12-04 01:48:02 |
| Проект | `MDM15-1V05M_electric.PrjPcb` |
| Altium | 26.12.2.9 |

Источник действительно обновлён: файл пересоздан 04.12.2026 01:48,
SHA не совпадает с 154. PcbDoc открывался только на чтение; SHA до и
после извлечения совпадает, save/Repeat Sync/ReplaceReference не
выполнялись.

Извлечение: Altium PcbDoc text export (`pcb_save_board_text`, 25,4 МБ),
130 `Comp`, 130 `ComponentBody`, 27 встроенных STEP-ассетов; плюс
Altium component 3D export и board 3D export.

## 3. C3/C4/C5

Evidence: `c3-c5-geometry.json`, `component-model-audit.json`.

| Параметр | C3/C4/C5 |
|---|---|
| Модель | `CAP-SMD_L7.3-W4.3-RD_177EC0013.step` |
| Оригинальный asset | 1 123 422 байт, SHA `edf10f8d…` (встроен в PcbDoc) |
| Размещённый export | `pcb_export_component_3d`, SHA `52acb7d9…` (C3) |
| StandoffHeight | `0,5 mil` = 0,0127 мм |
| OverallHeight | `77,6654 mil` = 1,9727 мм |
| Model rotation / Dz | Z 90°, Dz 39,8701 mil = 1,0127 мм |
| Body projection | Top |
| Native Part | `parts\C3-rev155.SLDPRT`, `C4-rev155`, `C5-rev155` |
| Body count | 1 |
| BBox | X −3,65…3,65; Y −2,15…2,15; Z −1,0…0,96 мм |
| Z в сборке | **1,8197015 мм** |

C3/C4/C5 — реальные импортированные тела, не synthetic geometry и не
старые заглушки. На виде Top они видны как три корпуса с выводами,
в close-up — посажены на плату.

## 4. Толщина PCB

Evidence: `pcb-thickness-provenance.json`.

Стек (Layer Stack Manager, `include_model=records`):

| Слой | Тип | Толщина, мм |
|---|---|---:|
| Top Solder | solder mask | 0,01016 |
| Top Layer | copper | 0,035001 |
| Dielectric 2 | prepreg | 0,218001 |
| Dielectric 4 | prepreg | 0,108999 |
| Mid Layer 2 | copper | 0,030000 |
| Dielectric 1 | core | 0,830001 |
| Mid Layer 3 | copper | 0,030000 |
| Dielectric 5 | prepreg | 0,108999 |
| Dielectric 3 | prepreg | 0,218001 |
| Bottom Layer | copper | 0,035001 |
| Bottom Solder | solder mask | 0,01016 |

Сумма меди и диэлектриков (без solder mask/overlay): **1,614003 мм**.
Проверки: board STEP — тело z 0…1,614; Board API (`Get_ZTop/ZBottom`,
C-75) — 1,61400236 мм; расхождение 0,00000064 мм. Native PCB Part
построен на 1,614003 мм, bbox показывает толщину 1,614003.

## 5. Цвет PCB

Evidence: `pcb-color-provenance.json`.

Board STEP (Altium `Board3DModelExporter`) содержит:

```text
COLOUR_RGB('', 0.09411764799993, 0.313725489865, 0.129411764627)
```

Это RGB **(24, 80, 33)** = **#185021** — тёмно-зелёный цвет тела платы.
Цвет применён к телу `Dev_board_rev155.SLDPRT`
(`IBody2.MaterialPropertyValues`); `HasMaterialPropertyValues=true`.
Изометрия и Top показывают тёмно-зелёную плату.

Не использованы: 2D-цвета слоёв (Top #FF0000, Bottom #0000FF,
Top Solder #800080, Bottom Solder #FF00FF), `BODYCOLOR3D` компонентов
(#808080) и цвет из скриншота.

## 6. Геометрия PCB

Evidence: `pcb-feature-tree-report.json`,
`screenshots\pcb-feature-tree.png`.

- Part: `Acceptance\BRIDGE-000155\Dev_board_rev155.SLDPRT`,
  SHA `415a547027eb…`.
- Контур 70 × 50 мм, толщина 1,614003 мм.
- 15 pad holes + 4 mounting cutouts — редактируемые внутренние контуры
  sketch; 19 цилиндрических граней.
- Верхний вырез `PCB_TopNotch_Cut`: X 30,039…37,139,
  Z 35,109…50 (совпадает с обновлённой ревизией; в PcbDoc вырез задан
  Board Cutout region 174 с теми же границами).
- 1 тело; feature tree: `PCB_Outline_Extrude`, `PCB_TopNotch_Cut`,
  `Твердые тела(1)`.
- Отверстия: P1–P5 по 2 × Ø1,4 мм; T1 5 отверстий Ø1,2/1,5 мм;
  4 mounting Ø3,2 мм (R1,6).

## 7. Компоненты и сборка

Evidence: `placement-report.json`, `save-reopen-report.json`,
`component-model-audit.json`.

| Параметр | Значение |
|---|---|
| Assembly | `Acceptance\BRIDGE-000155\Dev_board_rev155.SLDASM` |
| SHA-256 | `3f70f2ea6effad97515880f91455bd23ff55a34bf9b5e07a9fdf516749f64eff` |
| Sidecar | `Dev_board_rev155.bridge-sync.json` |
| Sidecar SHA-256 | `a21b9cab85c2…` |
| Components | 130 (112 Top + 18 Bottom experimental) |
| Occurrences | 131 (130 + board) |
| GetComponentByID | 131/131 |
| Temp/missing refs | 0 |

- 3 компонента обновлены (C3/C4/C5), 127 переиспользованы.
- Трансформы BRIDGE-000146 сохранены; для C3/C4/C5 использованы те же
  подтверждённые трансформы, Z по контракту StandoffHeight.
- 123 из 127 старых model assets совпали побайтно с новым Altium
  export. Для T2/J1/L2/J2 (subassembly-derived) старые asset SHA не
  совпали: J1/J2 отличаются сериализацией STEP на 7–9 байт, T2/L2 —
  малым размером модели; их кэшированные native subassembly
  переиспользованы. Это остаточный риск, см. §9.
- Нижняя сторона (18) остаётся экспериментальной; production Bottom
  disabled.

## 8. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`: Core **364**, Altium **323**, SOLIDWORKS **449** —
  **1136/1136**, failed 0 (`test-summary.json`).
- Исходный PcbDoc не изменён: SHA до/после `185acf37…`.
- BRIDGE-000146, 000153, 000154 не изменены (`artifact-integrity.json`).
- SaveAs3/CloseDoc/OpenDoc6: 131/131, transform readback, residual 0.
- Геометрия: board STEP 70 × 50 × 1,614; notch и 19 отверстий
  подтверждены; native Part 1 тело / 19 цилиндров.

## 9. Находки и ограничения

1. **Bridge-экспорт пакета падает на обновлённой ревизии**:
   `EMB-VAL-009 board.outline.contours[1..4].segments[31]: Line segment has
   zero length` — четыре контура mounting holes содержат
   zero-length сегмент. Sampled BoardSnapshot при этом корректен.
   Рекомендация: в `AltiumOutlineReader`/`MapRegionContours` отбрасывать
   нулевые сегменты; это отдельный PR. Для 155 использован Altium API
   (`pcb_save_board_text`, `pcb_export_component_3d`,
   `Board3DModelExporter`), пакет не создавался.
2. T2/J1/L2/J2: байтовое отличие STEP-сериализации/малой модели; native
   subassembly переиспользованы. Если требуется побайтное обновление
   всех 130 моделей — отдельная задача.
3. Bottom production остаётся disabled (OQ-01).
4. Отверстия PCB взяты из подтверждённого drill list и проверены по
   обновлённому PcbDoc; live Pad API для каждого отверстия не вызывался.

## 10. Git

- Ветка: `agent/BRIDGE-000155-updated-pcb-models-appearance`.
- База: `source`.
- PR #115: https://github.com/YOUASSBEE/EcadMcadBridge/pull/115
  (base `source`, open, не merged). Implementation commit `c978656`;
  отчёт обновлён отдельным коммитом.
- Старые PR #107–#114 не мержатся и не изменяются.

## 11. История

- 2026-12-04: обнаружена обновлённая ревизия PcbDoc; извлечены
  130 компонентов/130 тел/27 STEP-ассетов; C3/C4/C5 восстановлены как
  реальные тела; толщина и цвет получены из Altium; собрана сборка
  155; Save/Reopen, скриншоты, evidence.
