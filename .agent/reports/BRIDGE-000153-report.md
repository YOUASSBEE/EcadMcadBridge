---
id: BRIDGE-000153
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-03T23:55:00+03:00
updated: 2026-12-03T23:55:00+03:00
base: source
branch: agent/BRIDGE-000153-practical-assembly-build
commit: 4ab6d7b
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/113
related: [BRIDGE-000151, BRIDGE-000150, BRIDGE-000149, BRIDGE-000148, BRIDGE-000147, BRIDGE-000146]
---

# BRIDGE-000153 — Practical Assembly Build and Visual Inspection

## 1. Итог

**Status: `blocked`.**

Сборка была создана и сохранена, но **не переоткрыта, не проверена
и не прошла визуальную приёмку**. При повторной попытке SOLIDWORKS
потерял RPC (`RPC_E_DISCONNECTED`), после чего все COM-вызовы были
немедленно прекращены. Sidecar и скриншоты не созданы.

Дополнительно зафиксированы две ошибки процесса:

1. Preflight обнаружил 9 незакрытых пользовательских документов, но
   первая попытка всё равно была выполнена. Import cleanup не смог
   определить один post-baseline документ и остановился после 9 из 29
   assets.
2. Второй harness разместил все 127 non-geometryless компонентов,
   включая 18 Bottom, по transform из BRIDGE-000146. Фактический
   Altium Bottom transform не подтверждён, и задача запрещает
   автоматическое размещение Bottom без доказанной гипотезы. Поэтому
   сохранённая сборка **не является допустимым acceptance-артефактом**.

Артефакт существует, но не должен использоваться как production или
как подтверждение визуальной приёмки.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000153/preflight.json`.

| Параметр | Значение |
|---|---|
| SOLIDWORKS | 34.3.2 / sw2026_SP03, PID 33352, responding |
| Altium | X2, PID 30536, responding |
| Второй экземпляр SOLIDWORKS/Altium | не запускался |
| Процессы | не завершались |
| PcbDoc SHA | `0b3d67b6…d167f` |
| 146 Assembly SHA | `89a80347…` |
| 146 sidecar SHA | `67e40b7d…` |
| Package | `ce9bf18d-…`, 30 STEP assets, board STEP 1 |
| Template | `gost-assy.asmdot` |
| Output | `Acceptance\BRIDGE-000153`, новый путь |
| Открытые документы | 52, из них 9 unsaved |

**Вывод preflight:** технические артефакты доступны, но есть конфликт
открытых документов. По правилу задачи следовало остановиться до
построения. Это не было сделано; ошибка зафиксирована в отчёте.

## 3. Попытки построения

Evidence: `.agent/calibrations/BRIDGE-000153/build-attempt.json`.

### Попытка 1 — существующий `--placed-assembly`

- `tools/EcadMcadBridge.SolidWorks.Smoke --placed-assembly`.
- Импортировано **9 из 29** unique assets.
- `placedOccurrences=0`, `reopened=0`, `transformsVerified=false`.
- Cleanup: `Failed/Verified`, 52 документа остались открыты.
- Причина: import lifecycle не смог определить один post-baseline
  документ (unsaved user document); остальные assets не импортированы,
  placement ссылался на отсутствующие native SLDPRT (`SW-PLC-ASM-018`).
- Assembly не создана.

### Попытка 2 — отдельный harness через `AddComponents3`

- Источник: подтверждённые native parts/subassemblies и transforms из
  `BRIDGE-000146/build-log.json`.
- Board + 127 non-geometryless компонентов.
- **128 occurrences**, **28 batch calls** `AddComponents3`.
- `SaveAs3` succeeded; файл создан.
- Harness упал на чтении SHA-256 сохранённого файла: SOLIDWORKS держал
  файл открытым (`IOException`). Это ошибка harness, не CAD.
- Из-за исключения не выполнены: Close/Reopen, `GetComponentByID`,
  sidecar, screenshots.

### Попытка 3 — повторное открытие и проверка

- `COMException 0x80010108 (RPC_E_DISCONNECTED)`.
- Все COM-вызовы остановлены. Процессы не завершались.

## 4. Артефакт сборки

| Параметр | Значение |
|---|---|
| Path | `Acceptance\BRIDGE-000153\Dev_board_practical_test.SLDASM` |
| Exists | да |
| Size | 2 046 506 bytes |
| Last write | 2026-12-03 23:48:45 |
| SHA-256 | `d544490abfb38a841c7b03567d24518e0ef1fe9c8d7e1021695db69c028585a2` |
| Reopened | **нет** |
| Verified | **нет** |
| Sidecar | **нет** |
| Screenshots | **0** |

Сборка содержит board + 127 non-geometryless occurrences, включая 18
Bottom. Bottom-группа не отделена и не подтверждена. Это нарушает
требование задачи; артефакт помечен как непригодный для приёмки.

## 5. Состав и identity

Evidence: `.agent/calibrations/BRIDGE-000153/placement-table.json`,
`identity.json`.

| Категория | Кол-во |
|---|---:|
| Board | 1 |
| Top inserted (unverified) | 109 |
| Bottom inserted (unconfirmed, experimental) | 18 |
| Geometryless (C3/C4/C5), не размещены | 3 |
| **Всего logical** | **130** |

Identity:

- старые GetID из BRIDGE-000146 **не переносились**;
- новые GetID читались после `AddComponents3`, но **не сохранены**;
- sidecar не создан;
- `GetComponentByID` после reopen не выполнялся;
- occurrence names не используются как identity.

## 6. Save / Reopen / визуальная проверка

- Save: **выполнен** (файл существует).
- Reopen: **не выполнен**.
- `GetID`/`GetComponentByID`: **не проверены после reopen**.
- Temp/missing references: **не проверены**.
- Repeat Sync: **не запускался**.
- Скриншоты isometric/top/bottom/side/close-ups: **не созданы**.
- Визуальная приёмка: **не проводилась и не заявляется**.

Численные residuals BRIDGE-000151 не используются как замена визуальной
проверке.

## 7. Неизменённые артефакты

- PcbDoc: `0b3d67b6…d167f` — не изменён.
- BRIDGE-000146 Assembly: `89a80347…` — не изменена.
- BRIDGE-000146 sidecar: `67e40b7d…` — не изменён.
- `ReplaceReference` не использовался.
- Повторный Sync не запускался.
- Пользовательские документы не закрывались.
- Процессы не завершались.

## 8. Дефекты и риски

Evidence: `.agent/calibrations/BRIDGE-000153/defects.json`.

| ID | Дефект | Влияние |
|---|---|---|
| D-153-01 | Preflight не остановился при 9 unsaved docs | Import cleanup failed |
| D-153-02 | Import 9/29 assets, 0 occurrences | Первая сборка не создана |
| D-153-03 | Bottom 18 размещены без доказанного transform | Артефакт недопустим |
| D-153-04 | Нет Reopen/sidecar/screenshots | Приёмка невозможна |
| D-153-05 | RPC_E_DISCONNECTED | COM остановлен, нужен recovery |

## 9. Что требуется от оператора

1. Сохранить/закрыть незакрытые пользовательские документы (9 unsaved).
2. Перезапустить SOLIDWORKS для восстановления RPC (процесс не
   завершать автоматически).
3. После чистого запуска решить, использовать ли существующий
   `Dev_board_practical_test.SLDASM` для проверки или построить
   Top-only сборку заново.
4. Для корректной приёмки: собрать **Top-only** (109 компонентов +
   board), Bottom оставить в отчёте как pending, выполнить Save/Reopen,
   прочитать новые GetID, записать новый sidecar и снять скриншоты.
5. Не использовать текущий артефакт как production/acceptance.

## 10. Изменённые файлы

Только evidence/report (production code и CAD-артефакты Git не
затрагиваются):

- `.agent/calibrations/BRIDGE-000153/preflight.json`
- `.agent/calibrations/BRIDGE-000153/build-attempt.json`
- `.agent/calibrations/BRIDGE-000153/placement-table.json`
- `.agent/calibrations/BRIDGE-000153/identity.json`
- `.agent/calibrations/BRIDGE-000153/screenshots.json`
- `.agent/calibrations/BRIDGE-000153/defects.json`
- `.agent/reports/BRIDGE-000153-report.md`

## 11. Commit SHA и PR

- Ветка: `agent/BRIDGE-000153-practical-assembly-build`.
- Implementation commit: `4ab6d7b`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/113 (base `source`).
- Merge не выполнялся; #107–#112 остаются открытыми.

## 12. История изменений

- 2026-12-03: preflight, две попытки построения, RPC loss, остановка
  COM, evidence и blocked-отчёт.
