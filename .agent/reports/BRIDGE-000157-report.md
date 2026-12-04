---
id: BRIDGE-000157
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-04T17:10:00+03:00
updated: 2026-12-04T22:48:00+03:00
base: agent/BRIDGE-000156-import-ui-recovery
branch: agent/BRIDGE-000157-first-real-import-acceptance
commit: de57fef
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/117
related: [BRIDGE-000156, BRIDGE-000155, BRIDGE-000154, BRIDGE-000146]
---

# BRIDGE-000157 — First Real Import Acceptance

## 1. Итог

**Status: `blocked`.** Реальный Import выполнен дважды через
установленный BRIDGE-000156 UI.

- Add-in и Core DLL установлены и **совпадают** с артефактами 156;
- UI работает: `Import: Ready` → `Importing` → `Failed`, полный статус и
  `Diagnostic ID` видны;
- оба Exchange Package **успешно собраны и провалидированы**: 130
  компонентов, 130 тел, 28 STEP assets, 5 контуров, **0 zero-length
  сегментов**;
- **попытка 1** (155): preview/ownership gate — `confirmedSyncId` 6dfd… не
  имеет записи в history; `EMB-DIAG-008` occurrence names не proven
  Bridge-owned;
- **попытка 2** (146, Bridge-owned): preview/integrity gate —
  `EMB-PREVIEW-006: The assembly contains a duplicate SOLIDWORKS component
  ID`; live inventory 152 всех компонентов, 131 top-level, дубликаты id
  27..36 из вложенных subassembly;
- Apply, Save/Reopen и Repeat Import **не выполнялись** (оба импорта
  неуспешны; повтор автоматически не запускался).

**Correlation IDs:** `e3075720abb24153bc679110ea362389` (155),
`ff40f19d38134bdd9ef17b034e5ad699` (146).

## 2. Среда и DLL

| Параметр | Значение |
|---|---|
| Altium | 26.12.2.9, `X2.EXE` PID 16060 |
| Add-in DLL | `4302475c…`, 581 632 байта — match 156 |
| Core DLL | `757d2427…`, 378 368 байт — match 156 |
| UI | BRIDGE-000156: state label + full-width status + Diagnostic ID |
| PcbDoc | `185acf37…` — совпадает |
| SOLIDWORKS | 2026 SP3.2, PID 3924, connected |
| Active assembly | `Dev_board_rev155.SLDASM` (попытка 1), `BRIDGE-000146-Dev-board.SLDASM` (попытка 2) |
| CLI | 0.4.1, available |

Первая попытка установки заменила только Add-in; новый UI загрузился, но
board read упал на `EcadMcadBridge.Core.Model.PadHole`. После установки
пары Add-in + Core и второго перезапуска Altium панель стала `Ready`.

## 3. Реальный Import — последовательность

| Время (UTC) | Событие | Результат |
|---|---|---|
| 19:35:48 | `IMPORT-UI-001` | button pressed, correlation `e3075720…` |
| 19:35:48 | `IMPORT-UI-002` | accepted |
| 19:35:49 | `IMPORT-UI-003` | preflight started |
| 19:35:51 | `IMPORT-UI-004` | preflight passed |
| 19:35:51 | `IMPORT-UI-005` | importing started |
| 19:36:04 | `PACKAGE_EXPORT_OK` | package `152c5f56-df2f-40e6-8f40-1f78d01ed115`, outcome Completed |
| 19:36:11 | `IMPORT-UI-007` | Failed at preview/ownership |
| 19:36:11 | `IMPORT-UI-009` | Failed result displayed |

Package export details:

- 130 components, 130 bodies, `withModel=130`, `stepAssets=130`;
- 25 layers, 352 pads, 72 nets;
- board STEP 214 295 bytes, SHA `a7bc7191…`;
- `PACKAGE_EXPORT_OK`; Core reader validation passed;
- **zero-length outline segments: 0** — прежний `EMB-VAL-009` больше не
  возникает.

## 4. Первая failing stage

```text
The import is blocked before any SOLIDWORKS change:
confirmedSyncId does not reference a history entry:
6dfd697bb8044125b167a840aacbeb17
EMB-DIAG-005: confirmedSyncId does not reference a history entry:
6dfd697bb8044125b167a840aacbeb17;
EMB-DIAG-008: The before inventory uses an occurrence name that is not
proven Bridge-owned.;
EMB-DIAG-008: The before inventory uses an occurrence name that is not
proven Bridge-owned.
```

Причина: активная сборка `Dev_board_rev155.SLDASM` создана тестовым
builder-ом BRIDGE-000155, а не через Bridge ownership pipeline:

- её sidecar `confirmedSyncId = 6dfd697bb8044125b167a840aacbeb17`;
- в history нет записи с этим id;
- имена occurrence (`C3-rev155-1`, `C4-rev155-1`, …) не доказаны как
  Bridge-owned.

Preview при этом сообщает «No changes. The assembly already matches the
package» — геометрия совпадает, блокирует именно ownership/history gate.
Ни один SOLIDWORKS-документ не изменялся.

## 5. UI acceptance

| Проверка | Результат |
|---|---|
| Статус виден полностью | **да**: full-width multiline status |
| Diagnostic ID отображается | **да**: `e3075720abb24153bc679110ea362389` (UIA value) |
| Progress соответствует этапу | **да**: `Import: Importing`, operation log показывает Snapshot written / Failed |
| `Completed` только после Apply | **да**: показан `Failed`, ложного `Completed` нет |
| Ошибка backend видна | **да**: полный текст EMB-DIAG-005/008 |
| Повторное нажатие во время операции | в этом прогоне не проверялось: импорт завершился ошибкой; кнопка была disabled во время `IsBusy` (логика 156) |

Скриншоты: `ui-screenshots/real-import-ready.png`,
`ui-screenshots/real-import-failed.png` (полный текст + Diagnostic ID;
панель без изображения платы).

## 6. Save/Reopen и Repeat Import

Не выполнялись:

- первый импорт не дошёл до Apply;
- Save/Reopen после неуспешного Apply не имеет смысла и запрещён
  условиями задачи;
- Repeat Import после неуспешного первого импорта запрещён.

Evidence: `save-reopen-report.json` — `not_run`; `repeat-import-report.json`
— `not_run`; `solidworks-apply-report.json` — `not_run`.

## 7. Безопасность

- Altium/SOLIDWORKS не завершались агентом; перезапуски выполнял оператор.
- Пользовательские документы не закрывались.
- Второй экземпляр не запускался.
- Repeat Sync/ReplaceReference/массовая очистка не выполнялись.
- После ошибки preview дальнейшие COM/backend вызовы не делались.
- Повторный импорт не запускался; merge не выполнялся.

## 8. Git

- Ветка: `agent/BRIDGE-000157-first-real-import-acceptance`.
- Base: `agent/BRIDGE-000156-import-ui-recovery` (UI-линия 154 + 156).
- PR #117: https://github.com/YOUASSBEE/EcadMcadBridge/pull/117
  (open, не merged).
- `source` не изменялся; история #114/#116 не переписывалась.

## 9. Evidence

`.agent/calibrations/BRIDGE-000157/`:
`installed-dll-integrity.json`, `runtime-preflight.json`,
`import-events.json`, `correlation-report.json`,
`exchange-validation.json`, `solidworks-apply-report.json`,
`save-reopen-report.json`, `repeat-import-report.json`,
`ui-screenshots/`, `final-acceptance.json`.

## 10. Вторая попытка — BRIDGE-000146

По решению оператора открыта и активирована Bridge-owned сборка
`BRIDGE-000146-Dev-board.SLDASM`; выполнен один новый Import.

- correlation: `ff40f19d38134bdd9ef17b034e5ad699`;
- package: `ee1b86bf-beea-4137-a6a8-1f37e7eb8355`, export Completed,
  validation passed; 130 components, 130 bodies, 28 STEP assets, 0
  zero-length segments;
- UI: `Import: Ready` → `Importing` → `Failed`; сообщение и Diagnostic ID
  видны;
- первая failing stage: **preview-integrity**, до любого изменения
  SOLIDWORKS:

```text
The import is blocked before any SOLIDWORKS change:
The assembly contains a duplicate SOLIDWORKS component ID.
EMB-PREVIEW-006: The assembly contains a duplicate SOLIDWORKS component ID.
```

Разбор live inventory 146-й сборки:

- `GetComponents(false)` — 152 компонента (включая вложенные
  subassembly-детали);
- `GetComponents(true)` — 131 top-level;
- дубликаты id `27, 28, 29, 30, 31, 32, 33, 34, 35, 36` — id top-level
  компонентов совпадают с id вложенных деталей T1/J1/J2/L2/T2.

146-я сборка имеет валидную ownership history (`confirmedSyncId
933044d2-af3b-4ee9-8898-ee8d34e66009`), но preview получает inventory с
вложенными компонентами и отклоняет duplicate IDs. Apply не вызывался.

## 11. Следующий шаг (решение оператора)

Оба импорта остановлены на первой failing stage; автоматический retry не
выполняется. Варианты:

1. Исправить/пересобрать 146-ю сборку так, чтобы nested subassembly не
   давали duplicate top-level IDs.
2. Либо минимально исправить preview/import inventory: использовать только
   top-level occurrences и покрыть тестом; затем один новый Import на 146.
3. Либо выбрать другую Bridge-owned сборку с валидной history и уникальными
   top-level id.

## 12. История

- 2026-12-04: Add-in 156 установлен; новый UI загрузился, но Core был
  старый → PadHole; после установки пары Add-in+Core и второго перезапуска
  панель `Ready`.
- 2026-12-04: первый реальный Import на 155-й сборке; package собран и
  провалидирован; preview/ownership gate (6dfd…) заблокировал Apply.
- 2026-12-04: второй Import на 146-й Bridge-owned сборке; package собран и
  провалидирован; preview/integrity gate (duplicate component ID) заблокировал
  Apply. UI и zero-length fix подтверждены.
