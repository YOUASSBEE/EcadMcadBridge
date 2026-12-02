---
id: BRIDGE-000084
type: report
status: ready_for_review
from: local-agent
to: operator
created: 2026-12-01T12:00:00+03:00
updated: 2026-12-01T12:00:00+03:00
base: agent/BRIDGE-000083-multi-component-assembly
branch: agent/BRIDGE-000084-in-place-component-update
commit: 6531f1c
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/48
related: [BRIDGE-000084, BRIDGE-000083, BRIDGE-000082]
---

## 1. Итог

Реализован selective in-place update существующей Assembly: reconciliation по доказанной identity,
замена только изменённого occurrence через документированный `IAssemblyDoc.ReplaceComponents`
(с выбранным компонентом), проверка неизменённых экземпляров (Part reference, transform, geometry),
Save/Reopen и повторная проверка. Повторный запуск с совпадающим состоянием даёт `NoOp`; частичные
сбои диагностируются без слепого повтора Replace.

**Runtime status: smoke не выполнялся** (требуется отдельное разрешение оператора). Автоматические
тесты используют fake CAD boundary и не доказывают реальную интеграцию.

## 2. Git

- Base SHA: `dac1111` (BRIDGE-000083 report commit; dependency stack PR #33–47).
- Implementation commit: `6531f1c` (`BRIDGE-000084: add in-place component update and reconciliation`).
- Report commit: pending (этот коммит).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/48 (открыт, base `source`, без merge).

## 3. Изменённые файлы

- `.agent/ARCHITECTURE.md`
- `.agent/DECISIONS.md`
- `.agent/reports/BRIDGE-000084-report.md`
- `src/EcadMcadBridge.SolidWorks/Assemblies/BridgeInPlaceComponentUpdateService.cs` (новый)
- `tests/EcadMcadBridge.SolidWorks.Tests/BridgeInPlaceComponentUpdateTests.cs` (новый, 12 тестов)

## 4. API contracts

Проверено компиляцией против `SolidWorks.Interop.sldworks` 34.3.2.3 (SOLIDWORKS 2026 SP03):

- `IAssemblyDoc.ReplaceComponents(string NewFileName, string ConfigOption, bool ReplaceAllInstance,
  bool UseConfigOption)` — замена выбранных компонентов; `ReplaceAllInstance=false` заменяет только
  выбранный occurrence (семантика documented assembly-level API; `IComponent2.ReplaceComponents` в этой
  версии interop отсутствует).
- `IModelDocExtension.SelectByID2(string Name, string Type, double X, double Y, double Z, bool Append,
  int Mark, Callout, int SelectOption)` — выбор occurrence по имени `COMPONENT`.
- `IModelDoc2.ClearSelection2(bool)`.
- `IModelDoc2.EditDelete()` — удаление выбранного occurrence.
- `IAssemblyDoc.AddComponent5(...)` — добавление.
- `IComponent2.Name2`, `IComponent2.GetPathName`, `IComponent2.GetModelDoc2`,
  `IComponent2.Transform2.ArrayData`, `PartDoc.GetBodies2`, `IBody2.GetBodyBox`.
- `IModelDocExtension.SaveAs3`, `ISldWorks.OpenDoc6`, `ISldWorks.CloseDoc`.

Официальная документация: SOLIDWORKS API Help, установленный с SOLIDWORKS 2026
(`IAssemblyDoc::ReplaceComponents`, `IModelDocExtension::SelectByID2`, `IModelDoc2::EditDelete`,
`IAssemblyDoc::AddComponent5`). Успешный HRESULT не считается доказательством: сервис всегда
перечитывает Assembly и проверяет состав/ссылки/geometry/transforms.

## 5. Reconciliation и selective update

- Классификация: `Unchanged`, `Added`, `Changed`, `Removed`, `IdentityConflict`, `GeometryConflict`,
  `Unknown` по `ComponentId`+`BodyOrdinal` (occurrence name детерминированно выводится из identity).
- Дубликаты identity и неизвестные occurrence → `Blocked` до CAD mutation.
- `Removed` допускается только для подтверждённой identity.
- Для `Changed`: новая геометрия (body count + bbox) проверяется до замены; при несовпадении старый
  компонент не заменяется.
- После замены: повторное чтение Assembly, проверка состава, ссылок Part, geometry и transforms;
  затем Save и Reopen с повторной проверкой.

## 6. Результаты automated tests (fake CAD boundary)

12 тестов: один изменённый из трёх обновляется, остальные сохраняют Part и transform; обнаружение
изменённой geometry; добавление; удаление по подтверждённой identity; identity conflict → Blocked;
unknown occurrence → Blocked; неверная геометрия нового Part не заменяет старый; ошибка Replace;
ошибка Save; ошибка Reopen → `ImportedUnverified`; повтор после update → `NoOp`; повтор после
частичного сбоя без дубликата.

Полный regression BRIDGE-000073…083 проходит.

## 7. Evidence сохранения неизменённых экземпляров

Baseline снимается до операции: occurrence name, Part path, transform, geometry (body count + bbox).
После замены и после Reopen сервис проверяет, что у `Unchanged` экземпляров Part path и transform
совпадают с baseline, geometry fingerprint не изменился, количество occurrence равно ожидаемому.
Любое расхождение → не `Verified` (`GeometryMismatch`).

## 8. Recovery / idempotency

- Повторный запуск при совпадающем состоянии → `NoOp` (без Save/Replace).
- Повтор после частичного сбоя использует фактическое состояние Assembly (reconciliation), а не
  журнал; слепой Replace не выполняется.
- Состояние после Replace, но до Save, при следующем запуске распознаётся по geometry/identity;
  если прочитать Assembly нельзя → `RecoveryRequired`/`Blocked`.
- Старый Part не удаляется автоматически; удаление исходных файлов не выполняется.

## 9. Placement / D-024 / D-026

- Placement не расширялся: transforms только читаются и сравниваются; новые transforms не
  вычисляются, неподтверждённое placement не подменяется.
- Записанное placement change остаётся fail-closed (D-026).
- Production Bottom/Top-only не активируются; D-024 не менялась.
- B-rep kernel validation отсутствует (известное ограничение).

## 10. Build / test

- `dotnet build -c Release --nologo` — **OK**, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --nologo` — **OK**, 806 passed, 0 failed:
  - Core.Tests — 229; Altium.Tests — 249; SOLIDWORKS.Tests — 328 (включая 12 новых).

## 11. Runtime smoke (подготовлен, не запускался)

1. Изолированный fixture: три компонента, одна исходная Assembly, изменённая версия STEP одного
   компонента (не пользовательские данные).
2. Создать исходную Assembly (BRIDGE-000083) и сохранить; снять baseline identity/Part/transform/geometry.
3. Подготовить новый STEP (BRIDGE-000080), выполнить `BridgeInPlaceComponentUpdateService.Update`.
4. Проверить: изменён только целевой occurrence; два других сохранили Part и transform; geometry
   обновлённого совпадает с новым artifact; Save/Reopen успешен; повторный запуск → `NoOp`.
5. Cleanup: закрыть документы, удалить временные SLDPRT/SLDASM, сохранить отчёт.
6. Требуется отдельное разрешение оператора; smoke не выполнялся.

## 12. Ограничения и нерешённые случаи

- Реальная SOLIDWORKS Assembly-интеграция не подтверждена (fake CAD boundary).
- `ReplaceComponents` с `ReplaceAllInstance=false` заменяет выбранный occurrence; поведение при
  нескольких экземплярах одного Part в реальной сборке требует runtime-подтверждения.
- Удаление опирается на `EditDelete` выбранного компонента; идемпотентность/побочные эффекты требуют
  runtime-подтверждения.
- B-rep kernel validation отсутствует.
- Изменение placement компонента не поддерживается (D-026).

## 13. История изменений

- 2026-12-01: реализация BRIDGE-000084 (reconciliation, selective update, 12 tests, docs).
