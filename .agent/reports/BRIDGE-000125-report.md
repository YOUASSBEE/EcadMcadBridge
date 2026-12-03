---
id: BRIDGE-000125
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-03T19:30:00+03:00
updated: 2026-12-03T19:30:00+03:00
base: source
branch: agent/BRIDGE-000125-tht-lead-identity
commit: 782e9f9
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/88
related: [BRIDGE-000124, BRIDGE-000123, BRIDGE-000122]
---

# BRIDGE-000125 — THT lead geometry acquisition and pad mapping

## 1. Итог

**Status: `blocked`.**

Причина — **несовпадение идентичности компонентов**:

- T1 на плате — `MDM15-1V05M`, а не `PA0173NL`;
- P1–P5 на плате — `WJ124-3.81-02P-14-00A`, а не `KF128`.

Официальная документация PA0173NL подтверждает, что это **SMT**
трансформатор 11.8 × 8.8 × 4.0 мм с 5 терминалами и без THT-выводов.
Он физически не может быть T1 с пятью сквозными отверстиями 1.2/1.5 мм.

Использовать документацию PA0173NL/KF128 для фактических деталей платы
нельзя. Mapping, производная STEP и THT Assembly не создавались.

## 2. Identity audit

Evidence: `.agent/calibrations/BRIDGE-000125/identity-audit.json`.

| Позиция | Board comment | Board footprint | Task identity | STEP product |
|---|---|---|---|---|
| T1 | `MDM15-1V05M` | `MDM15-1V05M` | `PA0173NL` | `mdm15-1v05m_trans` + 6 parts |
| P1–P5 | `WJ124-3.81-02P-14-00A` | `CONN-TH_2P-P3.81` | `KF128` | `CONN-TH_2P_L7.4-W7.6-P3.81` |

T1: 5 THT pads, holes 1.2/1.5 мм.
P1–P5: по 2 THT pads, holes 1.399997 мм.

## 3. T1 (PA0173NL / MDM15-1V05M)

Evidence: `.agent/calibrations/BRIDGE-000125/t1-lead-geometry.json`.

Официальный datasheet PA0173NL (Pulse SPM2007):

- SMT Gate Drive Transformer;
- package 11.8 × 8.8 × 4.0 мм;
- 5 terminals, SMT;
- **нет выводов для сквозного монтажа**.

Фактический T1 — `MDM15-1V05M`: официального механического чертежа
или STEP с выводами ниже корпуса не найдено. STEP-сборка содержит
`mdm15-1v05m_trans`, `Prim_4L_top/bot`, `ER14.5-3-7`, `Sec_6L`,
`Output pin trans prim/sec`; контактные тела не выходят ниже housing.

`physicalLeadCount`, координаты, профиль, длина ниже корпуса и
Pad Designator mapping — `null`.

## 4. P1–P5 (KF128 / WJ124)

Evidence: `.agent/calibrations/BRIDGE-000125/p1-p5-lead-geometry.json`.

Фактический board part: KANGNEX `WJ124-3.81-02P-14-00A`,
2-pin, 3.81 мм, through-hole. STEP использует generic `KF128` модель.
15 contact fragments в STEP — фрагменты 2-контактного терминала, а не
15 выводов. Без официального чертежа WJ124 нельзя доказать:

- длину выводов ниже корпуса;
- сечение;
- точные координаты и номера контактов;
- соответствие `Pad Designator`.

## 5. Pad → Lead → Hole mapping

Evidence: `.agent/calibrations/BRIDGE-000125/pad-lead-hole-mapping.json`.

**Mapping не построен.**

Причины:

- нет подтверждённой физической identity выводов T1;
- STEP P1–P5 не содержит Pad Designator;
- 15 fragments нельзя сопоставить 2 pads;
- nearest-neighbour mapping запрещён условием задачи.

Таблица `ComponentId → Pad Designator → Physical Lead → Hole` пуста
намеренно.

## 6. Geometry provenance

Evidence: `.agent/calibrations/BRIDGE-000125/source-register.json`.

| Источник | SHA-256 | Что подтверждено |
|---|---|---|
| Pulse SPM2007 PA0173NL PDF | `484dba7f…e0ddf` | PA0173NL — SMT, 11.8×8.8×4.0, 5 terminals |
| LCSC WJ124-3.81-02P page | `a2873912…fb648` (HTML wrapper) | 2-pin, 3.81 мм, THT; mechanical lead dimensions не извлечены |

PA0173NL datasheet доказывает несовпадение, а не геометрию T1.
WJ124 datasheet не дал пригодного механического чертежа в загруженном
файле.

## 7. Что не выполнялось

- Не создавалась производная STEP.
- Не создавалась THT Assembly.
- Не применялись Z-offset.
- Не создавались фиктивные выводы/отверстия.
- Не изменялись PcbDoc, STEP, baseline 119–124.
- Не выполнялся merge.

## 8. Blockers

| ID | Область | Что нужно |
|---|---|---|
| B1 | T1 identity | Подтвердить фактический part MDM15-1V05M или исправить BOM/задачу. |
| B2 | T1 source | Официальный механический чертёж/STEP MDM15-1V05M с длиной выводов. |
| B3 | P1–P5 identity | Подтвердить WJ124-3.81-02P-14-00A vs KF128. |
| B4 | P1–P5 source | Официальный чертёж WJ124 с сечением и длиной выводов. |
| B5 | mapping | Pad Designator mapping после B2/B4. |
| B6 | CAD | Производная STEP и THT Assembly после mapping. |

## 9. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**,
  SOLIDWORKS **439/439**, всего **1042/1042**.
- Исходная PCB SHA: `0B3D67B6…D167F` — не изменена.
- Baseline 119–124 не изменялись.
- Bottom placement не включался.

## 10. Deliverables

- `.agent/calibrations/BRIDGE-000125/identity-audit.json`
- `.agent/calibrations/BRIDGE-000125/source-register.json`
- `.agent/calibrations/BRIDGE-000125/t1-lead-geometry.json`
- `.agent/calibrations/BRIDGE-000125/p1-p5-lead-geometry.json`
- `.agent/calibrations/BRIDGE-000125/pad-lead-hole-mapping.json`
- `.agent/calibrations/BRIDGE-000125/blockers.json`
- `.agent/reports/BRIDGE-000125-report.md`

## 11. Commit SHA and PR

- Implementation/report commit: `782e9f9`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/88 (base `source`).
- Ветка стоит поверх BRIDGE-000124 (#87); merge не выполнялся.

## 12. История

1. Сверил BOM/comment/footprint с задачей: T1 и P1–P5 не совпали.
2. Скачал официальный PA0173NL datasheet, подтвердил SMT и 5 terminals.
3. Проверил STEP-продукты: T1 custom MDM15, P1–P5 generic KF128.
4. Official lead geometry для фактических деталей не найдена.
5. Mapping/STEP/Assembly не создавались; зафиксирован blocked.
