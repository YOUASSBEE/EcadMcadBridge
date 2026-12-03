---
id: BRIDGE-000153
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-03T23:55:00+03:00
updated: 2026-12-04T00:10:00+03:00
base: source
branch: agent/BRIDGE-000153-practical-assembly-build
commit: 4e696da
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/113
related: [BRIDGE-000151, BRIDGE-000150, BRIDGE-000149, BRIDGE-000148, BRIDGE-000147, BRIDGE-000146]
---

# BRIDGE-000153 — Practical Assembly Build and Visual Inspection

## 1. Итог

**Status: `partial`.**

Top-only тестовая сборка создана, сохранена, переоткрыта, проверена и
визуально осмотрена:

- board + **109 Top** occurrences;
- **110/110** новых GetID разрешены через `GetComponentByID` после reopen;
- максимальный translation residual **3.55e-15 мм**;
- новый sidecar с 109 entities и 110 identities;
- **18 реальных скриншотов** SOLIDWORKS;
- визуальных дефектов посадки Top не обнаружено.

Bottom остаётся **pending**: 18 Bottom-компонентов намеренно не
размещены, потому что фактический Altium Bottom transform /
`FlippedOnLayer` не подтверждён (OQ-01). C3/C4/C5 не размещены как
Geometryless (D-043).

Это соответствует критерию `partial`: сборка создана и проверена, но
одна сторона (Bottom) не подтверждена.

## 2. Preflight после перезапуска

Evidence: `.agent/calibrations/BRIDGE-000153/preflight-restart.json`.

| Параметр | Значение |
|---|---|
| SOLIDWORKS | 34.3.2 / sw2026_SP03, PID 23500, responding |
| RPC | восстановлен |
| Открытые документы | 0 |
| Unsaved документы | 0 |
| PcbDoc SHA | `0b3d67b6…d167f` |
| 146 Assembly SHA | `89a80347…` |
| 146 sidecar SHA | `67e40b7d…` |
| Второй экземпляр | не запускался |

Оператор перезапустил SOLIDWORKS и закрыл незакрытые документы.
Preflight чистый; построение разрешено.

## 3. Сборка

Evidence: `.agent/calibrations/BRIDGE-000153/assembly-result.json`.

| Параметр | Значение |
|---|---|
| Path | `Acceptance\BRIDGE-000153\Dev_board_practical_test.SLDASM` |
| Size | 2 031 431 bytes |
| SHA-256 | `7f56964182b08328cadf8d0ff9963e7ee9fc6c845197f7d7382219fc82f2b343` |
| Saved | да |
| Reopened | да |
| Verified | да |
| Sidecar SHA-256 | `f4f700e062b67e628a404825c0abc339e64db12ec7b656eab3aac6aa443349e1` |
| Sidecar entities / identities | 109 / 110 |
| Sync id | `a1b377510eb447af9aa7427b0f82caa4` |

Состав:

| Категория | Кол-во |
|---|---:|
| Board | 1 |
| Top verified | 109 |
| Bottom not placed | 18 |
| Geometryless not placed (C3/C4/C5) | 3 |
| Logical total | 130 |
| Top-level occurrences | 110 |
| Nested subassembly children | 21 |

`GetComponents(false)` возвращает 131 (110 наших + 21 nested child
subassembly). Identity map содержит только 110 наших occurrences;
nested children принадлежат subassembly-документам.

Старый недопустимый артефакт с 18 Bottom перемещён в
`Acceptance\BRIDGE-000153\archive\` и не используется.

## 4. Placement

Evidence: `.agent/calibrations/BRIDGE-000153/placement-table.json`.

- 109 Top + board — `verified`, реальные GetID записаны.
- 18 Bottom — `bottom-not-placed-pending-confirmation`.
- C3/C4/C5 — `geometryless-not-placed`.
- X/Y и orientation взяты из подтверждённого BRIDGE-000146 placement.
- P1–P5 и T1 используют подтверждённые transforms;
  `operator-placement-final.json` не изменялся.
- Физические зазоры 0.0254 мм сохранены (BRIDGE-000151).

## 5. Identity

Evidence: `.agent/calibrations/BRIDGE-000153/identity.json`.

- Новые GetID прочитаны **после** `AddComponents3`.
- 110 identities: 109 компонентов + board.
- 110 уникальных GetID, диапазон 27…137.
- Новые `BridgeOccurrenceId` отличны от BRIDGE-000146 (кроме
  `BRIDGE-BOARD`, который является стабильным board identity).
- Старые GetID не копировались; sidecar BRIDGE-000146 не изменялся.
- Числовое совпадение GetID с BRIDGE-000146 объясняется per-document
  последовательной выдачей ID в SOLIDWORKS при том же порядке
  компонентов; это не перенос старых identity.

## 6. Save / Reopen

- `SaveAs3`: 0 errors, 0 warnings.
- Reopen: 0 errors, 0 warnings.
- `GetComponentByID`: **110/110**.
- Transform readback: max translation **3.55e-15 мм**, rotation 0.
- Temp references: **0**.
- Missing references: **0**.
- Repeat Sync: **не запускался**.

## 7. Визуальная приёмка

Evidence: `.agent/calibrations/BRIDGE-000153/screenshots.json`.
Скриншоты: `Acceptance\BRIDGE-000153\screenshots\*.png` (18 шт.).

Сняты:

1. isometric — вся плата;
2. top — вся Top-сторона;
3. bottom — низ платы (Bottom-компоненты не размещены);
4. side — высоты относительно платы;
5. close-P1-P5 + side-close-P1-P5;
6. close-T1 + side-close-T1;
7. close-J1/J2 + side close-ups;
8. close-gap-L1/U1/UA1 + side close-ups.

Визуальные выводы:

- Компоненты не утоплены в плату.
- P1–P5 и T1 стоят на плате; side-close-up показывает корпус сверху и
  выводы/пины в сторону платы.
- J1/J2 смонтированы на плате.
- L1/U1/UA1 не утоплены; зазор 0.0254 мм ниже разрешения скриншота,
  поэтому его сохранение подтверждается точными измерениями
  BRIDGE-000151, а не визуально.
- Явных неожиданных смещений, пересечений или «висящих» корпусов не
  видно.
- Bottom-сторона пустая: Bottom не активировался.

Численные residuals не используются как единственное доказательство;
визуальная проверка выполнена по реальным изображениям.

## 8. Bottom

18 Bottom-компонентов **не размещены**:

`C34, C35, C36, C37, D9, R43–R53, U11, U12`.

Причина: фактическая ориентация Altium Bottom / `FlippedOnLayer` не
доказана (OQ-01). Production Bottom остаётся disabled. Это осознанный
`partial`, а не дефект Top-сборки.

## 9. Неизменённые артефакты

- PcbDoc `0b3d67b6…d167f` — не изменён.
- BRIDGE-000146 Assembly `89a80347…` — не изменена.
- BRIDGE-000146 sidecar `67e40b7d…` — не изменён.
- `operator-placement-final.json`, representation plan — не изменялись.
- `ReplaceReference` не использовался.
- Repeat Sync не запускался.
- Пользовательские документы не закрывались; процессы не завершались.

## 10. История попыток

1. Исходная сессия с 9 unsaved документами: import cleanup failed,
   0 occurrences; сборка не создана.
2. Второй harness разместил 18 Bottom по неподтверждённому transform;
   артефакт признан недопустимым и архивирован.
3. RPC loss при reopen; COM остановлен.
4. После перезапуска оператором: чистый preflight, Top-only harness,
   успешные Save/Reopen/verify, sidecar и 18 скриншотов.

## 11. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`: Core **364**, Altium **323**,
  SOLIDWORKS **449** — **1136/1136**.
- Repo code не изменялся; PR содержит evidence/report.
- Assembly и sidecar находятся вне Git (D-016) и указаны по SHA.

## 12. Git

- Ветка: `agent/BRIDGE-000153-practical-assembly-build`.
- Implementation commit: `4e696da`.
- PR #113: https://github.com/YOUASSBEE/EcadMcadBridge/pull/113
  (base `source`, open, не merged).
- PR #107–#112 остаются открытыми.

## 13. Ограничения

- Bottom не проверен и не размещён (OQ-01).
- Зазор 0.0254 мм не виден на скриншоте; используется численное
  доказательство BRIDGE-000151.
- Визуальная приёмка Top выполнена агентом; оператору рекомендуется
  открыть сборку и подтвердить результат.
- Реальный STEP face provider для всех 130 остаётся OQ-151-02.
