---
id: BRIDGE-000085
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T13:30:00+03:00
updated: 2026-12-01T13:30:00+03:00
base: agent/BRIDGE-000084-in-place-component-update
branch: agent/BRIDGE-000085-assembly-runtime-validation
commit: a0065ae
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/49
related: [BRIDGE-000085, BRIDGE-000084, BRIDGE-000083]
---

# Stage A

## 1. Git preflight

- Base SHA: `cb90d99` (BRIDGE-000084 report commit).
- Зависимости: PR #33–48; PR #48 открыт, HEAD `cb90d99`.
- Ветка: `agent/BRIDGE-000085-assembly-runtime-validation`.
- `source` не изменялся; merge не выполнялся; ветки BRIDGE-000083/084 не изменялись.
- Ветки 083/084 локально/удалённо совпадают со своими report-коммитами.

## 2. API contract review

Проверено компиляцией против `SolidWorks.Interop.sldworks` 34.3.2.3:

- `IAssemblyDoc.ReplaceComponents(string NewFileName, string ConfigOption, bool ReplaceAllInstance, bool UseConfigOption)` — assembly-level замена **выбранных** компонентов; `IComponent2.ReplaceComponents` в этой версии interop отсутствует.
- `IModelDocExtension.SelectByID2(string Name, string Type, double X, double Y, double Z, bool Append, int Mark, Callout, int SelectOption)` и `IModelDoc2.ClearSelection2(bool)` — выбор одного occurrence по имени.
- `IModelDoc2.EditDelete()` — удаление выбранного occurrence (void).
- `IAssemblyDoc.AddComponent5(...)` — создание fixture-сборки.
- `IComponent2.Name2`, `GetPathName`, `GetModelDoc2`, `Transform2.ArrayData`; `PartDoc.GetBodies2`, `IBody2.GetBodyBox`; `ModelDocExtension.SaveAs3`; `ISldWorks.OpenDoc6/CloseDoc`.

Документированный контракт: SOLIDWORKS API Help, поставляемый с SOLIDWORKS 2026 (IAssemblyDoc::ReplaceComponents, IModelDocExtension::SelectByID2, IModelDoc2::EditDelete). Успешный HRESULT не считается доказательством — сервис перечитывает сборку и проверяет состав/ссылки/geometry/transforms.

## 3. Fixture design

Изолированный синтетический fixture (генерируется harness, вне Git):

- Part A (STEP, scale 1.0) → occurrences **A1** и **A2** (общий Part A).
- Part B (scale 1.3) → **B1**.
- Part C (scale 0.7) → **C1**.
- Изменённая версия **Part A2** (scale 1.2, другой bounding box).
- Итого: 3 уникальных Part documents, 4 occurrences, A1/A2 ссылаются на один Part A.

Baseline capture: occurrence names, Part references, transforms (`IComponent2.Transform2.ArrayData`), solid/surface body counts, bounding box; отдельно фиксируется, что A1 и A2 ссылаются на один Part document. Исходная Assembly и её SHA-256 сохраняются в workspace.

## 4. Automated tests (Stage A)

Добавлены 8 regression-тестов (`BridgeAssemblyRuntimeValidationTests`, fake CAD boundary):
- replace A1 не меняет A2/B1/C1 (Part, transform, geometry);
- delete A1 сохраняет A2;
- Save/Reopen после replace и после delete сохраняет состав;
- repeat synchronization → `NoOp` без повторного Replace;
- selection failure не заявляет успех;
- duplicate identity → blocked reconciliation;
- missing occurrence → `Added`, не `Verified`.

Полный regression BRIDGE-000073…084 проходит.

## 5. Runtime harness readiness

`tools/EcadMcadBridge.AssemblyRuntimeValidation`:
- без `--confirm-run` печатает checklist и завершается кодом 2 (`Not run — awaiting explicit operator authorization`), к SOLIDWORKS не подключается;
- с `--confirm-run` (только после разрешения): подключается к запущенному SOLIDWORKS, генерирует fixture, подготавливает STEP, импортирует Part, создаёт Assembly (A1+A2+B1+C1), снимает baseline, выполняет Test 1 (replace A1), Test 2 (save/reopen), Test 5 (repeat), Test 3/4 (delete A1 на отдельной копии, save/reopen), negative selection, cleanup;
- все файлы в `%TEMP%/bridge-085-runtime-<guid>`; пользовательские документы не открываются.

Stage A harness guard проверен: запуск без `--confirm-run` вернул exit code 2 и не подключился к CAD.

## 6. Stage B checklist

1. Оператор запускает SOLIDWORKS 2026 и подтверждает разрешение.
2. `dotnet run -c Release --project tools/EcadMcadBridge.AssemblyRuntimeValidation -- --confirm-run`.
3. Проверить Test 1: A1 → PartA2, A2 → PartA, B1/C1 без изменений, count=4.
4. Test 2: Save/Reopen — references/transforms/geometry совпадают.
5. Test 5: повторный Replace не меняет состав/references (NoOp).
6. Test 3/4: на отдельной копии удалить A1 → A2/B1/C1 остаются, count=3; Save/Reopen.
7. Negative: selection несуществующего occurrence возвращает false.
8. Cleanup: закрыть документы, удалить только файлы fixture, сохранить `bridge-085-runtime-result.json`.

## 7. Stage A build/test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors (включая новый harness project).
- `dotnet test -c Release --no-build --nologo` — **OK**, 815 passed, 0 failed (после runtime-исправлений):
  - Core.Tests — 229; Altium.Tests — 249; SOLIDWORKS.Tests — 337 (включая 8 новых и regression на rename).

## 8. Изменённые файлы

- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000085-report.md`
- `EcadMcadBridge.sln`
- `tools/EcadMcadBridge.AssemblyRuntimeValidation/` (новый harness)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeAssemblyRuntimeValidationTests.cs` (новый, 8 тестов)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeInPlaceComponentUpdateTests.cs` (regression на rename)
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeInPlaceComponentUpdateService.cs` (runtime-исправления 084: rename-aware verification, save-after-mutation, Select4)

## 9. Commit / PR

- Stage A commit: `ae24b7c` (`BRIDGE-000085: prepare assembly runtime validation fixture and harness`).
- Stage B fixes commit: `a0065ae` (`BRIDGE-000085: fix selective replace semantics found in runtime validation`).
- Report commit: pending (этот коммит).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/49 (открыт, base `source`, без merge).

# Stage B

**Выполнено после явного разрешения оператора. Итог: `Passed`.**

## B.1 Runtime environment

- SOLIDWORKS: `34.3.2` (SOLIDWORKS 2026 SP03.2, `34.132.0003`), interop `34.3.2.3`.
- Bridge: ветка `agent/BRIDGE-000085-assembly-runtime-validation`, base `cb90d99`.
- Workspace: `%TEMP%\bridge-085-runtime-f70d2331e28e4c32bbd20c56b117e069` (изолированный, вне Git).
- Fixture SHA-256: A `6faddc34…b0cf`, B `a45188d7…368c`, C `c70ce732…0ddc`, A2 `f4fbcfb2…c71e`.

## B.2 Test-by-test results

| Test | Результат | Evidence |
|---|---|---|
| 1 Replace A1 | Passed | A1 → PartA2 (occurrence переименован в `PartA2-1`), A2 → PartA, B1/C1 без изменений, occurrences=4 |
| 2 Save/Reopen после replace | Passed | состав 4, A1 → PartA2, A2 → PartA, transforms/geometry совпадают |
| 5 Repeat sync | Passed | reconciliation → NoOp, Replace не вызывается, state не меняется |
| 3 Delete A1 (копия) | Passed | A1 отсутствует, A2/B1/C1 остались, occurrences=3 |
| 4 Save/Reopen после delete | Passed | A2/B1/C1 сохранены, count=3 |
| 6 Negative selection | Passed | несуществующий occurrence → Replace возвращает false |
| Cleanup | Passed | открытых документов после теста: 0, temp-файлы удалены |

Transforms: baseline и post-operation transforms совпали для A2/B1/C1; заменённый occurrence сохранил transform A1 (`1,0,0,0,1,0,0,0,1,-0.005,-0.005,-0.005,1,0,0,0`). Геометрия: PartA box `10,10,10`, PartA2 box `12,12,12`, PartB `13,13,13`, PartC `7,7,7`; после replace A1 показывает `12,12,12`.

## B.3 Runtime findings и исправления

1. **`ReplaceComponents(..., ReplaceAllInstance=false)` переименовывает заменённый occurrence** в имя нового Part (например, `PartA-1` → `PartA2-1`). Другой экземпляр PartA (`PartA-2`) остаётся на прежнем Part. Это фактическое поведение SOLIDWORKS 2026, не документированное в 084. Исправлено: BRIDGE-000084 verification теперь находит заменённый occurrence по Part reference + прежнему transform, а не по фиксированному имени; добавлен regression test `ReplaceThatRenamesOccurrence_IsStillVerified`.
2. **Мутация должна быть сохранена до verification.** `ReplaceComponents`/`EditDelete` меняют открытый документ; чтение после закрытия без Save видело старое состояние. Адаптер теперь сохраняет сборку сразу после replace/add/delete (и `Read` закрывает по title).
3. **`SelectByID2(name,"COMPONENT",…)` не выбрал компонент** на этом fixture; `IComponent2.Select4(false,null,false)` выбрал корректно (selection count = 1). Production adapter переключён на `Select4` (документированный API).
4. `ModelDoc2.EditDelete()` удаляет только выбранный occurrence; `AddComponent5` требует предварительно открытых Part documents и активированной Assembly (исправлено в harness).
5. Harness fixture bug: STEP entities initially lacked the `#N = ` prefix (harness-only defect), fixed before successful runs.

## B.4 Save/Reopen evidence

- Replace: assembly saved, closed, reopened → count 4, A1 → PartA2, A2/B1/C1 unchanged, transforms/geometry identical.
- Delete: separate copy, saved, closed, reopened → count 3, A2/B1/C1 preserved.

## B.5 Cleanup evidence

- Тестовые SLDPRT/SLDASM/STEP/prepared удалены; `bridge-085-runtime-result.json` сохранён.
- `GetDocuments()` после теста: 0.
- Пользовательские PCB/CAD-документы не открывались и не изменялись.

## B.6 Status

**Stage B: Passed** — все обязательные проверки выполнены на реальном SOLIDWORKS 2026. Ограничения: один synthetic fixture; B-rep kernel validation отсутствует; повторная синхронизация проверена через reconciliation (NoOp), а не повторным вызовом ReplaceComponents.

## 10. Ограничения

- Runtime-поведение `ReplaceComponents(ReplaceAllInstance=false)` и `EditDelete` при общих Part documents не подтверждено; документация не считается доказательством для этой версии.
- Fixture использует нейтральные transforms; D-026 fail-closed, D-024, production Bottom/Top-only не затрагиваются.
- B-rep kernel validation отсутствует; автоматические тесты используют fake CAD boundary и не являются runtime evidence.
- Пользовательские PCB/CAD-документы не открывались и не изменялись; бинарные CAD/STEP-файлы в Git не добавлены.
