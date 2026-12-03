# ARCHITECTURE — ECAD-MCAD Bridge

Статус: принята для bootstrap-этапа.
Изменения архитектуры допускаются только через `DECISIONS.md`.

## 1. Архитектурный принцип

Система строится как **два независимых CAD Add-in и одна общая библиотека Core**:

```text
┌──────────────────────────────┐        ┌──────────────────────────────┐
│ Altium Designer 26 (ECAD)    │        │ SOLIDWORKS 2026 (MCAD)       │
│                              │        │                              │
│ EcadMcadBridge.Altium        │        │ EcadMcadBridge.SolidWorks    │
│  └─ Altium SDK adapter       │        │  └─ SOLIDWORKS interop       │
└──────────────┬───────────────┘        └──────────────┬───────────────┘
               │                                       │
               │        нейтральная модель Core        │
               └──────────────►┌───────────────┐◄──────┘
                               │ EcadMcadBridge│
                               │     .Core     │
                               │ domain model  │
                               │ package I/O   │
                               │ validation    │
                               └───────┬───────┘
                                       │ файловый пакет
                                       ▼
                               ┌───────────────┐
                               │ Exchange      │
                               │ Package       │
                               │ (JSON + hash) │
                               └───────────────┘
```

Ключевые правила:

1. `Core` не ссылается на `Altium.SDK*.dll`, `SolidWorks.Interop.*` и другие CAD-сборки.
2. Add-in ссылается на `Core` и на SDK только своей CAD-системы.
3. Altium Add-in не содержит кода SOLIDWORKS, SOLIDWORKS Add-in не содержит кода Altium.
4. Обмен между сторонами идёт только через версионируемый файловый пакет Core **вне Git**.
5. Любая передача данных детерминирована и проверяема: версия схемы, единицы, порядок элементов,
   контрольные суммы.
6. Git используется только для разработки (задачи, отчёты, ревью, код), не для runtime-данных
   пользователя (PCB, STEP, рабочие сборки).

## 2. Компоненты

### 2.1 `EcadMcadBridge.Core`

Назначение: единая модель предметной области и формат обмена.

Состав (целевой):

- `Model/` — `BoardSnapshot`, `BoardProperties`, `BoardOutline`, `ComponentInstance`, `Transform`,
  `LayerRef`, `Pad`, `PadShape`, `PadStack`, `Track`, `Via`, `Region`, `TextItem`, `Net`,
  `Contour`, `ContourSegment`, `LineSegment`, `ArcSegment`, `PolygonGeometry`, `Point2D`,
  `LengthValue`.
- `Packaging/` — чтение/запись пакета, `manifest.json`, контрольные суммы, версии схемы.
- `Validation/` — проверки инвариантов, диагностические коды, отчёт о валидации.
- `Identity/` — стабильные идентификаторы и сопоставление сущностей.
- `Geometry/` — нейтральные примитивы, преобразования координат, допуски.
- `Diagnostics/` — структурированные сообщения без привязки к UI.

Ограничения:

- нет UI;
- нет ссылок на CAD SDK;
- нет сетевого доступа;
- нет чтения реестра Windows;
- все публичные контракты версионируются.

### 2.2 `EcadMcadBridge.Altium`

Назначение: ECAD Add-in для Altium Designer 26.

Слои:

```text
Altium Add-in
├── Bootstrap/      PluginFactory, ServerModule, регистрация команд
├── Adapter/        чтение IPCB_* и преобразование в модель Core
├── Application/    сценарии: экспорт snapshot, проверка, подготовка пакета
└── UI/             диалоги/панели (стек не зафиксирован, Q-005)
```

Правила:

- вход в Add-in — `CSharpPlugin.PluginFactory.InvokePluginFactory(DXP.IClient)`;
- `ServerModule` создаётся в конструкторе фабрики и регистрирует команды;
- чтение платы выполняется только через подтверждённые интерфейсы `PCB.IPCB_*`;
- UI-поток не блокируется длительными операциями;
- в лог не попадают данные заказчика и содержимое платы.

### 2.3 `EcadMcadBridge.SolidWorks`

Назначение: MCAD Add-in для SOLIDWORKS 2026.

На текущем этапе:

- проект не создаётся;
- API не фиксируется в категории подтверждённых;
- допускается только проектирование контрактов Core, не зависящих от SOLIDWORKS.

Будущие слои: `Bootstrap/`, `Adapter/`, `Application/`, `UI/` — по аналогии с Altium,
но с собственным interop-адаптером.

### 2.4 Тесты

- `EcadMcadBridge.Core.Tests` — обязательные unit-тесты Core, работают без CAD.
- Тесты Add-in не должны требовать запущенного CAD в обычном CI;
  smoke-тест в хосте выполняется вручную и фиксируется в отчёте.

### 2.5 Target Framework по проектам

| Проект | Target Framework | Обоснование |
|---|---|---|
| `EcadMcadBridge.Altium` | `net10.0-windows` | In-process загрузка в AD26; совместимость подтверждена оператором (C-65) |
| `EcadMcadBridge.Core` | `net10.0` | Нет UI и CAD-зависимостей; кроссплатформенная проверка модели |
| `EcadMcadBridge.Core.Tests` | `net10.0` | Тестируют Core без Windows-specific API CAD |
| `EcadMcadBridge.SolidWorks` | отдельным решением | Проект не создаётся до отдельного ТЗ (O-009) |

`net10.0-windows` не распространяется автоматически на Core и тесты. Изменение TFM любого проекта —
только через `DECISIONS.md` (D-013, D-014).

В исходном InteractiveBom, описанном в `BRIDGE-BOOTSTRAP-004`, TFM вычисляется в
`Directory.Build.props` из `X2.runtimeconfig.json` установленного Altium:
AD 26.1 → `net8.0`, AD 26.12 → `net10.0` (с суффиксом `-windows`).
Указанная Release-сборка архива находится в `bin/Release/net10.0-windows`. Для Bridge применяется
фиксированный `net10.0-windows` (C-65, D-014); автоматический выбор по версии хоста не используется.
Отдельная бинарная поставка `InteractiveBomPlug.dll` под `net8.0-windows` — другой источник
и не основа для TFM Bridge.

## 3. Направление зависимостей

```text
EcadMcadBridge.Altium ──────► EcadMcadBridge.Core
        │
        └──► Altium.SDK, Altium.SDK.Interfaces (только в adapter/bootstrap)

EcadMcadBridge.SolidWorks ──► EcadMcadBridge.Core
        │
        └──► SOLIDWORKS interop (только в adapter/bootstrap)

EcadMcadBridge.Core ────────► BCL только
```

Запрещено:

- `Core` → `Altium.*`, `SolidWorks.*`;
- `Altium` → `SolidWorks.*`;
- `SolidWorks` → `Altium.*`;
- циклические ссылки между проектами.

## 4. Поток данных ECAD → MCAD (целевой)

```text
1. Пользователь открывает .PcbDoc в Altium Designer 26.
2. Команда Add-in запускает сценарий ExportBoardSnapshot.
3. Adapter читает подтверждённые IPCB_* интерфейсы.
4. Adapter преобразует координаты и слои в нейтральную модель Core.
5. Core валидирует snapshot; назначение стабильных ID — отдельная задача (D-010).
6. Core формирует Exchange Package и контрольные суммы.
7. Пакет пишется в локальный runtime-каталог вне Git (см. раздел 9).
8. MCAD Add-in (будущая фаза) читает пакет и строит/обновляет модель.
```

На этапе `BRIDGE-000002` реализованы нейтральная модель Core, JSON и валидатор (раздел 5).
На этапе `BRIDGE-000003` реализован read-only Altium adapter для слоёв, компонентов и placement,
падов/PadStacks, nets и контура платы, включая аналитические дуги; команда Add-in —
`ExportBoardSnapshot`. Tracks, vias, regions и text items остаются вне scope. Шаги 6–8
(Exchange Package и MCAD-сторона) по-прежнему не реализованы.

## 5. Модель данных

### 5.1 Единицы и система координат

В пакете сохраняются **оба представления координаты**:

- `xIu` / `yIu` — исходные целочисленные Altium Internal Units (IU), источник истины для точности;
- `xMm` / `yMm` — вычисленные координаты в миллиметрах, JSON number с точностью не хуже `1e-6`.

Правила:

- IU не заменяются и не округляются; потеря исходных IU недопустима.
- Применяется коэффициент 1 IU = 0.00000254 mm; контрольные значения приведены в разделе 5.2.
- В Core преобразование IU → мм выполняет `AltiumUnits.IuToMm`; обратное — `AltiumUnits.MmToIu`.
  Altium adapter может получать исходные IU через `EDP.Utils` (C-57/C-58), но Core не зависит
  от Altium SDK и не принимает миллиметры как независимый источник истины.
- Требование сохранять пару IU/мм распространяется на все линейные величины из раздела 5.2,
  а не только на координаты.
- `manifest.json` и snapshot указывают `sourceUnits: "altium-iu"` и `units: "mm"`.
- Система координат обмена: правая декартова, X вправо, Y вверх, начало — начало координат платы Altium.
- Поворот — против часовой стрелки, градусы, диапазон `[-180, 180)`.
- Сторона компонента: `top` / `bottom`; исходный слой сохраняется отдельно как `layerId`.

### 5.2 `BoardSnapshot` — фактический контракт Core

Контракт реализован в `BRIDGE-000002` в `EcadMcadBridge.Core`:

- модель — `Model/`: `BoardSnapshot`, `BoardSnapshotSource`, `BoardProperties`, `BoardOutline`,
  `LayerRef`, `ComponentInstance`, `Transform`, `Pad`, `PadShape`, `PadStack`, `Net`, `Track`,
  `Via`, `Region`, `TextItem`, `Contour`, `ContourSegment`, `LineSegment`, `ArcSegment`,
  `PolygonGeometry`, `Point2D`, `LengthValue`;
- JSON — `Serialization/BoardSnapshotJson` (`Serialize`, `SerializeToUtf8` / `Deserialize`);
- валидация — `Validation/BoardSnapshotValidator`, `BoardValidationResult`, `BoardDiagnostic`.

Извлечение данных из Altium в этой задаче не реализовано. Контракт проверен синтетическими
данными Core.Tests и не считается доказанным соответствием всем структурам Altium.

Состав snapshot:

| JSON | Модель | Ключевые поля и ссылки |
|---|---|---|
| `source` | `BoardSnapshotSource` | `cad`, `cadVersion`, `documentFileName`, `exportedAtUtc`, `toolVersion`; абсолютный путь документа не входит в контракт |
| `sourceUnits`, `units` | строки | всегда `altium-iu` и `mm` |
| `board.properties` | `BoardProperties` | `id`, `name`, `material`, `thicknessIu/thicknessMm`, `originX/originY` (IU/мм) |
| `board.outline` | `BoardOutline` | `id`, `completeness`, `contours` (outer/hole) |
| `layers` | `LayerRef` | `id`, `name`, `kind`, `side` |
| `components` | `ComponentInstance` | `id`, `designator`, `comment`, `footprint`, `sourceUniqueId`, `layerId`, `placement`, `heightIu/heightMm`, `fitted` |
| `padStacks` | `PadStack` → `PadShape` | `id`, `shapes`; shape: `id`, `kind`, `layerId`, `width`, `height`, `cornerRadius`, `vertices` |
| `pads` | `Pad` | `id`, `componentId`, `netId`, `layerId`, `padStackId`, `position`, `rotationDeg` |
| `nets` | `Net` | `id`, `name`, `netClass` |
| `tracks` | `Track` | `id`, `netId`, `layerId`, `start`, `end`, `widthIu/widthMm` |
| `vias` | `Via` | `id`, `netId`, `position`, `diameter`, `holeDiameter`, `startLayerId`, `endLayerId` |
| `regions` | `Region` → `PolygonGeometry` | `id`, `netId`, `layerId`, `kind`, `polygon.contours` |
| `texts` | `TextItem` | `id`, `componentId`, `layerId`, `position`, `text`, `height`, `strokeWidth`, `rotationDeg` |

Геометрия:

- `Point2D` хранит `xIu/yIu` и вычисленные `xMm/yMm`;
- `Transform` содержит `position`, `rotationDeg` и `side`;
- `Contour` содержит `id`, `role` (`outer` / `hole`) и упорядоченные `segments`;
- `LineSegment` содержит `start` и `end`; `ArcSegment` содержит `start`, `end`, `center`,
  `radiusIu/radiusMm` и `sweepDirection`. Дуга хранится аналитически и не заменяется отрезками;
- `Region.polygon.contours` допускает несколько контуров, включая отверстия;
- `PolygonGeometry` — контейнер контуров; `LineSegment`, `ArcSegment`, `Point2D`, `Transform`
  являются value objects и не имеют собственных ID.

Пример формы JSON (сокращённый; порядок полей фиксируется сериализатором):

```json
{
  "schema": "ecad-mcad-bridge/board-snapshot",
  "schemaVersion": "1.0.0",
  "source": {
    "cad": "altium",
    "cadVersion": "26",
    "documentFileName": "board.PcbDoc",
    "exportedAtUtc": "2026-11-24T00:00:00Z",
    "toolVersion": "0.2.0"
  },
  "sourceUnits": "altium-iu",
  "units": "mm",
  "board": {
    "properties": {
      "id": "board-1",
      "name": null,
      "material": null,
      "thicknessIu": null,
      "thicknessMm": null
    },
    "outline": {
      "id": "outline-1",
      "contours": [
        {
          "id": "outline-outer",
          "role": "outer",
          "segments": [
            {
              "kind": "line",
              "start": { "xIu": 0, "yIu": 0, "xMm": 0, "yMm": 0 },
              "end": { "xIu": 10000000, "yIu": 0, "xMm": 25.4, "yMm": 0 }
            },
            {
              "kind": "arc",
              "start": { "xIu": 10000000, "yIu": 0, "xMm": 25.4, "yMm": 0 },
              "end": { "xIu": 10000000, "yIu": 10000000, "xMm": 25.4, "yMm": 25.4 },
              "center": { "xIu": 10000000, "yIu": 5000000, "xMm": 25.4, "yMm": 12.7 },
              "radiusIu": 5000000,
              "radiusMm": 12.7,
              "sweepDirection": "counterClockwise"
            }
          ]
        }
      ]
    }
  },
  "layers": [],
  "components": [],
  "padStacks": [],
  "pads": [],
  "nets": [],
  "tracks": [],
  "vias": [],
  "regions": [],
  "texts": []
}
```

Правила сериализации:

- `BoardSnapshotJson` пишет UTF-8 без BOM, LF, инвариантные числа, фиксированный порядок полей;
- массивы верхнего уровня сортируются по `id`; контуры сортируются по `id`, порядок сегментов
  внутри контура сохраняется;
- отсутствующие значения записываются явным `null`, пустые коллекции — `[]`;
- `NaN` и `Infinity` в JSON не допускаются; сериализатор отклоняет их, читатель принимает только
  конечные числа;
- `schemaVersion` входит в контракт; несовместимое изменение — major;
- диагностический `SmokeSnapshotJson` не смешивается с `BoardSnapshotJson`.

Правила валидации:

- `BoardSnapshotValidator.Validate` не меняет модель и возвращает `BoardValidationResult`;
- ошибки (`Error`) означают, что snapshot непригоден для обмена; предупреждения (`Warning`)
  фиксируют неполные данные;
- коды стабильные: `EMB-VAL-001` … `EMB-VAL-011`, `EMB-VAL-101`, `EMB-VAL-102`;
- проверяются уникальность ID, обязательные атрибуты, ссылки, пары IU/мм, конечность чисел,
  отрицательные размеры, дуги, замкнутость и непрерывность контуров, роли контуров и наличие
  внешнего контура;
- `TextItem.RotationDeg` — optional: `null` даёт `MissingOptionalData` warning, конечное
  значение проверяется в `[-180, 180)`, `NaN`/`Infinity` остаются ошибками;
  `Pad` и `ComponentInstance` по-прежнему требуют конечный угол;
- пространственная вложенность отверстий и контуров не проверяется геометрическим
  point-in-polygon тестом; это известное ограничение текущей версии.

### 5.3 Идентификаторы

Core рассматривает ID как непрозрачную непустую строку. Генерация ID, SHA-256 и суффиксы
коллизий в `BRIDGE-000002` не реализованы. `SourceUniqueId` сохраняется только как provenance
и не считается доказанно стабильным; D-010 остаётся `Proposed`. ID не выводятся из Designator
или координат внутри модели. Стратегия стабильных идентификаторов — отдельная задача.

### 5.4 Altium adapter — BRIDGE-000003 / BRIDGE-000007 / BRIDGE-000009

Реализация: `EcadMcadBridge.Altium/Adapter/AltiumBoardSnapshotAdapter` и
`AltiumOutlineReader`. Adapter только читает `PCB.IPCB_*`, не содержит JSON и не меняет
плату. Команда `EcadMcadBridge:ExportBoardSnapshot` вызывает adapter, затем Core
`ExchangePackageWriter`; snapshot пишется в Exchange Package через
`BoardSnapshotJson`, JSON-контракт не дублируется.

| Altium | Core |
|---|---|
| `IPCB_Board.LayerIterator()` / `IPCB_LayerObject` | `LayerRef` (V6-ID как opaque `altium:layer:<id>`, имя, kind, side) |
| `IPCB_Board.GetState_MasterStack().Get_ZTop/ZBottom` | `BoardProperties.Thickness` |
| `IPCB_Component` | `ComponentInstance` + `Transform` + `SourceUniqueId` |
| `IPCB_Pad` + copper layer shapes | `Pad` + `PadStack` + `PadShape` (per-layer width/height) |
| `IPCB_Net` | `Net` |
| `IPCB_Track` (`eTrackObject`) | `Track` (start/end/width/layer/net) |
| `IPCB_Via` (`eViaObject`) | `Via` (position/diameter/hole/start+end layer/net) |
| `IPCB_Region` (`eRegionObject`) | `Region` (layer/net/kind/contours); Board Cutout остаётся в outline |
| `IPCB_Text` (`eTextObject`) | `TextItem` (position/layer/rotation/text/height/stroke); designator/comment не дублируются |
| `IPCB_BoardOutline.BoardOutline_GeometricPolygon()` | контуры и роли outer/hole |
| `IPCB_BoardOutline` как `IPCB_Polygon.GetState_Segments()` | `LineSegment`/`ArcSegment` с сохранением `Angle1/Angle2` |

Ограничения текущего adapter:

- Core `LayerKind` не различает signal и internal plane; оба представлены как `Copper`.
  Механические слои определяются по V6-ID, а не по имени.
- В Core 1.0.0 нет полей pad hole, pin designator, локальных координат пада, stack order
  и признака 3D-модели; adapter не выдумывает эти значения и пишет предупреждения.
- `GeometricPolygon` — источник полного набора контуров и ролей. Аналитические сегменты
  сопоставляются с каждым контуром отдельно. Exact допускается только при замкнутом и
  непрерывном цикле, совпадении уникальных вершин с geometric polyline и покрытии всех
  geometric points аналитическими линиями/дугами; одной общей точки недостаточно.
  Для дуг проверяется ограниченный угловой диапазон (CW/CCW и переход 0°/360°),
  а также середины сегментов geometric polyline, а не только вершины. При
  частичном/неоднозначном совпадении контур не теряется, а экспортируется
  line-fallback с предупреждением о возможной потере дуг.
- `TShape`: точные — `eRectangular`, `eCircleShape`, `eRounded` с равными размерами;
  упрощённые с warning — `eOctagonal` (chamfered rectangle), rounded rectangles без
  подтверждённого corner radius, oval через rounded rectangle radius=min/2;
  неподдерживаемые и не подменяемые — `eRotatedRectShape`, `eArcShape`, `eTerminator`,
  `eCustomShape`, `eNoShape`.
- Region geometry в BRIDGE-000009 экспортируется из
  `IPCB_Region.GetGeometricPolygon()` как line segments: analytic region arc API
  не подтверждён безопасным вызовом, поэтому adapter выдаёт явный warning
  `RegionGeometryFallbacks`; вопрос Q-010 по аналитическим дугам регионов остаётся
  открытым. Board Cutout по-прежнему идёт через существующий clip-механизм и не
  дублируется в `Regions`.
- Text designator/comment (`IsDesignator`/`IsComment`) не дублируются в `TextItem`;
  barcode-тексты не представляются и пропускаются с warning; остальные тексты
  используют `IPCB_RectangularPrimitive` position/rotation. Неизвестный rotation не
  подменяется нулём: `TextItem.RotationDeg` остаётся `null`, validator выдаёт
  `MissingOptionalData` warning, а adapter считает `TextUnknownRotations`.
- Altium API предоставляет для текста `Bold`/`Italic`, но Core `TextItem` 1.0.0 не
  содержит полей для этих параметров; текущий adapter их не экспортирует. Font outline
  (TrueType) и barcode также не представляются контрактом Core 1.0.0 и не переносятся.
- Track/via/region/text IDs используют `GetState_UniqueId`, если он непустой, иначе
  deterministic fallback по порядку итерации; дубликаты внутри коллекции
  разводятся суффиксом. На проверенных платах `GetState_UniqueId` для этих
  примитивов вернул пустую строку, поэтому фактически использован fallback.
  Стабильность ID между сессиями не утверждается (D-010 остаётся Proposed).
- `TRegionKind.eRegionKind_NamedRegion/Cutout/Cavity` не имеют представления в Core
  1.0.0 и экспортируются как `RegionKind.Other` с диагностическим счётчиком и warning;
  unknown enum также даёт `Other`.
- Внутренние вырезы контура извлекаются из `IPCB_Region` с
  `TRegionKind.eRegionKind_BoardCutout` и подтверждаются
  `IPCB_BoardOutline.ClipWithPolyRegShapes(false,false)`; параметры `false,false`
  исключают pad/via holes. `GeometricPolygon.GetState_IsHole` на проверенных платах
  вырезов не дал и не является источником cutout. Тип региона без clip result
  недостаточен: `MiniPC.PcbDoc` содержит `eRegionKind_BoardCutout`
  («Layer Stack Region 1»), но клиппер возвращает 0 вырезов, поэтому регион остаётся
  только диагностикой. Реальный `board with cutout.PcbDoc` дал 2 выреза, включая дуги
  (V-22 закрыт в `BRIDGE-000003-FIX-004`).
- Дедупликация cutout сравнивает **фактические точки geometric Hole** с clip loop;
  самосравнение clip loop устранено. Сначала применяется exact tolerance 2 IU, затем
  отдельная approximation-проверка для полигонального Hole против аналитической дуги:
  двустороннее покрытие с допуском 3500 IU, площадь 5% и centroid характерных точек.
  Каждая вершина Hole проецируется на clip loop; сравниваются centroid Hole и
  centroid проекций. Это scale-independent: разная плотность полилинии не меняет
  решение, а перенос независимого контура даёт реальное смещение. Raw centroid
  остаётся диагностикой. Допуск matched-centroid 100 IU. Partial overlap не
  считается дубликатом; сомнительное совпадение не подавляет export.
- Bounds аналитического clip loop вычисляются по Start/End и кардинальным экстремумам,
  которые реально входят в sweep дуги (CW/CCW, переход 0°/360°, дуги >180°).
  Sampling не используется для точных bounds. Поэтому broad phase не может отбросить
  корректный Region из-за пропущенного экстремума.
- Сопоставление clip loop ↔ `IPCB_Region` — geometry-first: проверяются все
  BoardCutout source contours, bounds используются только для диагностики/ранжирования.
  Геометрия: вершины Region-контура 3500 IU, площадь 5%, centroid 1% диагонали
  (минимум 100 IU). Результат — `Matched` / `Unmatched` / `Ambiguous`; связь хранится
  по паре `(RegionIndex, ContourIndex)`, один source contour не назначается повторно.
  `Ambiguous` и `Unmatched` не экспортируются и диагностируются с индексами и bounds.
- Для analytic loop дополнительно проверяются середины дуг/линий самого loop, поэтому
  дуга не может «выпучиваться» за polyline и получать ложный exact.
- `PolySegment.Angle1/Angle2` для `ePolySegmentArc` задают обход CCW; `Angle2 < Angle1`
  означает переход через 0°. Это исправлено в `FIX-005`; ранее такой arc ошибочно
  трактовался как CW-дуга 270°.
- Полное соответствие Core всем структурам Altium не утверждается; adapter проверен на
  `MiniPC.PcbDoc`, `Bluetooth_Sentinel.PcbDoc` и `board with cutout.PcbDoc`
  в AD26.12.2.9 (см. отчёты `BRIDGE-000003`, `BRIDGE-000003-FIX-004`,
  `BRIDGE-000003-FIX-005`, `BRIDGE-000003-FIX-006`).

## 6. Формат Exchange Package

Пакет — каталог в локальном runtime-каталоге или ZIP для внешней передачи, но **не в Git**;
структура:

```text
<package-id>/
├── manifest.json
├── board.snapshot.json
├── models/
│   └── models.json        # опционально
├── assets/
│   └── 3d/
│       └── <sha256>.step  # опционально; также .x_t
├── checksums.sha256
└── attachments/          # опционально, только по согласованию
```

`manifest.json`:

```json
{
  "schema": "ecad-mcad-bridge/package",
  "schemaVersion": "1.0.0",
  "packageId": "uuid",
  "createdAtUtc": "2026-11-23T00:00:00Z",
  "producer": { "component": "EcadMcadBridge.Altium", "version": "0.0.0" },
  "source": { "cad": "altium", "documentSha256": "…" },
  "sourceUnits": "altium-iu",
  "units": "mm",
  "files": [
    { "path": "board.snapshot.json", "sha256": "…", "size": 1234 }
  ],
  "capabilities": ["board-outline", "component-placement", "layers", "nets", "pads", "regions", "texts", "tracks", "vias"]
}
```

Правила:

- `schemaVersion` меняется по SemVer; несовместимое изменение — major.
- Неизвестные поля при чтении игнорируются, но сохраняются в диагностике.
- `checksums.sha256` покрывает все файлы, кроме самого файла контрольных сумм.
- Порядок массивов детерминирован (стабильная сортировка по `id`).
- В JSON запрещены `NaN`, `Infinity`, локалезависимые числа.
- Кодировка — UTF-8 без BOM, перевод строки — LF.
- `units` и `sourceUnits` обязательны; несовпадение версий/единиц — ошибка чтения, а не autocast.

### 6.1 Core Packaging (BRIDGE-000004)

- `PackageManifest` содержит schema `ecad-mcad-bridge/package` 1.0.0, `packageId`,
  `createdAtUtc`, producer/source, `sourceUnits`/`units`, `files` и capabilities.
- `PackageManifestJson` пишет manifest в фиксированном порядке полей, UTF-8 без BOM,
  LF, invariant culture; `files` и capabilities сортируются ordinal, capabilities
  уникальны.
- `checksums.sha256` — строки `<lowercase-sha256>  <relative-path>`, LF, UTF-8 без BOM,
  сортировка по ordinal path; покрывает `manifest.json` и все `files`, но не сам файл.
- `ExchangePackageWriter` валидирует `BoardSnapshot`, не перезаписывает существующий
  package-id, пишет во временный каталог рядом с целевым, проверяет байты и только
  затем выполняет atomic `Directory.Move`. Ошибка удаляет временный каталог.
- `ExchangePackageReader` проверяет schema/major, metadata, units, безопасные
  относительные пути (`/`, без `..`, absolute, `:` и `\`), набор checksum-файлов,
  размеры, SHA-256, JSON snapshot и `BoardSnapshotValidator`.
- Inventory файлов рекурсивный: nested regular files сравниваются с manifest/checksums;
  заявленный nested file проверяется по размеру и SHA-256, незаявленный даёт
  `EMB-PKG-019 ExtraFile`.
- Directory/file reparse points и symlinks не обходятся и диагностируются как
  `EMB-PKG-021 UnsupportedLink`; traversal не выходит за package root.
- `PackagePath` не допускает выход за корень пакета; `checksums.sha256` не может
  покрывать сам себя.
- Диагностика — `PackageDiagnostic`/`PackageDiagnosticCodes` (`EMB-PKG-*`).
- В MVP нет attachments, ZIP и чтения CAD-документа; `documentSha256` передаётся
  вызывающей стороной как metadata.

### 6.2 Altium Package Export (BRIDGE-000007)

- Команда `EcadMcadBridge:ExportBoardSnapshot` проверяет активный PCB через
  `IServerDocument.GetKind/GetFileName/GetModified`.
- `GetFileName()` сохранённого PCB даёт absolute path; новый/несохранённый PCB может
  вернуть относительное имя (`PCB1.PcbDoc`) и отклоняется.
- При `GetModified() == true` экспорт отклоняется с просьбой сохранить плату;
  автоматическое сохранение запрещено.
- После извлечения snapshot путь и `GetModified` проверяются повторно.
- `documentSha256` — SHA-256 исходного `.PcbDoc`, вычисленный после проверки
  стабильности размера/mtime; это не хеш snapshot.
- Package root: `ECAD_MCAD_BRIDGE_PACKAGE_ROOT` (absolute), иначе
  `%LOCALAPPDATA%\EcadMcadBridge\Packages`.
- `PackageId` — новый GUID, `CreatedAtUtc` — UTC, producer — `EcadMcadBridge.Altium`
  `0.4.0`, capabilities — только реально извлекаемые данные. В `BRIDGE-000009`
  объявляются `board-outline`, `component-placement`, `layers`, `nets`, `pad-stacks`,
  `pads`, `regions`, `texts`, `tracks`, `vias`; при наличии 3D-каталога Writer
  добавляет `component-3d-models`, при наличии board STEP — `board-3d-model`.
- Writer создаёт пакет атомарно и не перезаписывает существующий каталог;
  пользователю показываются путь, package id, counts и warnings, но в лог не
  попадают absolute user paths.

### 6.3 Core 3D component model catalog (BRIDGE-000013)

- `models/models.json` — отдельная версионируемая схема
  `ecad-mcad-bridge/component-models` 1.0.0. Версия схемы manifest остаётся 1.0.0:
  каталог необязательный.
- Capability `component-3d-models` и `models/models.json` обязательны вместе.
  Каталог без capability, capability без каталога или расхождение manifest —
  ошибка целостности `EMB-PKG-026`.
- Каталог содержит запись для каждого `ComponentInstance.Id` из
  `board.snapshot.json`; `designator` сверяется. Компонент без тел имеет пустой
  `bodies`. `bodyOrdinal` уникален внутри компонента; тела не объединяются.
- `representation`: `generic`, `native`, `unknown`; `sourceOrigin`: `embedded`,
  `native`, `linked`, `unknown`. `GetEmbed=false` сам по себе не доказывает
  `linked`. Неизвестное значение не подменяется догадкой.
- `assetAcquisition`: `sdk-export`, `source-copy-verified`, `not-acquired`,
  `unknown`. `source-copy-verified` допустим только при доказанной побайтовой
  идентичности; совпадение размера доказательством не является.
- `assetFormat`: `step-ap214`, `parasolid-x_t`; `assetPath` обязателен только
  вместе с форматом и файлом. Путь — `assets/3d/<lowercase-sha256>.<ext>`,
  относительный, только внутри `assets/3d/`; абсолютные пути и `..` запрещены.
- `sdkOrigin` и `sdkState` хранят сырые значения API. Каждая линейная величина —
  пара IU/мм или оба `null`; углы не нормализуются (360° сохраняется); `dz`
  хранится парой. `modelRotationDegRaw` — отдельное nullable-поле. Полная матрица
  `T_B_S`, Z/Bottom и порядок Euler не выводятся.
- Публичный `ExchangePackageWriter.Write(..., models)` принимает типизированный
  request: компоненты/тела и набор исходных файлов, связанных по `assetKey`.
  Существующий вызов без моделей сохранён. Абсолютные исходные пути не попадают
  в каталог, manifest или диагностику.
- Writer вычисляет SHA-256 и размер фактически записанных байтов, формирует
  content-addressed пути, дедуплицирует одинаковые assets, копирует и хеширует
  потоково, проверяет неизменность source size/mtime и только затем публикует
  каталог через общий manifest/checksums.
- Reader не загружает STEP/X_T в память и не интерпретирует геометрию. Он
  проверяет JSON/UTF-8, схему и major version, обязательные поля, enum,
  уникальность `componentId`/`bodyOrdinal`, связь с snapshot, парность IU/мм,
  `NaN`/`Infinity`, имя/расширение/путь asset, наличие в manifest/checksums,
  совпадение SHA-256 и размера, обратные ссылки и отсутствие потерянных или
  неиспользуемых assets. `PackageChecksums.ComputeFileSha256` и
  `PackageFileHasher.ComputeStableSha256` работают потоково.
- Ошибки каталога и assets используют стабильные коды `EMB-PKG-022`…`EMB-PKG-026`.
  Сообщения не содержат абсолютных путей пользователя.

### 6.4 Altium 3D body export (BRIDGE-000014)

Pipeline команды `ExportBoardSnapshot`:

```text
active PCB / IPCB_Board
  → AltiumBoardSnapshotAdapter (snapshot + component identity index)
  → AltiumComponentModelReader
       per-body iterator → owner resolution → metadata → STEP export
  → ComponentModelsWriteRequest
  → ExchangePackageWriter (snapshot + models + assets)
  → ExchangePackageReader verification
```

- Snapshot adapter и model reader используют один и тот же `IPCB_Board`; новый
  `GetCurrentPCBBoard()` посреди операции не вызывается.
- Component identity: точный `UniqueId`, затем `SourceUniqueId`, затем
  консервативный fallback по designator + X/Y + rotation + side. Fallback
  принимается только при одном совпадении. Неизвестный/неоднозначный owner —
  fatal, пакет не публикуется. `GetState_UniqueId` body и `UniqueName` не
  используются как стабильный ID.
- Тела перечисляются typed board iterator (`eComponentBodyObject`); каждое тело
  даёт отдельную запись `bodies[]`. `bodyOrdinal` считается отдельно для каждого
  `componentId` в порядке enumeration и не является стабильным между сессиями.
- `GetState_ModelType` → raw `representation` (`Generic` → generic, `Extruded` /
  `Cylinder` / `Sphere` → native, иначе unknown). `GetEmbed=true` → embedded;
  procedural type без внешних признаков → native; `GetEmbed=false` не даёт
  linked; при противоречиях — unknown. Linked не извлекается.
- Native procedural body перед экспортом реально нормализуется через
  `IPCB_Model.I_ReplicateToGeneric`; только после проверки `Generic`, `Embed`,
  `GetDataSize>0` и валидного STEP body entry получает generic/embedded
  (D-032). Исходная `.PcbDoc` не изменяется.
- `GetOrigin` X/Y сохраняются парой IU/мм, Z — null. `GetState` углы
  сохраняются без нормализации, `dz` — IU/мм. `GetRotation` сохраняется
  отдельно. `T_B_S`, Bottom reflection, Euler composition и SOLIDWORKS
  placement не вычисляются.
- Per-body `IPCB_ComponentBody.SaveModelToFile` — основной экспорт STEP AP214;
  fallback `IPCB_Model.ExportToStep` только для модели этого тела. Для
  native procedural body используется `ExportToStep` уже преобразованной
  Generic-копии. Component-level export, объединяющий multi-body, не используется.
- Missing/empty/stale model или неудачный export — non-fatal: body entry
  остаётся с `not-acquired`, warning; успешный export получает
  `assetAcquisition=sdk-export` и уникальный `assetKey`.
- STEP-файлы пишутся в уникальный `%TEMP%\EcadMcadBridge\model-export\<GUID>\`,
  проверяются на `.step` и непустой размер, передаются Writer и удаляются в
  `finally`. Исходный `.PcbDoc` не изменяется; `GetModified` и SHA-256
  проверяются до/после.
- Если после export документ изменён, owner не разрешён или Reader не подтвердил
  пакет — публикация отменяется. Частичный 3D inventory показывается как Warning.
- Add-in/Tool version — `0.4.0`; SOLIDWORKS import — раздел 6.5, Top placement — 6.6.

### 6.5 SOLIDWORKS STEP import backend (BRIDGE-000015)

- Проект `EcadMcadBridge.SolidWorks` — `net10.0-windows`, x64, зависит от Core,
  не зависит от Altium. SOLIDWORKS interop подключается локально из
  `SolidWorksApiDir` с `Private=false`; proprietary DLL не коммитятся.
- `SolidWorksImportPlanBuilder` читает `PackageReadResult`, проверяет
  snapshot/models, собирает уникальные `assetPath` и связи
  `componentId/bodyOrdinal → asset`. NotAcquired bodies пропускаются с warning;
  не-STEP формат — ошибка; отсутствующий/пустой asset — ошибка.
- Выходное имя — content-addressed SHA basename + `.SLDPRT`; dedup по
  `AssetPath`; один asset импортируется один раз, несколько bodies ссылаются на
  одну деталь.
- `SolidWorksImportService`: `GetImportFileData`/`MapConfigurationData=false`,
  `LoadFile4`, проверка `swDocPART`/`swDocASSEMBLY`,
  `PartDoc.GetBodies2(swSolidBody)`, `ModelDocExtension.SaveAs3(
  swSaveAsCurrentVersion, swSaveAsOptions_Silent)`. Target `.SLDPRT` проверяется
  до импорта: существующий или уже открытый файл отклоняется без перезаписи.
- `SaveAs3` считается успешным только при `returned=true`, `Errors=0`, existing
  file и size > 0. Результат сохраняется сначала во временный `.SLDPRT` внутри
  выходного каталога; после закрытия imported-документов файл атомарно
  перемещается в content-addressed native path. Для проверки повторного открытия
  используется байтовая копия с уникальным именем: SOLIDWORKS отклоняет второй
  документ с совпадающим basename, а пользовательские документы не должны
  закрываться. Body count сравнивается с импортированным значением.
- Если STEP импортируется как `swDocASSEMBLY`, backend считает solid bodies
  всех component instances и сохраняет assembly как native part через
  `SaveAs3(.SLDPRT)`. Перед сохранением настройка
  `swSaveAssemblyAsPartOptions` выставляется в `swSaveAsmAsPart_AllComponents`
  и безусловно восстанавливается в `finally`; неудача восстановления — Error.
- `SolidWorksWarningDecoder` разбирает `swFileSaveWarning_e` и
  `swFileLoadWarning_e` по именам; бит `128` — известный warning
  (`AnimatorCameraViews` / `AlreadyOpen`), а не «unknown» и не ошибка.
- `SolidWorksAssemblyService` — только API smoke: `NewDocument` по явному
  assembly template, загрузка временных байтовых копий native parts в память,
  `AddComponent5(0,0,0)`, `GetComponents`, `SaveAs3`, повторное открытие и
  сравнение количества компонентов. Это не placement ECAD.
- `SolidWorksDocumentTracker` снимает baseline через `GetDocuments()` до операции
  и закрывает только положительно зарегистрированные Bridge-owned документы
  (`LoadFile4`, component `GetModelDoc2()`, `OpenDoc6`, `NewDocument`). Документы
  baseline, `swFileLoadWarning_AlreadyOpen` и unknown post-baseline защищены от
  закрытия; unknown оставляет warning и не даёт cleanup статус `Verified`.
- Snapshot имеет явный статус `Available`/`Unavailable`/`Incomplete`; COM/RPC
  exception не превращается в пустой список, неполное чтение identity не считается
  успешным перечислением. При initial `Incomplete`/`Unavailable` cleanup не
  начинается. После `CloseDoc`/`QuitDoc` проверка возвращает
  `Closed`/`StillOpen`/`Incomplete`/`Unavailable`; при неизвестном результате
  fallback `QuitDoc` и следующие close-операции запрещены, `_owned` сохраняется.
  После обычного COM exception `CloseDoc`/`QuitDoc` выполняется один
  `CheckClosed`; RPC/Unavailable exception не вызывает дополнительный
  COM-вызов. `CleanupStatus` — `Verified`/`Incomplete`/`Failed`/`Unavailable`;
  только `Verified` считается успехом. Успех подтверждается final snapshot, а не
  возвратом `CloseDoc`/`QuitDoc`.
- Smoke harness подключается к уже запущенному SOLIDWORKS через ROT, работает в
  STA, вызывает API последовательно, не запускает/не завершает пользовательский
  процесс. Входные STEP assets не изменяются; smoke фиксирует baseline, remaining
  и `baselinePreserved`.
- `T_B_S`, Z/Bottom, Euler composition, ECAD placement, Add-in registration,
  Registry и установщик остаются вне scope.

### 6.6 First placed PCB assembly (BRIDGE-000018)

Pipeline размещения Top-прототипа:

```text
Exchange Package (snapshot + models 1.1.0 + STEP assets)
  → SolidWorksImportPlan (one native SLDPRT per unique asset)
  → SolidWorksPlacementRequestBuilder
       component placement + model origin → local offset
       board outline XY origin + board mid-plane Z
  → Core PlacementTransformBuilder (Matrix4x4D, column vectors, mm)
  → MathTransform ArrayData (R^T row-major, translation in metres)
  → Component2.SetTransformAndSolve3 / GetTotalTransform
  → save .SLDASM, close, reopen, verify transforms
```

Catalog 1.1.0 добавляет к `ComponentBodyEntry`:

- `bodyProjection` — `unknown` / `top` / `bottom`;
- `standoffHeight`, `overallHeight` — пары IU/mm, допускается `null`;
- `modelStateSource` — `unknown` / `source-footprint` / `placed-body-effective`.

Каталог 1.0.0 читается без изменений: отсутствующие поля становятся `Unknown`/`null`.
Writer всегда пишет 1.1.0. Validator проверяет enum, finite values, пары IU/мм и
согласованность `LengthValue`.

Placement request:

- `ComponentPositionBoardMm` — позиция из snapshot, переведённая в board-local
  frame по аналитическому bounding box только `ContourRole.Outer`: линии —
  Start/End; дуги — Start/End и кардинальные точки внутри фактического CW/CCW
  sweep (центр окружности границей не является); cutout/inner contours не
  учитываются. Отсутствие Outer contour или некорректная дуга делает plan
  invalid, без fallback `(0,0)` (FIX-001);
- `deltaBoard = ModelOrigin - ComponentPosition`;
- `deltaLocal = Rz(-ComponentRotationDeg) * deltaBoard`; в
  `FootprintOriginCalibration.TopModelOriginOffsetLocalMm` передаётся именно
  локальный offset, не board offset;
- `AssetOriginLocalMm = 0` (STEP asset не содержит placement/rotation);
- `BoardSurfaceFrame = (+T/2, -T/2)`, где T — только
  `BoardSnapshot.Properties.Thickness`; значения по умолчанию не подставляются;
- `StandoffHeightMm` берётся из `GetStandoffHeight()`.

Поддерживаемые режимы первой версии:

| Режим | Статус |
|---|---|
| Top component + Top BodyProjection, Generic Embedded, STEP AP214, SdkExport, PlacedBodyEffective | Supported |
| Top compound model state + component rotation | Supported через PlacementTransformBuilder |
| Bottom/Bottom (production), projection mismatch, Native, External, NotAcquired, Unknown | Unsupported с диагностикой; D-023 research, D-024 контракт калибровки, production не активирован |
| Отсутствующая толщина/позиция/origin/state/калибровка | Unsupported, матрица не строится |

SOLIDWORKS transform:

```text
ArrayData[0..8]  = row-major R^T
ArrayData[9..11] = translation mm / 1000
ArrayData[12]    = 1
ArrayData[13..15] = 0
```

Перед установкой проверяются finite, determinant +1, rigid inverse и отсутствие
scale/reflection. После `SetTransformAndSolve3` transform читается обратно;
допуски: translation ≤ 0.001 mm, rotation basis ≤ 1e-8.

Save/reopen: сборка сохраняется через `SaveAs3`, созданные документы закрываются
только при `Bridge-owned` ownership, затем сборка открывается повторно, проверяются
количество occurrences, путь native part и transforms. Пользовательские документы
baseline не закрываются; no-overwrite guard сохраняется. Успех возможен только при
`CleanupStatus = Verified`.

Smoke:

```text
dotnet run --project tools/EcadMcadBridge.SolidWorks.Smoke -c Release -- \
  --placed-assembly --package <dir> --template <asmdot> --output <dir> \
  [--designators C1,C2,...] [--max-components 20]
```

`--designators` требует все запрошенные designators: компонент должен существовать
в snapshot и catalog, а **все** его body entries должны иметь поддержанные placement
requests и STEP/import mapping; иначе plan invalid, диагностика содержит
Designator/BodyOrdinal, smoke `success=false`, частичное размещение запрещено.
Без списка выбираются только полностью поддержанные component instances в
детерминированном порядке; `max-components` считает компоненты, не body entries.
JSON содержит package ID, версии, выбранные designators,
asset/native/SLDPRT mapping, requested/readback matrices, residuals, lifecycle и
cleanup status.

#### 6.6.1 Per-footprint calibration contract (D-023/D-024)

D-023 разрешил research, D-024 зафиксировал окончательный контракт. Production
конвейер §6.6 остаётся Top-only; SOLIDWORKS builder по-прежнему отклоняет Bottom
через `SW-PLC-006`/`SW-PLC-007`. Core `BuildBottom` и R4-A/R4-B — fixture-level
доказательства, а не активированный контракт пакета.

```text
ComponentBodyEntry.footprintCalibration (catalog 1.2.0 зарезервирован, не реализован)
  key      = (footprintSourceUniqueId, bodyUniqueId, bodyOrdinal, stepAssetSha256)
  meta     = schemaVersion="1.0.0", calibrationId, libraryDocumentSha256,
             top/bottom offsets (IU+mm), fixtureId, adVersion, measuredAtUtc,
             methodVersion, residual
  bottomBoard = (bottomLocal.X, -bottomLocal.Y)
  e           = bottomBoard - topLocal     // mm, no Z, pivot = P_board + e
  M_base      = T(P_board + bottomBoard, BottomSurfaceZ - Standoff)
                * Rx(180) * T(-AssetOriginLocal)
  M           = T(P_board + e) * Rz(theta) * T(-P_board - e) * M_base
```

`theta` — quarter turn `{0,+90,180,-90}`; Core проверяет rigidity/determinant `+1`,
SOLIDWORKS readback — `≤ 0.001 mm` / `≤ 1e-8`. Любое расхождение ключа, SHA STEP,
`libraryDocumentSha256`, `schemaVersion`, `calibrationId`, несколько подходящих
записей или неоднозначный body даёт Unsupported без матрицы. Catalog 1.2.0 не
выписывается текущим writer; пакеты 1.0.0/1.1.0 читаются без калибровки.
`e=+3.371315…316 mm` из R4-A — fixture-only, не production-константа.
Projection mismatch и compound Bottom остаются Unsupported. Полный контракт,
fail-closed условия и критерии валидации — в D-024.

D-041 (BRIDGE-000112) добавляет research-запись калибровки `1.1.0` с
`footprintIdentityKind` / `bodyIdentityKind` и явным `modelState`; это
исследовательское evidence, а не изменение production §6.6. Пакетный writer,
catalog 1.2.0, `BuildBottom` и `SW-PLC-006`/`SW-PLC-007` остаются без изменений.

### 6.7 Board substrate export and assembly (BRIDGE-000019)

Board substrate — отдельная сущность пакета, не фиктивный компонент:

```text
board.model.json                 descriptor
assets/board/<sha256>.step       content-addressed STEP AP214
capability board-3d-model        only when the board STEP exists
```

Descriptor (`ecad-mcad-bridge/board-model` 1.0.0) содержит schema/schemaVersion,
asset path/format/SHA-256/size, units `mm`, frame и nominal thickness из snapshot.
Frame фиксирован: XY origin в минимуме аналитического Outer contour, X/Y совпадают
с положительными Altium X/Y, Z=0 на верхней поверхности, положительный Z наружу от
Top, substrate в отрицательном Z. Reader проверяет capability вместе с descriptor,
путь внутри `assets/board/`, имя `<lowercase-sha256>.step`, manifest/checksums,
SHA-256 и размер; неизвестный frame, major version или повреждённый asset отклоняются.
Пакеты без `board.model.json` читаются как раньше, `BoardModel = null`.

Altium export использует тот же `IPCB_Board`. `IPCB_Board3DModelExporter` получает
явные настройки (STEP, `SelectedComponents`, `AllHoles`, `CopperNone`, без folded
board, без component suffix, без pad/cavity holes и cover layers). Board-only
режим доказывается `SelectedComponents` + проверенным пустым `IPCB_Board`
selection; SDK не имеет отдельного «no components» переключателя. Исходное
выделение пользователя снимается только на время экспорта и восстанавливается
точным набором объектов (по `IPCB_Primitive.GetState_Identifier()`); при
отсутствии уникальных identifier или рассогласовании count экспорт board model
fail-closed без очистки selection. `BeginUpdate`/`EndUpdate` всегда парные через
`finally`. Сохранённые Altium preferences не читаются. Если board STEP не создан
или не AP214, capability не объявляется, а пакет остаётся совместимым с
предыдущим поведением.

SOLIDWORKS импортирует board asset как отдельный native `board.SLDPRT`, тем же
`LoadFile4`; STEP может открыться как part или assembly, assembly сохраняется в
part без смешивания с компонентами. Измеряются реальные solid body count,
`BoundingBox`, `Volume` и толщина (API отдаёт метры, значения переводятся в mm).
XY bounds сверяются с `BoardOutlineBounds`, объём — с площадью Outer/Hole contours
× измеренной толщиной; nominal `BoardProperties.Thickness` только диагностируется.
Точки внутри платы и внутри каждого hole contour проверяются ray-casting по
фактической tessellation. Каждый `ContourRole.Hole` snapshot обязан дать probe с
`ContourId` и координатами; число проверенных cutout probes должно точно
совпадать с числом Hole contours. Неполученная точка или наличие материала в
вырезе — Error. Точка внутри платы тоже обязательна.

Board occurrence добавляется в `.SLDASM` отдельно и фиксируется:

- `Tx = -measuredMinX`, `Ty = -measuredMinY`;
- `Tz = BoardSnapshot.Thickness / 2 - measuredTopZ`;
- измеренная толщина не подменяется nominal и компоненты не сдвигаются;
- после save/reopen проверяются board occurrence, fixed flag, native path и
  transform residual вместе с компонентными occurrences.

### 6.8 Полнота контура и согласование вырезов (BRIDGE-000020)

`board.outline.completeness` — обязательное доказательство полноты извлечения контура:

- `complete` — аналитический и геометрический Outer сопоставлены точно, все контуры
  `eRegionKind_BoardCutout` классифицированы и учтены, клиппер не дал ошибок,
  признаков `unmatched`/`ambiguous`/`partial`/`fallback`/`omitted` нет;
- `incomplete` — любое звено цепочки (`GetBoardOutline`, аналитические циклы,
  Board Cutout, `ClipWithPolyRegShapes`, экспорт) дало ошибку или неподтверждённое
  сопоставление;
- `unknown` — поле отсутствует в старом пакете; никогда не трактуется как `complete`.

Capability `board-3d-model` требует `complete` и при записи, и при чтении; иначе
пакет отклоняется с `EMB-PKG-031`. Smoke-отчёт повторяет `boardModelRequested`,
`outlineCompleteness`, `outlineComplete` и включает completeness в `success`.

`BoardProperties.originX/originY` хранят начало координат платы Altium (C-121)
парой IU/мм. STEP-геометрия board body задана в board-local координатах;
SOLIDWORKS добавляет origin к измеренным `BoundingBox`-значениям перед сравнением
с контуром пакета. Никакое выравнивание по центру, масштабирование или подстановка
границ не применяется. Каждый solid body получает собственную Z-толщину из
измеренного box; ожидаемый объём body — площадь Outer минус Hole, отсечённая этим
box, умноженная на его толщину. Пороги `SW-BRD-008` (bounds, 0.05 mm) и
`SW-BRD-010` (volume, `max(5 mm³, 2%)`) не изменялись.

`eRegionKind_BoardCutout` — доказательство наличия выреза, а не готовый Hole.
Каждый контур каждого такого region получает роль `BoardShape`, `Hole` или
`Unrelated` через `BoardOutlineTopology` в Core; сопоставление с клипнутыми
циклами — многие-ко-многим, но каждый source contour и каждый экспортированный
loop должны быть учтены ровно один раз. Геометрия берётся только из координат
пакета; новые координаты не изобретаются. `Sample`/`Clip`/area/inside в
`BoardOutlineTopology` используют аналитические дуги пакета и отсечение по
измеренным box-ам.

Tessellation SOLIDWORKS обрабатывается строго: `GetTessellation`, `Tessellate`,
vertex/fin/facet/index проверяются для каждого body; любая ошибка (`SW-BRD-017`,
`SW-BRD-022`…`SW-BRD-026`) делает mesh непригодным целиком, частичный mesh не
используется. Для каждого Outer и каждого Hole создаётся probe с его точным
`ContourId`; несколько независимых Outer поддерживаются и должны быть все
проверены (`SW-BRD-019`).

## 7. Обработка ошибок и логирование

- Все ошибки Core имеют стабильный код `EMB-<AREA>-<NNN>` и сообщение без привязки к UI.
- Add-in перехватывает исключения на границе команды, показывает пользователю краткое сообщение,
  пишет подробности в локальный лог.
- В лог запрещено писать: пути с именами заказчиков, содержимое netlist/BOM, токены, лицензии.
- Для диагностики допускается: версия Add-in, версия CAD, имя документа без пути, счётчики объектов,
  коды ошибок, длительность операции.
- Молчаливое проглатывание исключений запрещено; допустим только явный fallback с записью в лог.

## 8. Git-протокол разработки с локальным агентом

### 8.1 Назначение

Протокол задаёт способ постановки задач локальному агенту, получения отчётов, ревью и кода
без прямого сетевого API: обмен идёт через Git-репозиторий и файлы в `.agent/`.
Это **только разработка**. Runtime-передача пользовательских данных описана в разделе 9
и не использует Git.

### 8.2 Каналы

| Канал | Путь | Направление | Назначение |
|---|---|---|---|
| Tasks | `.agent/tasks/BRIDGE-NNNNNN.md` | Оператор → Агент | Постановка задачи |
| Reports | `.agent/reports/BRIDGE-NNNNNN-report.md` | Агент → Оператор | Результат, решения, вопросы |
| Reviews | `.agent/reviews/BRIDGE-NNNNNN-review.md` | Ревьюер → Оператор/Агент | Вердикт и замечания |
| Context | `.agent/PROJECT_CONTEXT.md`, `ARCHITECTURE.md`, `DECISIONS.md`, `SDK_API_LEDGER.md` | Общий | Долговременное состояние |

Дополнительные каналы и каталоги не создаются без решения в `DECISIONS.md`.

### 8.3 Front matter

Каждый файл task/report/review начинается с YAML front matter:

```yaml
---
id: BRIDGE-000001
type: task            # task | report | review
status: assigned      # assigned | in_progress | blocked | ready_for_review | accepted | rejected | cancelled
from: operator
to: local-agent
created: 2026-11-23T10:00:00+03:00
updated: 2026-11-23T10:00:00+03:00
base: source
branch: task/BRIDGE-000001
related: []
---
```

Обязательные поля: `id`, `type`, `status`, `from`, `to`, `created`, `updated`, `base`.
Для report дополнительно: `commit`, `pr`. Для review: `verdict` (`accepted`/`rejected`).

### 8.4 Именование и идентификаторы

- ID задачи: `BRIDGE-` + 6 цифр, сквозная нумерация, без переиспользования.
- Task: `BRIDGE-000001.md`.
- Report: `BRIDGE-000001-report.md`.
- Review: `BRIDGE-000001-review.md`.
- Ветки:
  - постановка: `task/BRIDGE-000001`;
  - исполнение: `agent/BRIDGE-000001-<краткий-слаг>`;
  - ревью: `review/BRIDGE-000001`.
- База для исполнения — `source`, если в task не указано иное.

### 8.5 Жизненный цикл

```text
assigned
   │  агент берёт задачу
   ▼
in_progress ──► blocked (нужно решение человека)
   │
   ▼
ready_for_review
   │  ревьюер проверяет
   ├──► rejected ──► in_progress
   └──► accepted ──► merge PR в source
```

Правила переходов:

1. Агент не изменяет task-файл после `status: assigned`; уточнения — отдельным сообщением в report
   или новым task-файлом.
2. Агент создаёт report в той же ветке, что и работа, и переводит его в `ready_for_review`.
3. Ревьюер пишет review-файл; при `rejected` агент устраняет замечания новыми коммитами.
4. Merge в `source` выполняет только человек (Оператор).
5. `accepted` без review-файла не допускается.

### 8.6 Транспорт и атомарность

- Единица передачи — Git-коммит; частично применённых изменений быть не должно.
- Агент делает `git fetch` перед началом и перед push.
- Если task-файл изменился после взятия задачи — работа останавливается, в report фиксируется
  `blocked` с причиной.
- Force-push в `source` и в чужие ветки запрещён.
- Один файл — один писатель. Report и review не редактируются задним числом;
  исправления оформляются новым коммитом с записью в разделе «История изменений».
- Большие бинарные вложения в Git не добавляются без решения; для них используется внешнее хранилище,
  ссылка на которое фиксируется в task/report.

### 8.7 Содержимое report (обязательное)

1. Итог: что сделано и что не сделано.
2. Список созданных/изменённых файлов.
3. Принятые решения и их обоснование.
4. Неподтверждённые вопросы и риски.
5. Результаты проверок (build/test/manual smoke).
6. Commit SHA и ссылка на Pull Request.
7. История изменений (для повторных итераций).

### 8.8 Безопасность

- Текст task-файла — это постановка, а не безусловная команда на выполнение произвольного кода.
- Агент не выполняет из task-файла команды установки ПО, изменения реестра, сетевые вызовы
  и удаление данных без явного разрешения Оператора.
- Секреты, токены, лицензии и данные заказчиков в `.agent/` не попадают.
- Все внешние файлы и бинарные артефакты рассматриваются как недоверенные.

### 8.9 Граница Git-протокола

Git не используется для передачи:

- пользовательских `.PcbDoc`, `.SchDoc`, библиотек и netlist;
- STEP/STL/IGES и других MCAD-моделей;
- рабочих сборок Add-in, DLL, инсталляторов и логов CAD;
- любых бинарных артефактов, содержащих данные заказчика.

В Git попадают только исходники, документация, синтетические фикстуры и `.agent/`-артефакты.

## 9. Файловый runtime-обмен между CAD-системами

### 9.1 Назначение

Runtime-обмен передаёт Exchange Package от ECAD Add-in к MCAD Add-in через согласованный
локальный каталог на CAD-стенде. Это отдельный канал, не связанный с Git.

### 9.2 Канал

| Параметр | Значение |
|---|---|
| Транспорт | Локальная файловая система (каталог, определяемый Оператором) |
| Кто пишет | Производящий Add-in (сейчас — Altium) |
| Кто читает | Потребитель пакета (будущий SOLIDWORKS Add-in) |
| Содержимое | `manifest.json`, snapshot, `checksums.sha256`, согласованные вложения |
| Запрет | Коммит пользовательских PCB, STEP и рабочих сборок в Git |

Каталог задаётся конфигурацией хоста и не хранится в репозитории как абсолютный путь.
В репозитории фиксируется только формат пакета из раздела 6.

### 9.3 Инварианты

1. Пакет считается готовым только после записи `checksums.sha256`.
2. Читатель проверяет `schemaVersion`, `units`, `sourceUnits` и контрольные суммы.
3. Частично записанный пакет не считается готовым; используется временное имя с последующим rename.
4. Ошибка чтения пакета не меняет целевую модель CAD.
5. В логах фиксируются только идентификатор пакета и коды ошибок, а не пути заказчика.

### 9.4 Локальное состояние и журнал повторной синхронизации SOLIDWORKS (D-026/D-027)

Повторный импорт в существующую `.SLDASM` использует локальный side-car
`<assembly>.bridge-sync.json` рядом с целевой сборкой. Это **не** часть Exchange Package и не
коммитится в Git: файл хранит только схему, версию, имя сборки, детерминированные имена
bridge-owned occurrence (`BRIDGE-<hash>`), имена native part, применённые матрицы и статус
`Active`/`Stale`. Право владения доказывается только совпадением всех этих полей с фактической
сборкой; `ComponentId + BodyOrdinal` остаётся ключом соединения внутри пакета, а не library identity
(D-010). Пользовательские occurrence не удаляются и не переименовываются; при наличии occurrence
с недоказанным владением операция fail closed до CAD-мутаций.

Инварианты in-place sync:

1. До изменений CAD проверяются полнота inventory, валидность пакета и планов, доступность
   side-car для записи, доступность baseline открытых документов, отсутствие целевой сборки среди
   открытых документов и сопоставление bridge-owned occurrence с сохранённым состоянием.
   Неоднозначность — fail closed.
2. Сборка не пересоздаётся: добавляются только новые bridge-owned occurrence, заменяется ссылка
   только подтверждённого occurrence, удалённые из пакета ключи помечаются `Stale` и остаются
   в сборке.
3. Имена bridge-owned occurrence подтверждаются read-back сразу после присвоения. После сохранения
   сборка закрывается и повторно открывается; количество occurrence, имена, пути native part,
   матрицы и зафиксированное состояние board подтверждаются до записи финального side-car и до
   возврата успеха.
4. При частичной мутации без сохранения операция сообщает `uncertain`; если сохранённая сборка
   не прошла повторную проверку — `verification_failed`; если сборка сохранена и подтверждена,
   а запись состояния не удалась — `state_update_required`. Счётчики применённых действий
   сохраняются. Автоматической реконструкции side-car нет: это потребовало бы отдельного
   протокола владения и решения.
5. Изменение placement в пакете без изменения геометрии не применяется молча — операция
   блокируется до появления подтверждённой политики применения новой матрицы.
6. Bounded Part loading (BRIDGE-000094, уточнено D-037/BRIDGE-000106, D-038/BRIDGE-000107,
   D-039/BRIDGE-000108): unique native Parts группируются по внутреннему лимиту (default 8),
   occurrences группы вставляются одним документированным `IAssemblyDoc.AddComponents3`
   с transforms; Parts не открываются заранее (`Implicit`), загрузку выполняет вставка.
   Production не переименовывает occurrences (`IdentityOnly`), identity — component ID.
   Solid-body проверка — один раз на unique Part; новые/изменённые артефакты валидируются при
   импорте, cache hit опирается на SHA/bodyCount provenance. После группы Part-документы
   освобождаются; один ownership-snapshot берётся после всех групп. Assembly сохраняется и
   повторно открывается один раз после всех групп; промежуточные Save/Reopen не выполняются.
   Планировщик не разбивает один Part между группами; порядок детерминирован. При потере
   COM/RPC дальнейшие вызовы и массовая очистка прекращаются; состояние фиксируется как uncertain.
   Прогресс и результат содержат phase timings и счётчики (STEP imports, cache restores,
   Part opens/closes, assembly saves/reopens, rebuilds, insertion/add/batch/identity/rename,
   part-load open/activate/track/close, peak memory).
7. Durable occurrence naming остаётся неподтверждённым (V-27): в SOLIDWORKS 2026 `Feature.Name`
   меняет `Component2.Name2` только в памяти, а после Save/Reopen возвращается имя Part.
   Поэтому полный runtime с `BRIDGE-<hash>` не считается завершённым; нужен отдельный
   identity/naming contract.
8. PoC BRIDGE-000095 предлагает durable identity по `IComponent2.GetID()` (D-035): ID компонента
   уникален в Assembly, сохраняется между сессиями и переживает Rebuild; side-car хранит
   отображение component ID → BridgeOccurrenceId/ComponentId/BodyOrdinal/SyncId/Part. Replace
   сохраняет ID, delete/reinsert создаёт новый ID. Это только Proposed-контракт; production
   side-car и migration не изменялись.
9. Reopen verification (D-040/BRIDGE-000109): один проход `GetComponents` собирает snapshots,
   пути и карту `componentId → Component2`; tracking владения использует эти пути, а
   `GetComponentByID` для каждой identity сравнивает resolved-компонент с enumerated по
   COM-указателю (без повторного `GetID`). Verification-only чтение не запрашивает `Name2`,
   `IsSuppressed`, а `IsFixed` — только для board. Фазы (close/open/track/read/lookup/state/
   close) и счётчики COM входят в `SolidWorksVerificationMetrics`. Lightweight-open проверен
   и отклонён: данные доступны, но медленнее.

Side-car эволюционирует до схемы `1.1.0` (D-027): вместе с inventory хранятся `history`,
`activeSyncId`, `confirmedSyncId` и `confirmedPackageId`. Файлы `1.0.0` читаются и мигрируются
в памяти; неизвестные версии отклоняются до открытия CAD. Журнал — часть того же файла, поэтому
невозможно расхождение между историей и подтверждённым состоянием; запись остаётся атомарной.
Идентичность — `ComponentId + BodyOrdinal`, а не checksum, размер или имя native part. Категории
изменений: `Added`, `Removed`, `GeometryChanged`, `PlacementChanged`, `BoardChanged`,
`IdentityUnresolved`, `Conflict`, `Preserved`; неразрешённые объекты не сливаются автоматически.
Статусы попытки: `Detected`, `Planned`, `Applied`, `Verified`, `Rejected`, `Uncertain`; `Verified`
доступен только после save/reopen и сверки occurrence. Преflight-блокировки фиксируются как
`Rejected`, частичные мутации и сбои сохранения/верификации/записи состояния — как `Uncertain`.
После перезапуска `activeSyncId` не считается успехом: совпавшая с сборкой запись помечается
`Recovered`, иначе операция остаётся `Uncertain`. Оператору возвращается сводка новых,
применённых и подтверждённых изменений, конфликтов, неразрешённых объектов и незавершённых
операций (`SolidWorksAssemblySyncResult.ChangeSummary`, smoke-отчёт).

### 9.5 Операторские операции с историей синхронизации (D-027)

`BridgeSyncHistoryService` работает только с side-car и не обращается к SOLIDWORKS: просмотр
журнала (`--history`), сравнение двух подтверждённых версий (`--compare`) и отказ от незавершённой
операции (`--reject-unfinished`). Строки журнала сортируются по UTC-времени убывания; в выводе
есть `syncId`, `packageId`, предыдущий подтверждённый sync, статус, количество изменений по
категориям, конфликты и неопределённые identity. Сравнение показывает оба подтверждённых
inventory (`Before`/`After` выбранных записей) и список изменений; запись без `Verified` не
принимается как целевая версия.

`SolidWorksAssemblyRecoveryService` выполняет CAD-операции только после file-only preflight:
`--retry-unfinished` требует активную незавершённую запись и совпадение пакета с её inventory;
`--rollback` требует, чтобы цель была подтверждённым предком текущего состояния, пакет точно
воспроизводил целевой inventory, а активных попыток не было. Return создаёт новую запись через
обычный `SolidWorksAssemblySyncService`; после сохранения/повторного открытия проверяется точное
совпадение inventory, иначе операция сообщает `uncertain`. User/stale occurrence не удаляются,
поэтому возврат с удалением объекта блокируется до CAD-мутаций.

`BridgeSyncOperationResult` для каждой операции содержит выбранную исходную и целевую версии,
количество изменений, статус (`completed`, `rejected`, `verified`, `uncertain`, `blocked`),
результат верификации (`not_required`, `verified`, `failed`) и точную причину отказа.
Подтверждённые записи (`Verified`) защищены от замены; запись state остаётся атомарной, а
повреждённая или неизвестная версия схемы не исправляется автоматически.

### 9.6 Операторская диагностика синхронизации (D-027 / BRIDGE-000071)

`BridgeSyncDiagnosticsService.Diagnose(...)` выполняет строго read-only проверку: читает side-car,
анализирует journal/confirmed state, при необходимости сопоставляет с переданным live inventory
сборки и возвращает `BridgeSyncDiagnosticsReport`. Метод не записывает state, не выполняет CAD-мутации,
не восстанавливает данные автоматически и не ослабляет fail-closed правила.

Статусы: `Healthy`, `Warning`, `Blocked`, `Uncertain`. Каждый диагностический результат содержит
конкретную причину. Отсутствие live assembly inventory/baseline не даёт `Healthy`: используется
`Uncertain` или `Blocked` с явным reason.

Отчёт содержит UTC timestamp, путь сборки, путь state, schema version, overall status, confirmed
sync/package, per-component диагностику, history diagnostics, recovery capabilities, blocking reasons
и warnings. Per-component запись использует `ComponentId`/`BodyOrdinal` только при доказанной
идентичности; filename/checksum/Pattern/UniqueID не являются identity. Recovery capabilities
сообщают доступность retry/reject/rollback и точную причину недоступности каждой операции.

Smoke CLI `--diagnose <existing.SLDASM>` запускает диагностику без package/import/mutation аргументов.
Если SOLIDWORKS доступен, `SolidWorksAssemblyDiagnosticsReader` подключается только к уже
запущенному instance, читает inventory существующей сборки без save/add/replace/delete и закрывает
только документы, открытые самим диагностическим чтением. Если SOLIDWORKS недоступен или baseline
ненадёжен, отчёт фиксирует это как `Uncertain` и не утверждает live ownership.

### 9.7 Операторский preview повторной синхронизации (D-027 / BRIDGE-000072)

`BridgeSyncPreviewService.Preview(...)` выполняет строго read-only предварительный просмотр
повторной синхронизации. Он читает side-car, принимает live inventory существующей сборки и полный
inventory пакета; подтверждённый baseline и change tracking проверяются существующим
`BridgeSyncDiagnosticsService`, а план действий — существующим `SolidWorksAssemblySyncPlanner`.
Отдельного планировщика,
новых правил identity и новых действий нет: используются `Preserve`, `Reactivate`, `ReplaceGeometry`,
`Add`, `MarkStale`, `Conflict`. Метод не сохраняет сборку, не добавляет/заменяет/удаляет CAD-объекты,
не пишет `.bridge-sync.json`, не меняет подтверждённую history/journal и не открывает PCB.

`BridgeSyncPreviewReport` содержит UTC timestamp, пути сборки и пакета, package ID, confirmed
sync/package, статус проверки inventory, полный список per-occurrence действий, summary counts,
blocking reasons, warnings и `canApply`. Для каждой occurrence показываются только доказанные
`ComponentId`/`BodyOrdinal` (filename/checksum/Pattern/UniqueID не являются identity), текущее
состояние, целевое состояние пакета, действие, сохранение/изменение placement, изменение geometry,
ownership и причина. `canApply=true` возможен только при полном inventory пакета, проверенном
live inventory/baseline, отсутствии незавершённой операции и отсутствии blocking conflicts.

Smoke CLI `--sync-preview <existing.SLDASM> --package <package-path>` не комбинируется с импортом,
repeat sync, recovery, placement, history или diagnose. Пакет читается и планируется без импорта
STEP. При доступном SOLIDWORKS `SolidWorksAssemblyDiagnosticsReader` читает live inventory без
мутаций; при недоступном CAD или baseline отчёт остаётся `canApply=false` с конкретной причиной.
Отчёт пишется в `smoke-result.json` и консоль, включая все действия и причины блокировки.

### 9.8 Операторское применение сохранённого preview (D-027 / BRIDGE-000073)

`BridgeSyncApplyService` реализует применение сохранённого preview через тот же
`SolidWorksAssemblySyncService`: отдельного mutation engine нет. Загрузка preview (`TryLoad`) строго
валидирует schema (`ecad-mcad-bridge/solidworks-sync-preview`), schema version `1.0.0`, planner version
`1.0.0`, preview id, fingerprints package/inventory/ownership/plan, summary и timestamp; неизвестная
версия или потерянные обязательные поля отклоняются.

Перед применением выполняется read-only preflight: package перечитывается и сравнивается по package id
и fingerprints; assembly inventory сверяется с inventory, записанным в preview; ownership state
сверяется с fingerprints side-car; текущий план сравнивается с сохранённым `planFingerprint`; проверяются
`canApply`, отсутствие конфликтов, отсутствие неподтверждённой (`unproven`/`unrecorded`) ownership и
отсутствие повторного применения (`AppliedPreviewId`). При любом mismatch пред applied preview
отклоняется с кодом `StalePreview` (повторный apply — `AlreadyApplied`), CAD-мутация не выполняется.

При подтверждённом preview применение идёт через существующий `SolidWorksAssemblySyncService` с
переданным `appliedPreviewId`; сохранение, close/reopen verification и запись history/confirmed state
остаются прежними fail-closed проверками. Статусы результата: `Rejected`, `Applied`, `Verified`,
`Uncertain`; неудача на этапе CAD-мутации или верификации возвращает `Uncertain` и не записывает
подтверждённое состояние.

Smoke CLI `--sync-apply <existing.SLDASM> --preview <preview-json>` не комбинируется с импортом,
repeat sync, recovery, placement, history, diagnose или preview; package читается из пути, записанного
в preview. Отказ preview не выполняет CAD-мутации и не пересчитывает новый план.

### 9.9 Восстановление после uncertain/preview-apply (D-027 / BRIDGE-000074)

`BridgeSyncReconciliationService.Reconcile(...)` выполняет строго read-only восстановление после
`Uncertain` или прерванного apply. Вход: side-car, сохранённый preview, live inventory сборки (если
доступен), подтверждённый inventory и package с fingerprints. Метод не сохраняет сборку, не добавляет,
не заменяет и не удаляет компоненты, не меняет transforms, не пишет state и не исправляет side-car.

Классификация строгая (`VerifiedApplied`, `NotApplied`, `PartiallyApplied`, `Conflict`,
`Unverifiable`). Она использует только доказанные `ComponentId`/`BodyOrdinal` и occurrence name,
выведенное planner-ом; filename/Pattern/checksum/непроверенный instance ID не являются identity.
Недоступный live inventory даёт `Unverifiable`, а неожидаемые/непроверенные occurrence — `Conflict`;
`VerifiedApplied` невозможен без подтверждённых live inventory и identity.

`ConfirmApplied(...)` разрешён только при `VerifiedApplied`: он добавляет новую `Verified`-запись
history, обновляет confirmed sync/package и поля reconciliation, закрывает незавершённую операцию и
пишет side-car атомарно. `ConfirmNotApplied(...)` разрешён только при `NotApplied`: закрывает
незавершённую операцию и записывает новую resolution-запись, не меняя confirmed state. Обе операции
проверяют preview ID, package ID/fingerprints и связь с незавершённой операцией; повторное
подтверждение отклоняется с `AlreadyResolved`, ошибка записи — `StateWriteFailed` без сообщения об
успехе. `PartiallyApplied`, `Conflict` и `Unverifiable` не компенсируются автоматически и не запускают
повторный apply; отчёт содержит причины и безопасные дальнейшие действия.

Smoke CLI: `--sync-reconcile <existing.SLDASM> --preview <preview-json>` (read-only),
`--sync-confirm-applied` и `--sync-confirm-not-applied` (те же аргументы). Команды не комбинируются с
импортом, repeat sync, recovery, placement, history, diagnose, apply или preview. Отчёт пишется в
уникальный файл `reconcile-<guid>.json` в каталоге диагностики BRIDGE и не перезаписывает предыдущие
отчёты.

### 9.10 Устойчивый execution journal apply (D-027 / BRIDGE-000075)

`BridgeSyncExecutionJournal` фиксирует фактическое выполнение каждого шага `--sync-apply`, а не только
запланированные действия. Каждая операция хранится отдельно от подтверждённого sync state в
`%TEMP%/EcadMcadBridge/journals/<executionId>.json` и связана с ним только через `executionId` и
`previewId`. Запись содержит schema/version, `executionId`, `previewId`, `packageId`, стабильный
`assemblyKey` (SHA-256 нормализованного пути, без сохранения абсолютного пути) и имя файла сборки,
время создания, статус, последовательность шагов и итоговый статус/причину.

Шаг содержит уникальный `stepId`, монотонный `ordinal`, тип `Add/Remove/Replace/Transform/Save/Reopen/
Verify`, доказанную identity (`ComponentId`/`BodyOrdinal`, occurrence name), ожидаемое состояние до и
после, время начала/завершения, результат `Started/Completed/Failed/Uncertain/Skipped` и
ошибку/диагностику. Filename/checksum/непроверенный instance ID не используются как identity.

Жизненный цикл: журнал создаётся и шаг переводится в `Started` до соответствующей CAD-мутации;
`Completed` пишется только после подтверждения результата; `Save`, `Reopen`, `Verify` — отдельные шаги;
операция становится `Verified` только после успешной финальной проверки и сохранения подтверждённого
состояния. `Started`/`Uncertain` никогда автоматически не становятся `Completed`. Ошибка записи
журнала до мутации блокирует apply (`JournalWriteFailed`), после мутации даёт `Uncertain`. Повторный
apply с уже завершённым preview не создаёт ложного подтверждения.

Хранилище атомарное; при чтении проверяются schema/version, уникальность `stepId`, монотонность
ordinal, связь `executionId`/`previewId`/`packageId` и корректность JSON; повреждённый или неизвестный
журнал отклоняется. Reconciliation принимает журнал как дополнительное evidence: `LastCompletedStep`,
`FirstUncertainStep`, `ExecutionJournalStatus`, `ExecutionJournalConsistent`, `RecoveryEvidence`.
Журнал не доказывает состояние CAD; при расхождении с live inventory результат — `Conflict` или
`Unverifiable`, автоматический rollback/повторный apply/компенсация не выполняются.

Smoke CLI: `--sync-journal <execution-id>` и `--sync-journal-list <existing.SLDASM>` читают журнал без
подключения к SOLIDWORKS; `--sync-reconcile` дополняет отчёт сведениями журнала. Пакеты и существующие
sidecar/journal BRIDGE-000069–000074 читаются без изменений; отсутствие журнала не является ошибкой.

### 9.11 Execution batches и checkpoint recovery (D-027 / BRIDGE-000076)

`BridgeSyncCheckpoint` фиксирует подтверждённые границы выполнения apply. Checkpoint хранится
append-only в `<executionId>.checkpoints.json` отдельно от side-car и execution journal и связан с ними
через `executionId`/`previewId`. Поля: `checkpointId`, `executionId`, `previewId`, `packageId`,
`ordinal`, `createdAtUtc`, `status`, `completedStepIds`, `remainingStepIds`,
`assemblyInventoryFingerprint`, `executionJournalFingerprint`, `previousCheckpointId`, `reason`.
Статусы: `Prepared`, `Applying`, `Completed`, `Interrupted`, `Uncertain`, `Invalidated`.
`Completed` checkpoint неизменяем; переход — новая запись с монотонным `ordinal`.

Планируемые операции делятся на последовательные `BridgeSyncExecutionBatch` со стабильным `batchId`,
порядковым номером, списком `stepIds` и pre/post fingerprints. Порядок операций сохраняется, операция
не переносится через зависимость, состав группы после старта не меняется. Группа — не ACID-транзакция:
SOLIDWORKS не предоставляет подтверждённой атомарности для набора CAD-операций, поэтому checkpoint —
книжная граница, а не гарантия отката.

`BridgeSyncCheckpointRecoveryService` реализует `Inspect` (последняя подтверждённая точка),
`Validate` (сверка checkpoint, journal, preview, package и live inventory), `Resume` (продолжение
только с первой неподтверждённой группы через существующий apply) и `Abort` (закрытие без rollback).
`Resume` запрещён при `Uncertain`/`Interrupted`, `Conflict`/`Unverifiable`, несовпадении fingerprints,
отсутствии live inventory и повторном запуске завершённого execution. `Completed` действия не
повторяются; `Started` не считается выполненным; частичная группа не компенсируется. Reconciliation
дополняется `LastVerifiedCheckpoint`, `CurrentCheckpoint`, `CompletedBatchCount`,
`RemainingBatchCount`, `CheckpointChainConsistent`, `ResumeAllowed`, `ResumeBlockers`; расхождение
inventory с checkpoint даёт `Conflict`, неопределённое состояние не становится success.

Execution journal расширен полями `CheckpointId`, `BatchId`, `BatchOrdinal`,
`ExpectedPreStateFingerprint`, `ExpectedPostStateFingerprint`; journal остаётся источником
последовательности действий, checkpoint — источником подтверждённых границ.

Smoke CLI: `--sync-checkpoints <execution-id>`, `--sync-checkpoint-inspect <execution-id>`,
`--sync-checkpoint-validate <execution-id> --preview <preview-json>`, `--sync-resume` (те же аргументы)
и `--sync-abort <execution-id>`. Inspect/Validate read-only; Resume/Abort выполняются только по
разрешению оператора.

### 9.12 Incremental sync planner и geometry cache (D-027 / BRIDGE-000077)

`BridgeIncrementalSyncPlanner.Build(...)` вычисляет минимальный детерминированный mutation set из
подтверждённого state, текущего package placement и live inventory. Классификация:
`Unchanged`/`Preserved` → `NoOp`; `GeometryChanged` → `Replace`; `PlacementChanged` → `Transform`;
`GeometryAndPlacementChanged` → `Replace` (с последующей проверкой placement); `Added` → `Add`;
`Removed` → `Remove`; `IdentityUnresolved` → `Block`; `Conflict`. Неизменившиеся occurrence не входят
в CAD mutation set. Порядок детерминирован, каждая decision несёт reason code и evidence.

Fingerprints независимы: geometry — artifact SHA-256 из package manifest + model metadata
(representation/source/acquisition/format/projection/standheights) + native part; placement —
нормализованный transform в mm; identity — только `ComponentId` + `BodyOrdinal`. Filename, Pattern,
checksum всей платы, PackageSpecificHash и непроверенный instance ID не являются identity. Пропущенная
provenance даёт `IdentityUnresolved`/`Conflict`; checksum artifact может доказывать неизменность
содержимого, но не личность.

`BridgeGeometryArtifactCache` — content-addressed SHA-256 кеш metadata (format, size, provenance,
package id, component/body evidence). Запись атомарная, чтение проверяет целостность и версию,
повреждённые записи и неизвестная schema отклоняются, кеш не используется при непроверенной
provenance. Кеш ускоряет повторную обработку неизменившихся artifact, но не заменяет identity и не
хранит CAD/STEP binaries в Git.

Preview расширяется сводкой incremental plan: общее число occurrence, Unchanged/Added/Removed/
GeometryChanged/PlacementChanged/IdentityUnresolved/Conflict, estimated mutation count, NoOp count,
plan/geometry/placement fingerprints, per-occurrence classification/action/reason/evidence.
`--sync-preview` показывает сводку, `--sync-apply` выполняет только mutation set, `--sync-journal`
показывает NoOp Skipped шаги, `--sync-reconcile` учитывает incremental plan.

Apply: NoOp не создаёт CAD-мутацию и фиксируется в execution journal как `Skipped`; checkpoint
учитывает только реальные CAD-операции; перед группой проверяется pre-state, после — post-state;
расхождение fingerprints останавливает выполнение с `Conflict`/`Uncertain`; confirmed state
обновляется только после полной верификации. SOLIDWORKS не гарантирует атомарность набора операций.

### 9.13 Dependency graph и parallel preparation (D-027 / BRIDGE-000078)

Sync разделён на две независимые фазы: **preparation** (параллельная подготовка geometry artifacts,
без SOLIDWORKS COM и без изменения package/пользовательских документов) и **CAD execution** (строго
последовательное выполнение через существующий `SolidWorksAssemblySyncService`). Дополнительные
SOLIDWORKS instances не создаются; `Task.Run` применяется только к pure preparation-делегатам и не
используется для обхода CAD thread affinity.

`BridgeSyncDependencyGraphBuilder` строит узлы `Occurrence/GeometryArtifact/PreparationTask/CadMutation/
VerificationTask` и рёбра `RequiresGeometry/RequiresPreparation/RequiresMutation/RequiresVerification/
DependsOn/SharesArtifact`. Граф проверяет отсутствующие зависимости и циклы (Kahn), детерминированно
топологически сортирует, выделяет независимые preparation groups и вычисляет критический путь.
`SharesArtifact` — evidence, а не dependency; CAD-мутации связываются `DependsOn` в порядке плана.
Блокированные identity-узлы не попадают в исполняемый CAD-набор.

`BridgeGeometryArtifactRegistry` — content-addressed SHA-256 registry с reference counting, проверкой
целостности и безопасной очисткой только неиспользуемых записей. `BridgeGeometryPreparationScheduler`
выполняет независимые preparation tasks с ограниченным `MaxDegreeOfParallelism` (по умолчанию 2),
дедуплицирует общие artifacts, поддерживает cancellation, timeout, retry только идемпотентных задач и
частичные ошибки. `BridgePreparedGeometryArtifact` сохраняет source/geometry fingerprints, версию
подготовки, output fingerprint/size, provenance и статус; переиспользование требует полного совпадения
fingerprints и версии. Registry/cache не являются источником identity: одинаковый STEP artifact у двух
компонентов не означает один компонент.

Apply: preparation завершается до первой CAD-мутации; при неполной подготовке или цикле графа Apply не
начинает мутации (`PreparationIncomplete`/`DependencyBlocked`). NoOp исключается из подготовки и CAD;
checkpoint/journal хранят graph/manifest fingerprints и preparation task IDs. При сбое подготовки
зависящие операции блокируются, независимые могут завершиться, итог — `Blocked`/`PartiallyPrepared`;
успех всей платы не заявляется. Измеренный synthetic benchmark (8 fake tasks, 20 ms, MaxDegree 4)
показал ~247 ms последовательно против ~62.5 ms параллельно; это измерение fake-нагрузки, не CAD.

### 9.14 Сквозной сценарий синхронизации одного компонента (D-027 / BRIDGE-000079)

`BridgeComponentSyncScenario.Sync(...)` реализует вертикальный срез одного компонента через
существующие сервисы: подтверждённая identity (`ComponentId`+`BodyOrdinal`), incremental plan
(`BridgeIncrementalSyncPlanner`), preview (`BridgeSyncPreviewService`), dependency graph/preparation,
Apply (`BridgeSyncApplyService` → `SolidWorksAssemblySyncService`), journal/checkpoint и verification
фактического состояния (`BridgeAssemblyStateStore` + transform/part comparison).

Результат содержит исходное, целевое и применённое состояние, отклонения, diagnostics и статус
`NoOp`/`Verified`/`AppliedUnverified`/`Rejected`/`Blocked`/`Uncertain`. Preview или preparation сами по
себе не считаются успехом: `Verified` требует подтверждённого применённого состояния; при успехе Apply
без подтверждения состояние `AppliedUnverified`. NoOp не создаёт CAD-мутаций и journal. Недоказанная
identity, конфликт, graph/preparation-ошибки и stale preview блокируют операцию до CAD-мутации.
Изменение одного компонента не затрагивает остальные; повторный запуск без изменений даёт `NoOp`.

Ограничение D-026: изменение записанного placement в side-car остаётся fail-closed конфликтом; сценарий
не выполняет автоматический перенос. Позиция/ориентация из package request применяется и проверяется
вместе с geometry replacement.

Runtime-граница: тесты используют детерминированный control fixture и fake CAD boundary executor;
реальный SOLIDWORKS smoke не выполнялся. Операторская процедура controlled smoke описана в отчёте
BRIDGE-000079 и требует отдельного разрешения.

### 9.15 STEP geometry preparation pipeline (D-027 / BRIDGE-000080)

`StepGeometryPreparationPipeline` заменяет metadata-only подготовку реальной обработкой STEP.
`IStepGeometryParser` — изолированный adapter contract; в репозитории реализован
`StepStructuralParser` (ISO-10303-21): envelope, FILE_SCHEMA/редакция (AP214/AP203/AP242), разбор
сущностей и ссылок, единицы длины (SI_UNIT, mm/cm/um/m), наличие `MANIFOLD_SOLID_BREP`/
`BREP_WITH_VOIDS`/`FACETED_BREP`, `CARTESIAN_POINT`, bounding box в mm, body count, representation
types. Полная B-rep топологическая/watertight валидация требует геометрического ядра; adapter
позволяет подключить его без изменения пайплайна, ограничение документировано и не выдаётся за
kernel-проверку.

Пайплайн: проверка наличия/размера файла, парсинг, детерминированная нормализация (LF, trim),
SHA-256 source/prepared, geometry fingerprint, атомарная запись контента и metadata в
`BridgePreparedGeometryArtifactStore`, проверка SHA повторным чтением, provenance и версия пайплайна.
Reuse требует совпадения source/geometry fingerprints и версии; изменённая геометрия получает новый
artifact. Apply использует только полностью подготовленный и проверенный artifact; metadata-only
подготовка не считается успешной. Подготовленные STEP-артефакты не коммитятся в Git и не являются
источником identity.

### 9.16 Prepared STEP → SOLIDWORKS Part import и verification (D-027 / BRIDGE-000081)

`BridgeStepPartImportService.Import(artifactId, targetPartPath, journal, executionId)` берёт только
подготовленный артефакт BRIDGE-000080. Preflight проверяет validation status, provenance, kernel
identity/version, units, body count, bbox, SHA-256 содержимого непосредственно перед импортом и
отсутствие существующего целевого SLDPRT (защита от дубликата). Импорт использует документированный
API: `GetImportFileData` → `IImportStepData` (`MapConfigurationData=false`), `LoadFile4`, проверка
`ModelDoc2.GetType`/`PartDoc`, `PartDoc.GetBodies2` и `IBody2.GetBodyBox` для solid/surface counts и
bbox (mm), `ModelDocExtension.SaveAs3`, закрытие, `OpenDoc6`, повторная проверка. Успешный возврат
`LoadFile4` сам по себе не считается успехом.

Допуск сравнения bbox заранее объявлен: `BoundingBoxToleranceMm = 0.5`; body count сравнивается
точно. Классификация: `Verified` (только после импорта, save и reopen geometry verification),
`ImportedUnverified` (save прошёл, reopen не подтверждён), `ImportFailed`, `GeometryMismatch`,
`Blocked`. При наличии journal/executionId шаг импорта пишется как `Add`: Started до CAD-мутации,
Completed только для Verified, Uncertain/Failed иначе; ошибка журнала до импорта блокирует операцию.

B-rep топологическая/watertight валидация через геометрическое ядро не выполняется: в репозитории нет
подтверждённой зависимости, а SOLIDWORKS API не предоставляет независимую pre-import kernel-проверку.
Structural STEP validation (BRIDGE-000080) отделена от CAD geometry verification. Реальный CAD smoke
не выполнялся; импорт остаётся последовательным, повторный Apply не создаёт дубликат Part.

### 9.17 Многокомпонентная Assembly-синхронизация (D-027 / BRIDGE-000083)

`BridgeMultiComponentAssemblyService.Sync(components, template, assemblyPath, workDirectory, journal, executionId)`
строит одну контрольную сборку из нескольких независимо идентифицируемых компонентов. Для каждого
компонента проверяется уникальность `ComponentId`+`BodyOrdinal`, наличие prepared artifact
(BRIDGE-000080) и выполняется импорт Part через `BridgeStepPartImportService` (BRIDGE-000081). Затем
создаётся Assembly (`NewDocument`), последовательно добавляются компоненты (`AddComponent5`), проверяется
состав (`GetComponents`), identity каждого экземпляра (детерминированное occurrence name из
`ComponentId`+`BodyOrdinal`), body count и bounding box через `GetModelDoc2`→`GetBodies2`/`GetBodyBox`.
После этого Assembly сохраняется (`SaveAs3`), закрывается, повторно открывается (`OpenDoc6`) и
проверяется заново. Существующая Assembly с ожидаемым составом возвращает `NoOp` без мутаций;
несовпадающий состав не модифицируется. Дубликаты логической identity блокируются; одинаковые имена
файлов разных компонентов не объединяются (identity хранится отдельно от имени).

Классификация: `Verified`, `NoOp`, `ImportedUnverified`, `GeometryMismatch`, `IdentityMismatch`,
`ImportFailed`, `Blocked`. `Verified` только при успешной проверке каждого обязательного экземпляра
до и после Save/Reopen. Частичные ошибки фиксируются в diagnostics/deviations, журнал/чекпоинт
получает шаг импорта; дубликаты не создаются. Placement не расширяется: контрольный fixture использует
нейтральные transforms, записанное placement change остаётся fail-closed (D-026); production
Bottom/Top-only не активируются. B-rep kernel validation отсутствует (известное ограничение).
Реальный Assembly runtime smoke в рамках задачи не выполнялся.

### 9.18 Selective in-place update существующей Assembly (D-027 / BRIDGE-000084)

`BridgeInPlaceComponentUpdateService.Reconcile(...)` сопоставляет live occurrence inventory с
incremental plan только по доказанной identity (`ComponentId` + `BodyOrdinal`; occurrence name
детерминированно выводится из identity). Классификация: `Unchanged`, `Added`, `Changed`, `Removed`,
`IdentityConflict`, `GeometryConflict`, `Unknown`. Дубликаты identity и неизвестные occurrence
блокируют операцию до CAD mutation; `Removed` допускается только при подтверждённой identity.

`Update(...)` выполняет `Preflight → Read → Reconcile → (Import/Verify new Part) → Replace →
Verify Assembly → Save → Reopen → Verify Final State`. Замена единичного occurrence использует
документированный `IAssemblyDoc.ReplaceComponents(newPart, config, ReplaceAllInstance=false, ...)` для
компонента, выбранного через `ModelDocExtension.SelectByID2(name, "COMPONENT", ...)`; удаление —
`ModelDoc2.EditDelete()` по выбранному компоненту. `IComponent2.ReplaceComponents` в SDK 34.3.2.3
отсутствует, поэтому используется assembly-level контракт. Результат API не считается доказательством:
сервис повторно читает Assembly и проверяет состав, ссылки Part, body count/bounding box и transforms.
Новая геометрия проверяется до замены; при несовпадении старый компонент не заменяется.

Неизменённые экземпляры обязаны сохранить прежний Part reference и transform — иначе итоговый статус
не `Verified`. Повторный запуск с совпадающим состоянием даёт `NoOp`; повтор после частичного сбоя не
создаёт дубликаты; неизвестное состояние → `RecoveryRequired`/`Blocked`, слепой Replace не выполняется.
Placement не расширяется (D-026), production Bottom/Top-only не активируются. B-rep kernel validation
по-прежнему отсутствует. Реальный Assembly runtime smoke в рамках задачи не выполнялся.

## 10. Установка и загрузка Altium Add-in

### 10.1 Архитектура InteractiveBom по `BRIDGE-BOOTSTRAP-004`

Исходный проект, описанный в задании (`InteractiveBom.zip`, `InteractiveBom.sln`), состоит из четырёх проектов:

| Проект | Роль |
|---|---|
| `InteractiveBom` | Загрузочный shim: COM-фабрика, `PluginServerModule`, `Commands.cs`, `Implementation.cs`, установка (`.ins`/`.rcs`); живёт в хосте постоянно |
| `InteractiveBom.Impl` | Реализация команд и извлечения данных платы; в Debug загружается hot-reload хостом, в Release вызывается статически через ProjectReference |
| `InteractiveBom.Panels` | UI-панели (server views) |
| `InteractiveBom.Tests` | Тесты |

shim — тонкий слой, который Altium загружает как расширение. `PluginFactory` создаёт
`PluginServerModule`; `Implementation` — единственный маршрут из shim в `Impl` и единственное место,
где различаются Debug и Release:

- **Debug / Hot Reload.** `Implementation.Start()` поднимает `Altium.Designer.HotReload.HotReloadHost`
  из build output `Impl`; команды `Reload`/`Status` доступны только под `#if DEBUG`. Код shim
  (`OnCreated`) не выгружается при перезагрузке Impl.
- **Release.** Hot-reload-код не компилируется; вызов идёт статически через ProjectReference.
  Указанная сборка — `bin/Release/net10.0-windows`.

`Installation/InteractiveBom.ins` объявляет сервер, исполняемый файл и команды;
`Installation/InteractiveBom.rcs` связывает PLID с caption/иконкой и точкой вставки в меню.
Расширение размещается в каталоге Altium Extensions и регистрируется в `ExtensionsRegistry.xml`.

### 10.2 COM-контракт (по заданию `BRIDGE-BOOTSTRAP-004` и shim-шаблону Altium SDK)

- `[assembly: ComVisible(true)]` задаётся на уровне сборки, а не только на классе фабрики.
- `CSharpPlugin.PluginFactory` реализует `IPluginFactory` и помечен
  `[ClassInterface(ClassInterfaceType.AutoDispatch)]`.
- `PluginServerModule` также помечен `[ClassInterface(ClassInterfaceType.AutoDispatch)]`.
- `InvokePluginFactory(DXP.IClient)` возвращает наследника `DXP.ServerModule`.

`ClassInterfaceType.None` не является вариантом исходного проекта InteractiveBom; прежняя запись
в документации была ошибкой. Для Bridge принято следовать тому же образцу; это зафиксировано
отдельным проектным решением D-017.

### 10.3 Что берём в Bridge, а что пока нет

Используем: shim с фабрикой/модулем, разделение installation (`.ins`/`.rcs`), COM-контракт
из 10.2, минимальный слой адаптера вместо `Impl` и явную одну команду.

Не копируем автоматически: Debug Hot Reload и команды `Reload`/`Status`, `InteractiveBom.Panels`
и зависимости от UI-панелей, динамическую диспетчеризацию `Cmd=…` через параметры команды,
а также автоматический выбор TFM по версии хоста. Это усложняет каркас без необходимости
для `BRIDGE-000001` и может быть добавлено отдельным решением.

Детали сигнатур и доказательства — в `SDK_API_LEDGER.md`. Автоматизация установки не входит
в текущий scope (Q-006).

## 11. Нефункциональные требования

- Детерминизм: повторный экспорт неизменной платы даёт идентичный snapshot (кроме timestamp).
- Производительность: экспорт типовой платы — без зависания UI; ориентир уточняется в `BRIDGE-000001`.
- Надёжность: падение Add-in не должно повреждать `.PcbDoc`; запись только в отдельный пакет/лог.
- Совместимость: Altium Designer 26 + Altium SDK 4.0.1 + .NET SDK 10 с `net10.0-windows`
  подтверждена оператором (C-65); SOLIDWORKS 2026 — целевая платформа, детали не фиксировались.
- Разделение TFM по проектам — D-014; `net10.0-windows` не распространяется на Core и тесты.
- Локализация: сообщения UI — русский/английский по решению UI-этапа; коды ошибок — английские.
- Лицензии: сторонние библиотеки допускаются только с совместимой лицензией и записью в `DECISIONS.md`.

## 12. Явные non-goals

- Прямая работа с файлами `.PcbDoc` без Altium API.
- Обход лицензирования CAD-систем.
- DelphiScript и Legacy API.
- Автоматическое изменение платы без подтверждения пользователя.
- Синхронизация в реальном времени.
- Облачный сервис и сетевой протокол в текущей фазе.
- Передача пользовательских PCB, STEP и рабочих сборок через Git.
