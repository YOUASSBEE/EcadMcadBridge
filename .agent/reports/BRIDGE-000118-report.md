---
id: BRIDGE-000118
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-03T12:20:00+03:00
updated: 2026-12-03T12:20:00+03:00
base: source
branch: agent/BRIDGE-000118-step-representation
commit: d239531
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/81
related: [BRIDGE-000117, BRIDGE-000116, BRIDGE-000115, BRIDGE-000109, BRIDGE-000108, BRIDGE-000107, BRIDGE-000106]
---

# BRIDGE-000118 — STEP assembly support and geometry-less representation

## 1. Итог

**Status: `passed`.**

Все 30 STEP assets получили однозначное representation decision:

| representationKind | Компонентов | Основание |
|---|---:|---|
| `Part` | 122 | 22 solid STEP assets, обычный Part workflow |
| `Subassembly` | 5 | T1, T2, L2, J1, J2 — STEP assemblies |
| `Geometryless` | 3 | C3, C4, C5 — пустые STEP placeholders |

Выбрано **native subassembly**, а не flatten:

- STEP assembly импортируется в `SLDASM`, вложенные компоненты и их transforms
  сохраняются;
- верхнеуровневый occurrence имеет один `GetID`, который восстанавливается
  после Save/Close/Reopen;
- bounding box native subassembly совпадает с геометрией исходного STEP и с
  flattened Part с точностью ≤ 0.001 мм;
- flatten остаётся проверенным fallback, но теряет вложенную identity.

C3/C4/C5 имеют **явный `Geometryless` representation**. Исходный PcbLib
содержит embedded 3D model (`MODEL.EMBED=TRUE`, `CAP-SMD_L7.3-W4.3-RD_177EC0013`,
checksum `61717151`), то есть пустой STEP — это **`ExportFailure`**, а не
отсутствие модели. Пока модель не извлечена/не переэкспортирована, пустой
native Part используется только как логический occurrence; геометрия и bbox
не выдумываются.

Package representation manifest валиден: 130/130 записей, structural и
artifact SHA-256 проверки пройдены. PcbLib, database record и STEP provenance
разделены. Обычный Part workflow не изменён.

Полный импорт 130 occurrences, global Bottom placement и изменение D-024
не выполнялись. Исходная PCB не изменилась.

## 2. Сравнение представлений пяти STEP assemblies

Evidence: `.agent/calibrations/BRIDGE-000118/representation-comparison.json`,
`.agent/calibrations/BRIDGE-000118/assembly-runtime-results.json`.

| Asset | STEP | Nested components | Native bodies | Native bbox = STEP | Flatten bodies | Bbox match | Native GetID после Reopen | Выбор |
|---|---|---:|---:|---|---:|---|---|---|
| T1 | `fc7665a8…069f7` | 11 | 10 | да | 10 | да | да | Subassembly |
| T2 | `ec1ca084…aca1b` | 3 | 1 | да | 1 | да | да | Subassembly |
| L2 | `42e0aaa9…5de9d` | 3 | 1 | да | 1 | да | да | Subassembly |
| J1 | `bb4e2d7d…b772b` | 2 | 1 | да | 1 | да | да | Subassembly |
| J2 | `cde4338b…6d8c9b` | 2 | 1 | да | 1 | да | да | Subassembly |

Ключевой технический результат: `AddComponent4`/`AddComponent5` возвращают
`null` для только что сохранённого `SLDASM`, если исходный assembly не открыт
в сессии. После `OpenDoc6` подсборки обе операции добавления работают, и
верхнеуровневый occurrence сохраняет identity. Это ограничение harness-а, а
не геометрии; оно зафиксировано для будущего production-кода.

Сравнение по критериям:

- **Геометрия**: native и flatten дают одинаковый bbox; native сохраняет
  вложенные тела и transforms.
- **Количество тел**: совпадает (10/1/1/1/1).
- **Bounding box**: совпадает после нормализации на тестовый сдвиг 10/20 мм.
- **Внутренние transforms**: native сохраняет; flatten запекает.
- **Размер**: native 681/221/221/707/704 KB; flatten 314/78/78/506/596 KB.
- **Время import+save**: native 8.4/5.8/6.2/7.3/8.1 s; flatten
  8.4/7.9/8.4/9.9/9.7 s.
- **Save/Reopen**: true для обоих.
- **Persistent identity**: native top-level `GetID` восстановлен; flatten
  также сохраняет `GetID`, но теряет вложенную identity.
- **Влияние на workflow**: native использует существующий путь
  `AddComponent4`; обычный Part workflow не затронут.

## 3. Empty STEP placeholders C3/C4/C5

Evidence: `.agent/calibrations/BRIDGE-000118/geometryless-results.json`.

Все три компонента используют footprint `CASE-A-7343-19` из
`D:\Git\gortpowerlib\footprints\Tantalum Capacitors\CASE-A-7343-19.PcbLib`
(SHA-256 `f261e62ecdd532a39a1f2d6e4bd90f34fcd426ecf969ef8062e788f30bb7bc72`).

Установлено:

- 3D model в PcbLib **есть**;
- модель **embedded** (`MODEL.EMBED=TRUE`), не external;
- `MODEL.NAME=CAP-SMD_L7.3-W4.3-RD_177EC0013`,
  `MODELID={882D3FC6-201B-5CD9-77D2-C039DFE4A326}`,
  `MODEL.CHECKSUM=61717151`;
- body: `KIND=0`, `MECHANICAL7`, `STANDOFFHEIGHT=0.5mil`,
  `OVERALLHEIGHT=77.6654mil`;
- STEP export дал пустой placeholder: 26 entities, один `CARTESIAN_POINT`,
  без faces/shells/solids;
- C4 дополнительно возвращает `LoadFile4 null`.

Классификация: **`ExportFailure`** для всех трёх. Это не `GeometryAbsent`:
модель существует, но экспорт её не перенёс. Никакой фиктивный solid не
создавался.

Representation:

- native part создан из шаблона SOLIDWORKS (Bridge-owned), для C4 — не из
  STEP;
- logical occurrence сохранён: `ComponentId`, `Designator`, side, transform,
  height provenance;
- `occurrenceSupported=true`, `GetBox` не возвращает bbox;
- `bodyCount=0`, `surfaceBodies=0`, `boundingBox=null`,
  `geometryStatus=GeometryAbsent`;
- diagnostics явно разделяют logical occurrence и geometric body;
- `countsAsSolidGeometryValidation=false`.

Повторный экспорт из Altium не выполнялся: polling loop библиотечного API
не запущен, а задача запрещает запускать второй Altium или вмешиваться в
пользовательскую сессию. Следующий контролируемый шаг —
`lib_extract_embedded_models` / re-export из рабочей копии, после чего
Geometryless запись заменяется на реальный Part без изменения ComponentId.

## 4. Package representation contract

Добавлен версионируемый контракт:

- `src/EcadMcadBridge.Core/Packaging/PackageRepresentationManifest.cs`
  - `PackageRepresentationManifest` (schema
    `ecad-mcad-bridge/package-representation`, version `1.0.0`);
  - допустимые `representationKind`: `Part`, `Subassembly`, `Geometryless`;
  - поля `stepSha256`, `nativeArtifactPath`, `nativeArtifactSha256`,
    `bodyCount`, `nestedComponentCount`, `boundingBox`, `geometryStatus`,
    `geometryProvenance`, `calibrationId`, `footprintProvenance`,
    `databaseRecordProvenance`, `heightStatus`, `validationStatus`;
  - `Validate` — структурная проверка, включая запрет bbox/body для
    Geometryless и обязательный bbox для геометрических представлений;
  - `ValidateArtifacts` — fail-closed проверка stale artifacts по SHA-256;
  - `WriteAtomic` — запись во временный файл и атомарная замена;
  - `LoadValidated` — загрузка с отказом при структурной ошибке.
- `tests/EcadMcadBridge.Core.Tests/PackageRepresentationManifestTests.cs` —
  6 тестов: round-trip, запрет bbox у Geometryless, запрет bodyCount у
  Geometryless, duplicate designator, неверный SHA, atomic write + stale
  artifact.

STEP SHA и native artifact SHA хранятся отдельно; SHA native-файла никогда
не подменяет SHA исходного STEP.

Evidence manifest:
`.agent/calibrations/BRIDGE-000118/package-representation-manifest.json`.
Проверен Core-валидатором: `components=130`, structural `True`,
artifacts `True`; `Part=122`, `Subassembly=5`, `Geometryless=3`.

## 5. DbLib provenance C1/C2

Evidence: `.agent/calibrations/BRIDGE-000118/dblib-resolution.json`.

Для `CAP 1210_3225 - 2.5MM` в `gortpower.sqlite` найдено **две** записи:

| id | MPN | Производитель | Отличие |
|---:|---|---|---|
| 13 | `GRM32ER71H106KA12L` | muRata | 50 V |
| 61 | `FS32X106K101EGG` | PSA | 100 V |

PCB-компоненты C1/C2 имеют `Comment="=VALUE"`; в snapshot нет ни MPN, ни
value, ни другого стабильного ключа. Обе записи используют тот же footprint,
поэтому выбрать одну без эвристики нельзя.

Решение:

- `databaseRecordKey=null`;
- `databaseRecordProvenance=Incomplete` только для C1/C2;
- `footprintProvenance=Complete` (PcbLib path + SHA-256
  `5a975bb8…c32a5`);
- `stepProvenance=Complete` (SHA исходного STEP);
- `heuristicUsed=false`;
- геометрическая сборка не блокируется, так как footprint и calibration
  identity подтверждены.

Остальные 5 компонентов DbLib (`L1`, `Q1`–`Q4`) имеют точный record key.
Итого: footprint provenance — 3/3, database record — 5 complete,
2 incomplete, 123 not applicable.

## 6. Runtime validation

Все тесты выполнялись только на Bridge-owned документах. Полный sync платы
не запускался.

Для пяти STEP assemblies:

- импорт STEP → native `SLDASM`;
- открытие подсборки перед `AddComponent4`;
- добавление верхнеуровневого occurrence, transform (10, 20, 0);
- Save → Close только Bridge-owned документа → Reopen;
- top-level `GetID` найден, residual transform = 0 мм;
- bbox совпадает с исходным assembly;
- вложенные компоненты (11/3/3/2/2) не зарегистрированы как дополнительные
  Altium components.

Для C3/C4/C5:

- пустые native parts сохранены и переоткрыты (0 solid, 0 surface);
- logical occurrences добавлены в Bridge-owned `SLDASM`, `GetID` 27/28/29
  восстановлены после Reopen;
- bbox отсутствует, геометрия не приписывается;
- C4 отдельно зафиксирован как `LoadFile4 null`, а не «успешно
  импортированный пустой STEP».

## 7. Совместимость с существующим Bridge

Evidence: `.agent/calibrations/BRIDGE-000118/compatibility-results.json`.

- **BRIDGE-000106 cache architecture** — package/asset resolution не изменён.
- **BRIDGE-000107 AddComponents3** — production-путь не тронут.
- **BRIDGE-000108 IdentityOnly** — ComponentId/Designator остаются
  логической identity; nested identity не подменяет occurrence identity.
- **BRIDGE-000109 GetID/GetComponentByID** — top-level `GetID` восстанавливается
  после Reopen для Subassembly и Geometryless.
- **BRIDGE-000115 schema 2.0** — 18 Bottom-eligible записей не изменены,
  global Bottom placement выключен.
- **BRIDGE-000116 height inventory** — все 130 height status сохранены.

Part workflow: 122 компонента остаются `Part`; ни один не переведён в другой
тип. Geometryless не участвует в solid-geometry validation.

## 8. Запреты и безопасность

- Полный импорт 130 occurrences: **не выполнялся**.
- Global Bottom placement: **disabled**.
- D-024 acceptance state: **не изменён**.
- Исходная PCB SHA:
  `0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`
  — совпадает с исходным.
- Пользовательские сборки не изменялись.
- Процессы Altium/SOLIDWORKS не завершались; второй Altium не запускался.
- Закрыты только Bridge-owned временные документы (`empty-C3/C4/C5.SLDPRT`).
- STEP/SLDPRT/SLDASM/DLL binaries в Git не добавлены.
- fail-closed validation не ослаблена.
- Undocumented API/reflection в Bridge-коде не использованы.

## 9. Проверки

- `dotnet build EcadMcadBridge.sln -c Release`: **0 warnings / 0 errors**.
- `dotnet test EcadMcadBridge.sln -c Release --no-build`:
  - Core **279/279** (включая 6 новых тестов контракта),
  - Altium **321/321**,
  - SOLIDWORKS **439/439**,
  - всего **1039/1039**.

## 10. Ограничения и следующий шаг

1. C3/C4/C5 остаются `Geometryless` до извлечения embedded model или
   повторного экспорта из Altium. Это разрешено acceptance criteria и
   зафиксировано как `ExportFailure`.
2. Native artifacts этого прогона находятся в Bridge-owned временном
   каталоге; manifest проверяет их SHA. Перенос в постоянный кэш — часть
   production-интеграции representation contract.
3. Для production native subassembly нужно явно открывать подсборку перед
   `AddComponent4`; это зафиксировано в runtime evidence.
4. C1/C2 database record key остаётся `null`; footprint и STEP provenance
   подтверждены.
5. Возврат к BRIDGE-000116 (controlled assembly 130 компонентов) возможен
   после решения по C3/C4/C5 и переноса representation contract в
   production-путь.

## 11. Изменённые файлы

- `src/EcadMcadBridge.Core/Packaging/PackageRepresentationManifest.cs` — новый контракт.
- `tests/EcadMcadBridge.Core.Tests/PackageRepresentationManifestTests.cs` — новые тесты.
- `.agent/calibrations/BRIDGE-000118/representation-comparison.json`
- `.agent/calibrations/BRIDGE-000118/assembly-runtime-results.json`
- `.agent/calibrations/BRIDGE-000118/geometryless-results.json`
- `.agent/calibrations/BRIDGE-000118/dblib-resolution.json`
- `.agent/calibrations/BRIDGE-000118/package-representation-manifest.json`
- `.agent/calibrations/BRIDGE-000118/compatibility-results.json`
- `.agent/reports/BRIDGE-000118-report.md`

## 12. Commit SHA and PR

- Implementation/report commit: `d239531`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/81 (base `source`).
- Ветка стоит поверх BRIDGE-000117 (#80) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 13. История

1. Сравнил native SLDASM и flattened Part на пяти STEP assemblies.
2. Установил, что native subassembly работает и сохраняет identity после
   Reopen; выбрал его.
3. Разобрал C3/C4/C5: embedded model есть, STEP пустой → `ExportFailure`.
4. Реализовал versioned representation manifest + validator + atomic write.
5. Создал Geometryless occurrences и подтвердил Save/Reopen/GetID.
6. Закрыл DbLib footprint provenance, оставил C1/C2 record key `null`.
7. Проверил совместимость, build и 1039 тестов.
