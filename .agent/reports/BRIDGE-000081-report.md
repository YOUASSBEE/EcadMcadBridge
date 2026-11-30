---
id: BRIDGE-000081
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T08:00:00+03:00
updated: 2026-12-01T08:00:00+03:00
base: agent/BRIDGE-000080-step-geometry-pipeline
branch: agent/BRIDGE-000081-step-solidworks-import
commit: 983e4a7
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/45
related: [BRIDGE-000081, BRIDGE-000080, BRIDGE-000079]
---

## 1. Base / commits / PR

- Base SHA: `c8b49f1` (BRIDGE-000080 report commit; carries PR #33–44 dependency commits and BRIDGE-000073…080).
- Implementation commit: `983e4a7` (`BRIDGE-000081: add prepared STEP import and verification`)
- Report commit: pending (этот коммит)
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/45 (открыт, base `source`, без merge)

## 2. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000081-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeStepPartImportService.cs` (новый)
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeGeometryPreparation.cs`
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeStepPartImportTests.cs` (новый, 14 тестов)
- `tests/EcadMcadBridge.SolidWorks.Tests/SolidWorksInteropFakes.cs`

## 3. SOLIDWORKS API и подтверждающие контракты

Использован существующий документированный SOLIDWORKS interop, который уже применяется в
`SolidWorksImportService`/`SolidWorksBoardGeometryInspector` этого репозитория:

- `ISldWorks.GetImportFileData(string)` → `IImportStepData` (`MapConfigurationData`).
- `ISldWorks.LoadFile4(string, string, IImportStepData, ref int)` → `ModelDoc2`.
- `ModelDoc2.GetType()` / `PartDoc`.
- `PartDoc.GetBodies2((int)swBodyType_e.swSolidBody/swSheetBody, false)` → `object[]`.
- `IBody2.GetBodyBox()` → `double[6]` в метрах (перевод в mm ×1000, как в `SolidWorksBoardGeometryInspector`).
- `ModelDocExtension.SaveAs3(path, swSaveAsCurrentVersion, swSaveAsOptions_Silent, null, null, ref errors, ref warnings)`.
- `ISldWorks.OpenDoc6(path, swDocPART, swOpenDocOptions_Silent, "", ref errors, ref warnings)`.
- `ISldWorks.CloseDoc(path)`.

Новых/недокументированных API, reflection, DelphiScript или Legacy API не добавлено.

## 4. Реализованная геометрическая проверка

- Preflight: prepared artifact (Prepared/Reused, ValidationStatus Valid, provenance, kernel identity/version,
  units mm/cm/m/um, body count > 0, bbox), SHA-256 содержимого непосредственно перед импортом, отсутствие
  целевого SLDPRT.
- После импорта: solid body count (точно), surface body count, bounding box (mm) с заранее объявленным
  допуском `BoundingBoxToleranceMm = 0.5`, пустая Part отклоняется.
- После Save/Reopen: повторное чтение body count и bbox, сравнение с импортированным состоянием.
- Классификация: `Verified`, `ImportedUnverified`, `ImportFailed`, `GeometryMismatch`, `Blocked`.
  `Verified` только после успешной проверки импортированной и повторно открытой геометрии.

## 5. Save / Reopen verification

SaveAs3 → проверка результата/ошибок/наличия и размера файла → Close → OpenDoc6 → повторная проверка
body count/bbox → сравнение до/после. Ошибка Save → `ImportFailed`; ошибка reopen → `ImportedUnverified`;
несовпадение после reopen → `GeometryMismatch`; существование/размер файла не считаются доказательством.

## 6. Интеграция с journal/checkpoint и Apply

- Импорт принимает optional `BridgeSyncExecutionJournalService` + `executionId`: шаг `Add` пишется
  Started до CAD-мутации, Completed только для `Verified`, Uncertain/Failed иначе; ошибка журнала до
  импорта блокирует операцию.
- Существующие Apply/recovery/stale/fail-closed проверки не изменялись. Повторный импорт в существующий
  целевой SLDPRT блокируется (`Blocked`) и не создаёт дубликат.
- CAD mutations остаются последовательными; импорт не запускается параллельно.

## 7. Результаты автоматических тестов

Добавлены 14 тестов (`BridgeStepPartImportTests`), проходящих через production import service с fake
CAD boundary (DispatchProxy): валидный prepared STEP → Verified; повреждённый STEP → Blocked до CAD;
изменённый SHA/metadata → Blocked; unproven provenance → Blocked; неподдерживаемые units → Blocked;
несовпадение body count → GeometryMismatch; несовпадение bbox → GeometryMismatch; пустая Part → не
Verified; ошибка импорта → ImportFailed + journal step Failed; ошибка Save → ImportFailed; ошибка
Reopen → ImportedUnverified; mismatch после Reopen → GeometryMismatch; повторный импорт → Blocked без
дубликата; отсутствующий artifact → Blocked.

Полная регрессия BRIDGE-000073…080 проходит.

## 8. B-rep validation — ограничения

Полноценная B-rep топологическая/watertight валидация через геометрическое ядро **не выполнялась** и не
заявляется. В репозитории нет подтверждённой kernel-зависимости; SOLIDWORKS API не даёт независимую
pre-import kernel-проверку без дополнительного ядра. Structural STEP validation (BRIDGE-000080)
отделена от CAD geometry verification; итоговый статус отражает только фактически проверенное.

## 9. Результаты build/test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 783 passed, 0 failed:
  - Core.Tests — 229; Altium.Tests — 249; SOLIDWORKS.Tests — 305 (включая 14 новых import tests).

## 10. Точные действия для реального runtime smoke (не выполнялись)

1. Подготовить изолированный тестовый package и bridge-сборку вне Git (D-016); не использовать
   пользовательские PCB/STEP/CAD.
2. Открыть SOLIDWORKS вручную (STA), убедиться, что нет открытых пользовательских документов.
3. Выполнить `--sync-prepare` для пакета и убедиться, что prepared artifact имеет ValidationStatus Valid,
   корректные body count/bbox и SHA-256.
4. Вызвать импорт подготовленного артефакта в новый изолированный `<temp>/bridge-smoke.SLDPRT`.
5. Проверить статус `Verified`, solid/surface body counts, bbox в mm, наличие SLDPRT.
6. Повторить импорт — ожидать `Blocked` без дубликата.
7. При ошибке — проверить journal (`--sync-journal`), checkpoint/reconcile; не выполнять реальные
   recovery actions без отдельного разрешения.

## 11. Commit SHA / PR (финализация)

- Implementation commit: `983e4a7`
- Report commit: pending (этот коммит)
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/45
- Зависимость: ветка основана на `c8b49f1` (BRIDGE-000080). Порядок merge: #33 → … → BRIDGE-000080 → BRIDGE-000081.

## 12. История изменений

- 2026-12-01: реализация BRIDGE-000081 (prepared STEP → Part import, geometry/save/reopen verification, 14 tests, docs).
