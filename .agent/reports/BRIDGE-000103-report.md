---
id: BRIDGE-000103
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-02T20:10:00+03:00
updated: 2026-12-02T20:10:00+03:00
base: source
branch: agent/BRIDGE-000103-runtime-acceptance
commit: e8a05a29ce6260aeae771e5eed44b9082ac35865
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/66
related: [BRIDGE-000102, BRIDGE-000101, BRIDGE-000100, BRIDGE-000099]
---

# BRIDGE-000103 — Deployment 0.4.1 and Altium UI Runtime Acceptance

## 1. Итог

**Статус: `partial`. Passed = false.**

Подтверждён основной путь **Altium UI → Snapshot → Preview → Apply → SOLIDWORKS Assembly →
Save/Reopen**: Add-in 0.4.1 загружен, CLI найден, SOLIDWORKS подключён, Preview через UI
показал `add=371`, Apply через UI завершился `Verified`, assembly содержит 371 occurrence,
sidecar — 371 identity, после повторного открытия — 371 компонент.

**Repeat NoOp через UI не подтверждён.** Повторный UI-import экспортировал новый package,
и Preview увидел `replaceGeometry=66, conflict=1`; это выявило недетерминированность STEP
assets при повторном экспорте одной и той же PCB. Исправление (переиспользование package
текущей ревизии) реализовано, но следующий полный цикл проверки остановлен на 95/105
native imports: SOLIDWORKS достиг ~12 ГБ и перестал отвечать. Процесс не завершался
агентом; диагностика сохранена.

| Критерий §16 | Результат |
|---|---|
| Add-in 0.4.1 загружен | да |
| CLI обнаружен и совместим | да, 0.4.1, source=installation manifest |
| SOLIDWORKS Connected | да, 34.3.2 |
| Snapshot/revision/history через UI | да, rev 1, 368 components, комментарий |
| Preview через UI, canApply | да, `add=371`, `conflict=0` |
| Apply добавил компоненты | да, 371 applied actions, Verified |
| Assembly/sidecar сохранены | да, 371 entity / 371 identity |
| Save/Reopen persistent identities | да, повторное открытие: 371 component |
| Cold Preview ожидаемой композиции | не подтверждён UI-циклом после reopen |
| Repeat Sync NoOp | **нет**: replaceGeometry/conflict из-за нового package |
| Reverse direction analysis-only | не проверен в этом прогоне (runtime остановлен) |
| Исходная PCB/пользовательские CAD не изменены | да |
| Runtime cleanup | успешный Apply — Verified; текущий stalled apply не завершён |
| Build/tests | 0 warnings/errors; 978 passed |

## 2. Dependency graph

| PR | Head | Base |
|---|---|---|
| #59 identity | `d655858acb2a29876e76f9e94440ee630348eb62` | `source` `0549a80` |
| #60 BRIDGE-000097 | `f3abb1622378342e407abac03e7ddcafac826cd2` | `source` |
| #61 BRIDGE-000098 | `639ef37e86743304a782feeff4fef0871e01b43a` | `source` |
| #62 BRIDGE-000099 | `932708e16c776a2f5453f3d94438e2e4b1b881f6` | `source` |
| #63 BRIDGE-000100 | `9e84171cb2ea1da50c1ede0bd6e583da468a47d7` | `source` |
| #64 BRIDGE-000101 | `af75821f918ab00a7524fa56fe905ed4f2d4756f` | `source` |
| #65 BRIDGE-000102 | `126cb4971ac6e97f5e74b01e5a55f9c19f5e85de` | `source` |

Ветка created from `126cb49`. `source` `0549a80` не изменялся; PR #59–#65 не мержились.

## 3. Preflight и установка

| Параметр | Значение |
|---|---|
| Altium | 26.12.2.9, PID 29872 (текущий), во время успешного Apply — PID 28812 |
| SOLIDWORKS | 2026 SP3.2, PID 30164; при успешном Apply — тот же процесс после restart |
| Установленный Add-in | `…\Extensions\EcadMcadBridge`, 0.4.1 |
| Add-in DLL SHA-256 | `2C475E33E7710A1065BFF4F89AEB4AF862057C0B2E5FB092A2B5BB34A3AA1C45` |
| CLI | 0.4.1, SHA-256 `A64560F827211F85F76382F42F5BB59FD2AE44A8A64A51F78C5B81E20650D072` |
| Installation manifest | `installationId=da29a186-c044-4edb-9462-2cb9efe6cfd0`, fingerprint `eaad8179…e06296` |
| Installation path | `C:\ProgramData\Altium\Altium Designer {B4282C90-18BF-448F-BF1A-9E36AE887190}\Extensions\EcadMcadBridge` |
| Test PCB copy | `%TEMP%\bridge-093-runtime\a-r3-control.PcbDoc`, SHA `69C62604…3D67` |
| User settings | сохранены; `ui-settings.json` не удалялся |

Установка artifact 0.4.1 выполнена при закрытом Altium. Пользовательские документы не
закрывались; исходная PCB не открывалась и не изменялась. Altium перезапускался штатно
через `File → Exit` (процесс завершился сам); второй экземпляр не запускался.

## 4. UI readiness

- Панель: `ECAD-MCAD Bridge`.
- `Add-in: loaded | CLI: available 0.4.1 (installation manifest) | SOLIDWORKS: connected 34.3.2 | Bridge: ready`.
- `Project: a-r3-control | Board: a-r3-control.PcbDoc`.
- `SOLIDWORKS: 34.3.2 · BRIDGE-000103-owned4.SLDASM (assembly)` при выбранной тестовой Assembly.
- Ошибка `Bridge command executable was not found` отсутствует.
- `Browse/Validate/Clear` отрисованы; `Validate` отработал без перезапуска.
- Скриншоты: `%TEMP%\bridge-103-ready2.png`, `bridge-103-ready4.png`, `bridge-103-applied.png`.

## 5. Snapshot и revision

Через UI создана ревизия:

- `rev 1`, `2026-12-02 15:52`, `368 components`, `geometry prepared`;
- комментарий `First assembly`;
- history содержит rev 1; повторный неизменённый import показал `The board is unchanged — revision rev 1 is reused`;
- package: 368 components, 371 bodies, 105 STEP assets;
- Bottom не активировался; D-024/D-026 fail-closed остались;
- исходная PCB SHA до/после: `69C62604…3D67` (unchanged).

## 6. Preview

UI `Import Altium → SOLIDWORKS`:

- package export: 368 components, 371 bodies, 105 assets, `exportFailures=0`;
- confirmation dialog: `Added to the assembly: 371`, `Updated: 0`, `Blocked: 0`;
- Panel/Preview: `canApply=true`, `add=371`, `preserve=0`, `conflict=0`, `blocking=0`;
- Inventory: 368 components / 371 body references;
- Подтверждение выполнено кнопкой `Transfer` (UI), после чего начался Apply.

## 7. Apply

Apply выполнен через UI на **assembly4** (`BRIDGE-000103-owned4.SLDASM`), `apply-d8e551f7…`:

```text
status=Verified
success=true
verified=true
reason=The confirmed preview was applied and verified after save and reopen.
appliedActions=371
conflicts=0
warnings=0
blocking=0
```

Sidecar после Apply:

- `entities=371`, `identities=371`;
- 371 уникальный `solidWorksComponentId`, 371 уникальный `bridgeOccurrenceId`;
- `confirmedSyncId=0cbc243f-371b-4bf2-b6f1-6053da91556a`;
- `board=false`.

SHA после Apply:

- Assembly `5F8A86DACB84AD2E1E8FF76E96B9BD34B780A109E1BB767E6F014968C8B7779F`;
- sidecar `673C9F0E90BF88DDAF234E65842E4AB75139382861A1301791C197F1C980309C`.

Панель после Apply: `Status: verified`, `Altium → SOLIDWORKS: Synchronized (NoOp)`.
Скриншот `%TEMP%\bridge-103-applied.png`.

## 8. Save/Reopen

Assembly4 закрыта, открыта заново через SOLIDWORKS interop probe:

```text
opened=True errors=0 warnings=0
components=371
open_documents=106 (assembly + 105 parts)
```

После закрытия: `open_documents=0`; cleanup успешного Apply — `Verified`. Повторное
открытие подтвердило 371 occurrence; unique identity mapping — 371/371.

## 9. Repeat NoOp — не подтверждён

UI повторный import на неизменённой PCB/Assembly:

- panel создал новый package `dd0ade4d-193c-452e-a3f4-240b5846abfa`;
- Preview: `preserve=304`, `replaceGeometry=66`, `conflict=1`, `canApply=false`;
- причина: повторный экспорт той же PCB создаёт другие STEP asset bytes (boardStepSha
  меняется при каждом экспорте), поэтому geometry fingerprints не совпадают, хотя
  геометрия платы та же.

Исправление в `BridgePanelPresenter`: при неизменённой board content используется package
**текущей ревизии**, а не новый экспорт. Исправление покрыто тестом
`Import_UnchangedBoard_ReusesTheRevisionPackage`, но end-to-end repeat не доведён:
следующий полный цикл остановился на 95/105 native imports, SOLIDWORKS PID 30164
достиг ~12 047 МБ и перестал отвечать (`Responding=False`). Apply не дошёл до Sync;
assembly5 sidecar остался `entities=0`, Assembly не мутирована.

Процесс **не завершался агентом** (ни force, ни taskkill). Сохранены:
`%TEMP%\bridge-103-runtime\stalled-apply2\`, apply dir `apply-6c59f6b1…` (95 native),
журнал и `smoke-result` отсутствуют, потому что импорт не завершился.

## 10. Reverse direction

В этом прогоне не проверялся: runtime остановлен на stalled apply. Код остаётся
analysis-only; write-back не реализован и не активировался. Это ограничение прогона,
не доказательство reverse acceptance.

## 11. Найденные и исправленные дефекты

Коммит `e8a05a2`:

1. **CLI discovery в установленном Add-in**: `AppContext.BaseDirectory` указывает на
   `E:\Program Files\Altium\AD26`, а не на extension; discovery переведён на
   `Assembly.Location` Add-in.
2. **Stale assembly path**: активная Bridge-owned Assembly должна побеждать старый
   `ui-settings.AssemblyPath`; исправлено и покрыто presenter test.
3. **Bulk native import**: один `SolidWorksImportService.Import` на 105 assets накапливал
   состояние и падал на 104-м (`SaveAs3`); импорт переведён на один asset за вызов.
4. **B2 model rotation 360°**: `MapRotation` теперь нормализует полный оборот 360° → 0°
   (`AngleNormalizer`), иначе B2/0 молча выпадал из placement (`SW-PLC-016`) при
   `canApply=true`.
5. **Repeat package reuse**: при неизменённой board content используется package текущей
   ревизии, чтобы UI repeat не зависел от новых STEP asset hashes.

## 12. Build/tests

- `dotnet build EcadMcadBridge.sln -c Release`: 0 warnings / 0 errors.
- `dotnet test ... --no-build`: **978 passed** (Core 241, SOLIDWORKS 418, Altium 319).
- Новые тесты: package reuse, active assembly precedence, CLI discovery, per-asset logic
  (runtime), model rotation normalization.

## 13. Ограничения и действия оператора

1. Текущий SOLIDWORKS PID 30164 не отвечает при ~12 ГБ; Altium PID 29872 остаётся с
   незавершённой операцией. Агент не завершал процессы. Оператору нужно штатно
   перезапустить SOLIDWORKS (и, при необходимости, Altium), затем повторить цикл.
2. Для Repeat NoOp нужен чистый прогон с package reuse fix: один первый Apply на новой
   пустой Bridge-owned Assembly, затем повторный UI import на той же Assembly.
3. Reverse direction остаётся analysis-only и требует отдельной проверки.
4. Исходная PCB и пользовательские CAD-документы не изменялись; `source` и PR #59–#65
   не мержились; бинарные артефакты в Git не добавлялись.

## 14. Git

- Base: `126cb4971ac6e97f5e74b01e5a55f9c19f5e85de`.
- Branch: `agent/BRIDGE-000103-runtime-acceptance`.
- Implementation SHA: `e8a05a29ce6260aeae771e5eed44b9082ac35865`.
- Report SHA: `412ac3c8b8b63f651f52e34eb9655759ea98e8d2`.
- Link SHA: коммит, добавляющий PR-ссылку (HEAD ветки).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/66 → `source`. Не смержен, `source` не изменялся.
