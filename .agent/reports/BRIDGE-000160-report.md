---
id: BRIDGE-000160
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-05T01:20:00+03:00
updated: 2026-12-05T01:20:00+03:00
base: agent/BRIDGE-000159-runtime-preflight
branch: agent/BRIDGE-000160-initial-assembly-preflight
commit: 43d9ca2
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/120
related: [BRIDGE-000159, BRIDGE-000158, BRIDGE-000154, BRIDGE-000153]
---

# BRIDGE-000160 — Initial Bridge-Owned Assembly via D-026

## 1. Итог

**Status: `blocked` на `preflight-contract-conflict`. Сборка BRIDGE-000160
не создавалась.**

Preflight выявил два неустранённых противоречия до создания файлов:

1. **P1–P5**: текущий пакет даёт transform, который BRIDGE-000153 уже
   признал не сидящим на плате (blind standoff, щель 0,05 мм). Контракт
   BRIDGE-000154 (только `StandoffHeight`) не кодирует локальный seating
   offset, а переносить старый Z автоматически запрещено условиями задачи.
2. **PCB**: текущий D-026/import путь импортирует board STEP как native
   imported body; редактируемый native Part с feature tree он не создаёт.

Дополнительно уточнение по процессу: D-026 сам по себе не создаёт
`.SLDASM`; файл создаёт D-031 bootstrap, а наполнение и Verified history —
первичный `--sync-apply`, который в разделе 6 задачи запрещён.

Import / Apply / Save/Reopen / Repeat Import не запускались. BRIDGE-000146
и его sidecar не изменялись. Acceptance-директория BRIDGE-000160 не
создавалась. Merge не выполнялся.

## 2. Package preflight — passed

Пакет: `ee1b86bf-beea-4137-a6a8-1f37e7eb8355`.

| Проверка | Результат |
|---|---|
| Файлов в manifest | 32 |
| STEP assets | 28 |
| SHA всех файлов | все совпадают, 0 bad / 0 missing |
| Компонентов в snapshot | 130 |
| Моделей / тел | 130 / 130 |
| Компонентов без тела | 0 |
| Ссылок на отсутствующие assets | 0 |
| `source.documentSha256` | `185ACF37…D927FA` |
| Файл PcbDoc | `D:\Git\Projects\mdm15-1v05m_electric\Dev_board.PcbDoc` |
| SHA PcbDoc | `185ACF37…D927FA` — **совпадает** |

Пакет соответствует текущему PcbDoc; все 130 компонентов и 28 STEP
assets валидны.

## 3. Placement report — Top/Bottom

| Категория | Количество |
|---|---:|
| Всего компонентов | 130 |
| Top placement requests | **112** |
| Bottom | **18** |
| Bottom requests | **0** |

Bottom не активирован: `C34–C37`, `D9`, `R43–R53`, `U11`, `U12`.
Transforms для них не синтезировались, не зеркалировались и не
корректировались. D-022/D-024 не менялись.

## 4. P1–P5 и T1 — сверка

Источники:

- **старый** — BRIDGE-000146 sidecar `appliedTransform`; history запись
  `933044d2-af3b-4ee9-8898-ee8d34e66009` с
  `resultStatus=operator-contact-placement-correction`;
- **новый** — package `board.snapshot.json` + `models.json`
  `StandoffHeight`/`sdkState`, преобразованные текущим
  `SolidWorksPlacementRequestBuilder` / `PlacementTransformBuilder`;
- **BRIDGE-000153** — `p1p5-correction.json`: подтверждённый
  operator-arrangement, P1–P5 Z `0,75700118`, T1 Z `-0,59299882`;
- **BRIDGE-000154** — контракт `StandoffHeight`: P1–P5 design body
  reference Z `0,807`, T1 Z `-0,58029856`; старые transform не
  используются.

| Component | Old Z (mm) | New Z (mm) | ΔZ (mm) | StandoffHeight (mm) | Old part | New part |
|---|---:|---:|---:|---:|---|---|
| P1 | 0,75700118 | 4,75700090 | +4,000 | −3,94999972 | `ec63…-cf71….sldprt` | `ec63….SLDPRT` |
| P2 | 0,75700118 | 4,75700090 | +4,000 | −3,94999972 | `ec63…-cf71….sldprt` | `ec63….SLDPRT` |
| P3 | 0,75700118 | 4,75700090 | +4,000 | −3,94999972 | `ec63…-cf71….sldprt` | `ec63….SLDPRT` |
| P4 | 0,75700118 | 4,75700090 | +4,000 | −3,94999972 | `ec63…-cf71….sldprt` | `ec63….SLDPRT` |
| P5 | 0,75700118 | 4,75700090 | +4,000 | −3,94999972 | `ec63…-cf71….sldprt` | `ec63….SLDPRT` |
| T1 | −0,59299882 | 0,80700118 | +1,400 | −1,38729974 | `sub-T1-38e3d25f57bd.SLDASM` | `fc7665….SLDPRT` |

X/Y и rotation P1–P5 совпадают; у T1 меняется не только Z, но и структура:
старая сборка `sub-T1…SLDASM` заменяется одним Part `fc7665…SLDPRT`.

### Неустранённое противоречие

- BRIDGE-000153 прямо указывает: blind standoff subtraction для P1–P5
  оставляет щель **0,05 мм**; подтверждённый operator-arrangement опускает
  их на 4,0 мм (3,95 standoff + 0,05 local seating offset).
- BRIDGE-000154 формулирует высоту только через `StandoffHeight`; текущий
  `PlacementTransformBuilder` использует `Math.Abs(standoff)` и не знает
  про 0,05 мм seating offset.
- Package transform P1–P5 = `4,7570009` — это ровно blind standoff
  transform, который 153-я признала не сидящим.

Без решения этого противоречия создавать baseline нельзя: P1–P5 получат
неверную посадку, а перенос старого Z запрещён условиями задачи.

## 5. D-026: что реально умеет pipeline

| Требование задачи | Фактическое поведение |
|---|---|
| D-026 создаёт первичную сборку | **Нет.** D-026 — in-place repeat sync. Файл создаёт D-031 `--bootstrap` (пустая сборка + пустой Verified sidecar). |
| Наполнение и ownership history | Первичный `--sync-apply` (initial placement) добавляет occurrences и создаёт Verified-запись. |
| Не запускать Apply на этом этапе | Конфликтует с единственным документированным способом наполнить новую сборку. |
| PCB — редактируемый native Part с feature tree | **Нет.** `SolidWorksImportService.ImportBoard` импортирует `assets/board/*.step` через `IImportStepData.LoadFile4` и сохраняет native SLDPRT как imported body. |
| STEP-компоненты — imported bodies | Да, это текущее поведение. |
| Bottom не активировать | Да, top-only placement plan (112 запросов, 18 bottom исключены). |

Редактируемый PCB Part из BRIDGE-000154/155 собирался отдельным
инструментом и не входит в D-026 import pipeline; в `src/` нет builder'а
`PCB_Outline_Extrude`/`PCB_TopNotch_Cut`.

## 6. Что не выполнялось

- `--bootstrap` и создание `Acceptance\BRIDGE-000160` — не запускались;
- initial `--sync-apply` — не запускался;
- Save/Reopen, screenshots, `--sync-preview` — не запускались;
- Import / Apply / Repeat Import — не запускались;
- BRIDGE-000146, его sidecar, PcbDoc и исходные assets — не изменялись;
- процессы Altium/SOLIDWORKS не завершались; документы не закрывались;
- merge PR #119/#118/#117 не выполнялся.

## 7. Варианты решения (нужно решение оператора)

1. **Рекомендуется:** отдельная задача/ADR на seating contract:
   - добавить в placement contract локальный seating offset для P1–P5
     (0,05 мм) и T1 (0,0127 мм) либо обновить `StandoffHeight` в источнике;
   - интегрировать editable PCB builder в initial assembly pipeline;
   - после этого D-031 bootstrap + initial D-026 apply создаст корректный
     baseline.
2. Явно принять blind `StandoffHeight` transform и imported STEP board для
   этого baseline (изменение критериев приёмки); тогда можно создать
   сборку, но P1–P5 будут с известной щелью 0,05 мм, а PCB не будет
   редактируемым.
3. Использовать custom assembly из BRIDGE-000154/155 — но это **не**
   D-026 ownership и не даёт требуемую новую history; не рекомендуется.

## 8. Evidence

- `.agent/calibrations/BRIDGE-000160/preflight.json` — package hashes,
  Top/Bottom классификация, полные old/new transforms P1–P5/T1,
  D-026 capability assessment.

## 9. Commit и PR

- Preflight HEAD: `43d9ca2cc21feb39d78ba2b9e6ea79aec68c0ead`.
- PR #120: https://github.com/YOUASSBEE/EcadMcadBridge/pull/120
- База PR: `agent/BRIDGE-000159-runtime-preflight` (stacked).
