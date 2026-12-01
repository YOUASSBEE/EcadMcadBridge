---
id: BRIDGE-000093
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-01T15:00:00+03:00
updated: 2026-12-01T15:10:00+03:00
base: source
branch: agent/BRIDGE-000093-native-body-normalization
commit: 3a0b39aa87ff758b884836a054410b736601a9f9
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/56
related: [BRIDGE-000091, BRIDGE-000092]
---

# BRIDGE-000093 — Normalize Native STEP bodies to Generic/Embedded

## 1. Итог

**Passed = false.** Экспорт исправлен: текущий полный Top-only пакет пересобран, все
371 тело `generic/embedded`, `IsFullInventory=true`, preview `canApply=true`. Реальный Apply
импортировал 105 native SLDPRT (Save/Reopen каждого Part подтверждён), но при переходе к
вставке 371 компонента SOLIDWORKS воспроизводимо завершился с
`COMException 0x800706BA` (RPC server unavailable) после ~67 открытых Bridge-документов.
Сборка и side-car не изменились; Save/Reopen сборки и повторный `NoOp` не выполнены.

## 2. Изменённые файлы

- `src/EcadMcadBridge.Altium/Adapter/AltiumComponentModelReader.cs` — реальное
  преобразование native-модели в Generic через `IPCB_Model.I_ReplicateToGeneric`, проверка
  `Generic`/`Embed`/размера, экспорт STEP из преобразованной копии.
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeSyncApplyService.cs` — импорт отсутствующих
  native SLDPRT из STEP до assembly sync, использование current preview decisions при
  отсутствии их в сохранённом JSON, диагностическое сообщение об ошибке apply.
- `src/EcadMcadBridge.SolidWorks/Assemblies/StepGeometryPipeline.cs` — поддержка
  `AUTOMOTIVE_DESIGN_CC2` и raw-byte fingerprint источника.
- `tests/EcadMcadBridge.SolidWorks.Tests/StepGeometryPipelineTests.cs` — тесты AP214 CC2 и
  raw-byte fingerprint с BOM/CRLF.
- `.agent/DECISIONS.md` — D-032, D-033.
- `.agent/ARCHITECTURE.md` — нормализация native bodies и экспорт.
- `.agent/SDK_API_LEDGER.md` — C-122.
- `.agent/reports/BRIDGE-000093-report.md` — этот отчёт.

## 3. Принятые решения и обоснование

1. **Native не переименовывается в Generic.** Для procedural-моделей вызывается
   `I_ReplicateToGeneric`; успех требует `Generic`, `Embed=true` и `GetDataSize()>0`.
   Только после этого экспортируется STEP и body entry получает `generic/embedded`.
2. **Исходная PCB не изменяется.** Преобразование выполняется на копии модели; identity,
   ordinal, origin/state/rotation и проекция берутся из исходного тела.
3. **D-024 не расширяется.** Native/External placement остаётся вне scope; normalization
   приводит тела к уже разрешённому Generic/Embedded pipeline.
4. **Apply импортирует Part до assembly sync.** Используется существующий проверенный
   `SolidWorksImportService`; native part создаётся только при успешном Save/Reopen и полном
   body mapping. Существующие part не перезаписываются.
5. **Сохранённый preview не является источником decisions.** Если JSON не содержит
   `IncrementalDecisions`, apply использует decisions уже пересчитанного и сверенного current
   preview; stale/full-inventory проверки не ослаблены.
6. **STEP-парсер принимает AP214 CC2.** Fingerprint источника считается по raw bytes, а не по
   тексту после декодирования/нормализации.

## 4. Проверки пакета

Пакет:

- `packageId=1ef17806-a69c-48cc-9140-ada6cc556c2d`
- `createdAtUtc=2026-12-01T10:39:08.242357Z`
- snapshot fingerprint `6b94df3c36a64d9e697583161086a2f6e7e8f4f269381bcb3ba116b5e32434d6`
  (совпадает с пакетом BRIDGE-000091 `d1d0be68…`)
- components=368, Top=368, Bottom=0
- bodies=371, model components=368, unique STEP assets=105
- все 371 body entries: `generic/embedded`, `sdk-export`, `step-ap214`,
  `placed-body-effective`
- `genericConversions=8`, `genericConversionFailures=0`, `exportFailures=0`
- `R48` — 3 тела, `J13` — 2 тела; оба компонента остались едиными multi-body entries
- snapshot components old/new: 368/368, IDs совпадают, изменённых snapshot entries — 0
- metadata (ordinal, projection, standoff/overall, sdkOrigin X/Y, model rotation) — 0 изменений
- 67 body asset paths изменились из-за нового экспорта/STEP header; сравнение структурной
  геометрии дало `geometryMismatches=0` (body count и bounding box в допуске 0.5 мм)
- missing/empty asset files — 0

Preview полного пакета:

- `previewId=4f1d37f8-b562-197d-24fb-cde7386efb6d`
- `canApply=true`, `inventoryVerified=true`, blockers отсутствуют
- `summary.add=371`, `conflict=0`, `noOpCount=0`
- 371 уникальный occurrence, дубликатов нет

## 5. Runtime

Выполнено в реальном SOLIDWORKS 2026 SP3.2, interop 34.3.2, на копии `a-r3-control.PcbDoc`
(исходный `.PcbDoc` не изменялся).

1. Altium-экспорт копии: `MODEL_EXPORT_SUMMARY components=368 bodies=371 withModel=371
   stepAssets=371 exportFailures=0 genericConversions=8 genericConversionFailures=0`;
   `PACKAGE_EXPORT_OK` для `1ef17806-a69c-48cc-9140-ada6cc556c2d`.
2. Preview полного пакета: `canApply=true`, `inventoryVerified=true`, `add=371`,
   `conflict=0`, 371 уникальный occurrence.
3. Apply:
   - preflight — passed;
   - geometry preparation — completed;
   - `part-import` — **105/105 native SLDPRT импортированы**, каждый Part прошёл
     Save/Reopen и mapping; `part-import-completed`;
   - далее `SolidWorksAssemblySyncService.Sync` начал preload native parts и SOLIDWORKS
     завершился с `COMException 0x800706BA` («RPC server unavailable»);
   - tracker зафиксировал 67 известных Bridge-owned документов; cleanup стал `Unavailable`;
   - сборка `BRIDGE-000092-owned.SLDASM` осталась размером 48601 байт с прежним
     `LastWriteTime`; side-car сохранил `confirmedSyncId=49cc4b18-…`, `entities=0`,
     `appliedPreviewId=null`.
4. Повторный запуск после перезапуска SOLIDWORKS воспроизвёл тот же отказ на том же этапе
   (67 документов, `0x800706BA`). Это не случайный единичный сбой.

Ограничение Apply: существующий sync preload-ит все 105 native parts одновременно. Для
371-компонентной сборки это упирается в предел/нестабильность SOLIDWORKS. Минимальное
направление исправления — пакетная загрузка Part с сохранением/reopen сборки между партиями
или иной механизм, не удерживающий все Part открытыми; это отдельное изменение sync, не
относящееся к normalization экспорта. Ослаблять проверки или подменять результат нельзя.

Итог: `Passed=false`; подтверждены export/preview и Part import, но не подтверждены
Assembly insertion, Save/Reopen сборки и повторный `NoOp`.

## 6. Проверки build/test

- `dotnet build -c Release` — OK, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build` — OK, 916 passed, 0 failed
  (Core 241, Altium 297, SOLIDWORKS 378).
- Новые тесты: `AutomotiveDesignCc2_IsParsed`,
  `Prepare_SourceWithBomAndCrlf_UsesRawFileFingerprint`.

## 7. Риски и инцидент

- В ходе запуска второго экземпляра Altium для runtime-проверки первоначальный процесс
  Altium оператора был непреднамеренно завершён. Исходный `.PcbDoc` не изменялся; вся работа
  велась с копией `a-r3-control.PcbDoc` в `%TEMP%\bridge-093-runtime`. Это отклонение от
  требования «не закрывать пользовательские процессы»; оно зафиксировано явно.
- После проверки установленная копия Altium extension и `ui-settings.json` восстановлены из
  backup; тестовый экземпляр Altium закрыт, SOLIDWORKS перезапущен без тестовых документов.
- Полный Apply упирается в предел/нестабильность SOLIDWORKS при preload 105 native parts;
  это не подтверждённый успешный импорт и требует отдельного batching-изменения sync.

## 8. Commit SHA и PR

- Implementation commit: `3a0b39a` (`BRIDGE-000093: normalize native STEP bodies and import parts`).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/56 (base `source`, без merge).
- Финальный commit отчёта — см. историю PR.
