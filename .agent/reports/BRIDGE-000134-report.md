---
id: BRIDGE-000134
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-04T03:10:00+03:00
updated: 2026-12-04T03:10:00+03:00
base: source
branch: agent/BRIDGE-000133-api-body-persistence
commit: 0fe8530
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/95
related: [BRIDGE-000133, BRIDGE-000132, BRIDGE-000131, BRIDGE-000129, BRIDGE-000128]
---

# BRIDGE-000134 — Solid Body Persistence Parameter Correction

## 1. Итог

**Status: `partial`.**

Гипотеза подтверждена: второй параметр `CreateFeatureFromBody3` — это
**`MakeRefSurface`**, а не `MakeSolid`. Вызов
`CreateFeatureFromBody3(apiBody, false, 0)` создаёт **solid body**.

- Один cut (T1/5): solid body сохранён, Save/Reopen — **1 solid, 5 цилиндров**.
- 15 THT cut + 4 corner: **1 solid, 19 цилиндров**, Save/Reopen — без изменений.
- Bbox исходной платы `0,0,-1.614002 … 70,50,0` сохранён до и после Reopen.
- Все 19 отверстий совпали с ожидаемыми центрами и радиусами: residual **0**.

Координаты и радиусы 15 THT сверены с авторитетным
`.agent/calibrations/BRIDGE-000126/altium-pad-hole-inventory.json`
(board-local = pad absolute − 25.4 мм): 15/15 совпали точно.

Общий статус `partial`, а не `passed`, только из-за остаточного ограничения
P2/P4: независимый drill center подтвердить нельзя (SDK даёт Pad origin).
Корректность persistence и геометрии это не отменяет.

Assembly не создавалась. Bottom placement не включался.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000134/preflight.json`.

- PID **33356**, live, `Responding=True`;
- revision **34.3.2**;
- 0 открытых документов перед fixture;
- COM доступен, второй экземпляр не запускался;
- `RPC_E_SERVERFAULT` не наблюдался.

> Замечание: в конце one-hole прогона harness прочитал `Feature.Name` уже
> после `CloseDoc` и получил `RPC_E_DISCONNECTED (0x80010108)`. Это обращение
> к отключённому объекту закрытого документа, а не сбой сессии: все
> геометрические проверки к тому моменту завершились, файлы были сохранены.
> Дальнейшие COM-вызовы в этой сессии выполнялись только после проверки
> `Responding=True`; серверный RPC-сбой не возникал.

## 3. Применённый API и контракт

Evidence: `.agent/calibrations/BRIDGE-000134/persistence-parameter-correction.json`.

| API | Контракт |
|---|---|
| `IBody2.Copy2(true)` | API body из импортированного тела; обязателен, т.к. сам импортированный body даёт `swBodyOperationNonApiBody (1)` |
| `IModeler.CreateBodyFromCyl(double[])` | `[cx,cy,cz, ax,ay,az, radius, height]`, метры, глобальные координаты |
| `IBody2.Operations2(SWBODYCUT, tool, out error)` | булево вычитание; `error=0` — успех |
| `IPartDoc.CreateFeatureFromBody3(body, MakeRefSurface, options)` | `MakeRefSurface=false` → solid imported feature |
| `IFeature.IsBase2()` | подтверждает base feature |

Документация:
https://help.solidworks.com/2026/english/api/sldworksapi/SolidWorks.Interop.sldworks~SolidWorks.Interop.sldworks.IPartDoc~CreateFeatureFromBody3.html

`CreateBaseFeature` не вызывался.

## 4. Один cut

Evidence: `.agent/calibrations/BRIDGE-000134/one-hole-fixture.json`.

- Pad T1/5: `(41.775471, 38.104265)` мм, r=0.75 мм;
- до cut: 4 цилиндра, bbox `0,0,-1.614002 … 70,50,0`;
- `Operations2(SWBODYCUT)`: `error=0`;
- после cut: 5 цилиндров;
- `CreateFeatureFromBody3(apiBody, false, 0)`:
  - feature `Импортированный1`;
  - `IsBase2() = True`;
  - **1 solid body, 0 surface bodies**;
- Save → Close → Reopen:
  - **1 solid body**, 5 цилиндров, bbox не изменился.

## 5. Все 15 отверстий

Evidence: `.agent/calibrations/BRIDGE-000134/fifteen-hole-fixture.json`.

- 15/15 `Operations2(SWBODYCUT)`: `error=0`;
- API body: 19 цилиндров;
- `CreateFeatureFromBody3(apiBody, false, 0)`:
  - feature `Импортированный1`, `IsBase2=True`;
  - **1 solid body, 0 surface bodies**;
- Save → Close → Reopen:
  - **1 solid body, 0 surface bodies**;
  - **19 цилиндров**;
  - bbox `0,0,-1.614002 … 70,50,0` — без изменений.

### Сравнение до / после

| Параметр | Исходный Board STEP | После 15 cut + Reopen |
|---|---|---|
| Solid bodies | 1 | 1 |
| Surface bodies | 0 | 0 |
| Bbox, мм | `0,0,-1.614002 … 70,50,0` | `0,0,-1.614002 … 70,50,0` |
| Толщина, мм | 1.61400236 | 1.61400236 |
| Corner holes r1.6 | 4 | 4 |
| THT holes | 0 | 15 |
| Cylinder faces | 4 | 19 |

### Проверка центров и радиусов

Все 19 совпадений — `centerResidualMm = 0`, `radiusResidualMm = 0`:

- 15 THT: 5 × r0.75, 5 × r0.6, 5 × r0.6999985;
- 4 corner: r1.6 в (3,3), (67,3), (3,47), (67,47).

## 6. Внешний контур

Исходный STEP **не является идеальным прямоугольником**: на одной кромке
есть прямоугольный вырез (notch). Это видно на `view-front`/`view-isometric`.
Поскольку использован `Copy2` исходного тела, а не перестроение контура,
внешняя геометрия сохранена без аппроксимации.

## 7. Скриншоты

Директория `Acceptance\BRIDGE-000134`:

| Файл | Вид |
|---|---|
| `view-isometric.bmp` / `.png` | изометрия, видны notch, 4 corner + 15 THT |
| `view-front.bmp` / `.png` | план вдоль нормали платы (полный контур и все отверстия) |
| `view-top.bmp` | ребро (не используется: плата лежит в плоскости `Спереди`) |

BMP 1600×1000, `SaveBMP = True` для всех трёх.

## 8. Save / Reopen

- Part сохранён: `Acceptance\BRIDGE-000134\solid-fifteen-holes.SLDPRT`;
- STEP экспортирован: `solid-fifteen-holes.step`;
- документ закрыт и открыт повторно;
- после Reopen: 1 solid, 19 цилиндров, bbox без изменений.

## 9. SHA-256 артефактов

| Артефакт | SHA-256 |
|---|---|
| `solid-one-hole.SLDPRT` | `c69474b63cdfea0d1b4cffc2b2bc197d41640e99c5c0368498ed8675a54d81fa` |
| `solid-one-hole.step` | `721949d44937dadb0d0309e33f9a76ba6c8918220c786a16f9d5d983e6ab4331` |
| `solid-fifteen-holes.SLDPRT` | `3ade78d5301c30ec375a96627a6ad523ca54ca46e85b798ffd22f6e5e06e1441` |
| `solid-fifteen-holes.step` | `f67fa09972f5de86f7041530e7e883f01952f41be4a3560ae0dd5ad2788c8c59` |
| `fifteen-holes-result.json` | `dc948bd2804a0e53ab9d28b53628f5dfdae7c7184efa97958b4d3e38280f3b31` |

## 10. Остаточные ограничения и точные причины

Evidence: `.agent/calibrations/BRIDGE-000134/limitations.json`.

| ID | Ограничение | Точная причина |
|---|---|---|
| L1 | drill center | Altium SDK предоставляет Pad origin; отдельного getter drill center нет |
| L2 | P2/P4 | Совпадают с Pad origin (residual 0), но независимый drill center не подтверждён; эмпирическая коррекция не применялась |
| L3 | внешний контур | Исходный STEP содержит notch; он сохранён копированием тела, не перестроением |
| L4 | scope | Assembly не создавалась, Bottom placement не включался, production не активировался |

P2/P4 — единственная причина статуса `partial`. Для самого persistence
solid body блокеров нет.

## 11. Изменённые файлы

- `.agent/SDK_API_LEDGER.md` — S-023/S-024/S-025.
- `.agent/calibrations/BRIDGE-000134/preflight.json`
- `.agent/calibrations/BRIDGE-000134/boolean-single-hole-test.json`
- `.agent/calibrations/BRIDGE-000134/persistence-parameter-correction.json`
- `.agent/calibrations/BRIDGE-000134/one-hole-fixture.json`
- `.agent/calibrations/BRIDGE-000134/fifteen-hole-fixture.json`
- `.agent/calibrations/BRIDGE-000134/limitations.json`
- `.agent/reports/BRIDGE-000134-report.md`

## 12. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**, SOLIDWORKS **439/439**,
  всего **1042/1042**.
- Исходный PcbDoc SHA: `0B3D67B6…D167F` — не изменена.
- Board STEP SHA: `8fd153c2…b2fc` — не изменён.
- Артефакты 119–133 не изменялись.
- Bottom placement не включался; merge не выполнялся.

## 13. Commit SHA и PR

- Продолжение PR #95:
  https://github.com/YOUASSBEE/EcadMcadBridge/pull/95
- Ветка: `agent/BRIDGE-000133-api-body-persistence`.
- Implementation commit: `0fe8530`.
- HEAD после report-коммита: будет указан ниже при необходимости; PR остаётся #95.

## 14. История

1. Preflight: PID 33356, revision 34.3.2, 0 документов.
2. Проверил гипотезу `MakeRefSurface`: `false` → solid.
3. Один cut: 5 цилиндров, 1 solid, Save/Reopen — успех.
4. 15 cut: 19 цилиндров, 1 solid, Save/Reopen — успех.
5. Проверил 19 центров/радиусов: все residual 0.
6. Сделал изометрию/план, записал evidence.
