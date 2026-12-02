---
id: BRIDGE-000111
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-03T01:50:00+03:00
updated: 2026-12-03T01:50:00+03:00
base: source
branch: agent/BRIDGE-000111-two-sided-export
commit: 8ce3a5a
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/74
related: [BRIDGE-000110, BRIDGE-000105]
---

# BRIDGE-000111 — two-sided exchange-package export

## 1. Итог

Экспорт пакета больше не ограничен Top: на рабочей копии `Dev_board.working.PcbDoc`
пакет собран по всем 130 компонентам — 112 Top и 18 Bottom.

Что сделано:

- Top-only фильтр, reader и verifier заменены двухсторонними:
  `TwoSidedSelectionFilter`, `AltiumTwoSidedSelectionReader`,
  `TwoSidedPackageVerifier`.
- Фильтр принимает обе стороны, сохраняет ownership/readable-body/projection
  проверки и больше не отбрасывает компонент только из-за отсутствия модели:
  такой компонент остаётся в inventory с явной записью `NotAcquired`.
- Verifier проверяет точный набор ComponentId, сторону каждого компонента,
  отсутствие дублей, соответствие каталога моделей, допустимые Top/Bottom
  проекции тел, наличие asset в manifest для acquired-тел и допустимость
  `NotAcquired` без asset.
- `SW-PLC-006`, `SW-PLC-007`, D-024, калибровка Bottom и SOLIDWORKS placement
  не изменялись. Bottom по-прежнему блокируется.
- Добавлен тест на Bottom component side (`SW-PLC-006`); существующий тест
  Bottom body projection (`SW-PLC-007`) продолжает проходить.

Что не сделано намеренно:

- Production Bottom placement, Native/External placement, reverse sync и
  Add-in host не затрагивались.
- Версии `0.4.0` в константах snapshot/Add-in не поднимались: это
  существующее расхождение с assembly/file version `0.4.1`, не относящееся
  к scope.

## 2. Изменённые файлы

- `src/EcadMcadBridge.Altium/Adapter/AltiumTopOnlySelectionReader.cs`
  → `src/EcadMcadBridge.Altium/Adapter/AltiumTwoSidedSelectionReader.cs`
  (rename + двухсторонняя проверка проекций).
- `src/EcadMcadBridge.Altium/Application/TopOnlySelection.cs`
  → `src/EcadMcadBridge.Altium/Application/TwoSidedSelection.cs`
  (rename + новый фильтр/verifier).
- `src/EcadMcadBridge.Altium/Application/ExportBoardSnapshotHandler.cs`
  (вызовы двухсторонних типов, сообщение read-back).
- `src/EcadMcadBridge.Altium/Application/ExportRequestCoordinator.cs`
  (тип результата selection).
- `src/EcadMcadBridge.Altium/Application/ExportRequestPipeline.cs`
  (wiring и сообщения двухстороннего фильтра).
- `tests/EcadMcadBridge.Altium.Tests/TopOnlyWorkflowTests.cs`
  → `tests/EcadMcadBridge.Altium.Tests/TwoSidedWorkflowTests.cs`
  (rename + сценарии Top/Bottom, no-model, unknown projection, verifier).
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksPlacementTests.cs`
  (тест `BottomComponentSideIsNotPlaced`, `SW-PLC-006`).

## 3. Принятые решения и обоснование

1. **Обе стороны в одном пакете.** Side и body projection сохраняются как
   есть; фильтр не нормализует Bottom в Top и не переставляет тела.
2. **No-model компоненты не теряются.** `ModelAvailable` больше не является
   условием экспорта. Компонент попадает в snapshot; reader/model builder
   добавляет тело с `AssetAcquisition = NotAcquired`, если геометрия
   недоступна. Verifier разрешает такое тело без asset, но требует
   `NotAcquired`; acquired-тело без asset отклоняется.
3. **Дубли и потеря mapping.** Verifier сравнивает отсортированные наборы
   ComponentId и модельного каталога, проверяет уникальность body ordinal и
   наличие каждого asset в manifest. Дублирование и подмена стороны
   отклоняются.
4. **Bottom остаётся fail-closed.** `SolidWorksPlacementRequestBuilder`
   не менялся: `SW-PLC-006` отсекает компонент не на Top, `SW-PLC-007` —
   тело не с Top projection. Добавлен только тест, фиксирующий `SW-PLC-006`.
5. **T2/L2.** В BRIDGE-000110 предполагалось отсутствие STEP у `T2`
   (`PA0173NL`) и `L2` (`SMD3x3(1212)`). В реальном пакете оба компонента
   имеют по одному встроенному телу, которое SDK экспортировал в STEP
   (`representation=generic`, `assetAcquisition=sdk-export`). Это не
   синтетическая геометрия: экспортировано то, что есть в `.PcbDoc`.
   Скрывать её как missing было бы неверно. Подробности — в разделе 4.

## 4. Неподтверждённые вопросы и риски

1. **T2/L2 не являются missing в runtime.** Пакет содержит для них
   настоящие STEP-ассеты (1 тело у каждого). Все 130 тел имеют
   `representation=generic` и `assetAcquisition=sdk-export`, то есть
   отсутствие библиотечной STEP-модели не означает отсутствие встроенного
   3D-тела. Если оператор ожидает именно `NotAcquired` для T2/L2,
   потребуется отдельное правило, которое отличит «нет библиотечной модели»
   от «нет тела»; сейчас такого признака в пакете нет, а отбрасывать
   реальную геометрию нельзя.
2. **Побайтовая стабильность STEP не достигнута.** Два экспорта одной и той
   же платы дают одинаковый нормализованный snapshot (хеш
   `6a3adc5cfcdf6080da24f6ec2a8159a9685ae291ae3324585ad61264a6d82333`)
   и одинаковый component/body mapping, но SHA самих STEP-файлов отличается:
   Open CASCADE пишет в `FILE_NAME` время экспорта. Это относится и к
   board STEP (размер 21388/21390). Стабильность контента и fingerprint
   snapshot подтверждена; побайтовая стабильность STEP-заголовка — нет.
3. **UI после импорта показывает block, не export error.** Пакет собран
   (`outcome=Completed`), но панель после нажатия кнопки пытается выполнить
   SOLIDWORKS import в сохранённую сборку
   `%TEMP%\bridge-105-runtime\assembly7\BRIDGE-000105-owned.SLDASM`
   (путь из `ui-settings.json`). Эта сборка имеет неподтверждённую
   ownership-запись `ddb2f35a...-18`, поэтому импорт безопасно остановлен
   до любого изменения SOLIDWORKS. Это состояние относится к BRIDGE-000105,
   а не к двухстороннему экспорту; пакет при этом полный.
4. **Версия в snapshot — `0.4.0`.** Установленный Add-in/CLI — `0.4.1`,
   но константы `ToolVersion`/`AddInVersion` в коде остались `0.4.0`.
   Расхождение существовало до задачи; на содержимое пакета не влияет.
5. **Bottom runtime placement не проверялся в SOLIDWORKS.** Он остаётся
   заблокированным по коду и тестам; полноценный runtime Bottom placement
   вне scope (D-024, SW-PLC-006/007).

## 5. Проверки

Среда:

- Altium Designer 26.12.2.9, Add-in/CLI deployment 0.4.1.
- SOLIDWORKS 2026 SP3.2 / interop 34.3.2.3, процесс запущен.
- .NET SDK 10, Release.

Сборка и тесты:

```text
dotnet build EcadMcadBridge.sln -c Release
  Предупреждений: 0
  Ошибок: 0

dotnet test EcadMcadBridge.sln -c Release --no-build
  Altium:    321 passed, 0 failed
  SOLIDWORKS: 436 passed, 0 failed
  Core:      241 passed, 0 failed
```

Runtime export:

- Рабочая копия:
  `C:\Users\Anton\AppData\Local\Temp\bridge-110-runtime\Dev_board.working.PcbDoc`
- Исходник:
  `D:\Git\Projects\mdm15-1v05m_electric\Dev_board.PcbDoc`
- SHA-256 исходника и рабочей копии до/после:
  `0B3D67B6144AA7D766C850DAA797287319CA17AAB8345BE4557BD0D8807D167F`
  (не изменился; рабочая копия байт-в-байт равна исходнику).
- Пакет:
  `%LOCALAPPDATA%\EcadMcadBridge\Packages\ce9bf18d-c9ad-46a8-9a22-2f024623fdf6`
- `PACKAGE_EXPORT_OK`: `components=130`, `bodies=130`, `withModel=130`,
  `missingModel=0`, `emptyModel=0`, `stepAssets=130`, `exportFailures=0`,
  `bodiesWithoutAsset=0`; `EXPORT_REQUEST_END outcome=Completed`.

Содержимое пакета:

- Компоненты: **130**; Top **112**, Bottom **18**; footprint **27**.
- Уникальных ComponentId: **130**; дублей: **0**.
- Модельный каталог: **130** записей, **130** тел.
- Mapping: Top-тел **112** с `bodyProjection=top`; Bottom-тел **18**
  с `bodyProjection=bottom`; расхождений стороны и проекции **0**.
- 3D-ассеты: **30** уникальных файлов + **1** board STEP; все **30**
  referenced-ассетов присутствуют в manifest; null/missing asset **0**.
- Bottom designators: `C34,C35,C36,C37,D9,R43,R44,R45,R46,R47,R48,R49,
  R50,R51,R52,R53,U11,U12`.
- T2: `PA0173NL`, Top, 90°, 1 тело, `generic` / `sdk-export`.
- L2: `SMD3x3(1212)`, Top, 0°, 1 тело, `generic` / `sdk-export`.
- NotAcquired-тел: **0** (все тела получили asset).

Повторяемость:

- Для сравнения взят предыдущий пакет
  `b66dfafc-6ba6-4fa1-813e-ce0093b3d0e8` (тот же документ, тот же код).
- Snapshot после удаления `source.exportedAtUtc`/`source.toolVersion`
  совпадает полностью; SHA нормализованного JSON:
  `6a3adc5cfcdf6080da24f6ec2a8159a9685ae291ae3324585ad61264a6d82333`
  в обоих экспортах.
- Component/body metadata совпадает; отличаются только SHA STEP-файлов
  из-за временной метки Open CASCADE в заголовке.

SOLIDWORKS gate:

- `dotnet test ... SolidWorks.Tests` — 436/436, включая
  `BottomComponentSideIsNotPlaced` (`SW-PLC-006`) и
  `UnsupportedProjectionAndNativeAreNotPlaced` (`SW-PLC-007`).
- Runtime import в существующую сборку остановлен до изменений из-за
  неподтверждённой ownership-записи (см. риск 3); Bottom-компоненты
  в SOLIDWORKS не размещались.

Развёртывание:

- `Build-BridgeDeployment.ps1 -Configuration Release -Force -Verify`:
  Add-in 0.4.1, CLI 0.4.1, manifest fingerprint проверен.
- Панель до импорта: `Add-in: loaded`, `CLI: available 0.4.1
  (installation manifest)`, `SOLIDWORKS: connected 34.3.2`, `Bridge: ready`.
- Altium перезапущен штатно (`File|Exit`, без второго экземпляра и без
  force-kill), рабочая копия открыта и закрыта без сохранения; Altium
  оставлен запущенным без открытых документов.

## 6. Commit SHA и ссылка на PR

- Implementation commit: `016095d`.
- Report commit: `8ce3a5a`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/74 (base `source`).
- Стек: PR #74 стоит поверх BRIDGE-000110 (#73) и предыдущих незамерженных
  task-веток; это ожидаемая схема стека.

## 7. История изменений

1. Глобальное переименование Top-only типов и файлов в TwoSided.
2. Двухсторонняя логика фильтра/reader/verifier и обновление тестов.
3. Сборка/тесты: 0 warnings, 998 passed.
4. Развёртывание 0.4.1 и первый runtime export (пакет `b66dfafc...`).
5. Повторный runtime export после финальной сборки (пакет
   `ce9bf18d...`), проверка inventory, mapping, assets и повторяемости.
6. Добавлен тест `SW-PLC-006` для Bottom component side; 436 SW-тестов.
