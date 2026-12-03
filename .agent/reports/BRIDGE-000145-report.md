---
id: BRIDGE-000145
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-04T17:00:00+03:00
updated: 2026-12-04T17:00:00+03:00
base: source
branch: agent/BRIDGE-000145-persistent-asset-migration
commit: a42e881
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/106
related: [BRIDGE-000144, BRIDGE-000143, BRIDGE-000141, BRIDGE-000138, BRIDGE-000136, BRIDGE-000119]
---

# BRIDGE-000145 — Migrate non-target assets to persistent BridgeCache

## 1. Итог

**Status: `blocked`.**

Миграция выполнена для всех однозначно переносимых non-target assets, но
полный `passed` невозможен: четыре non-target native subassembly
(`J1`, `J2`, `L2`, `T2`) ссылаются на nested `.SLDASM`, которых больше нет
в `Temp\swx13464\IC~~`. Точные документы не найдены ни в Temp, ни в Recycle
Bin, ни в备份-каталогах. Они **не реконструировались** и **не подменялись**
другой генерацией без решения Оператора.

Что сделано:

- inventory сходится с восстановленной identity map: **130 sidecar
  occurrences + board = 131 identity**;
- **21/21** уникальных non-target Part assets перенесены в `BridgeCache`
  byte-identical, SHA совпадает с исходником;
- эти 21 asset покрывают **117/124** non-target occurrences;
- **3/3** Geometryless occurrences (`C3`, `C4`, `C5`) отражены в manifest
  без создания фиктивных CAD-файлов;
- **7/7** целевых компонентов (`P1–P5`, `T1`, `PCB`) уже в BridgeCache
  (BRIDGE-000144) и повторно не дублировались;
- cache-документы **не имеют ни одной Temp-ссылки**;
- исходный PcbDoc не изменён; исходные Temp-файлы не изменены;
- 119 Assembly и sidecar восстановлены из Recycle Bin в staging-копию,
  оригиналы не восстанавливались и не изменялись.

Что не сделано (blocker):

- `J1`, `J2`, `L2`, `T2` — 4 occurrences / 4 уникальных subassembly
  assets — не перенесены, потому что их nested `.SLDASM` отсутствуют.
  Копировать wrapper без зависимостей нельзя: это создало бы cache-документ
  с Temp-ссылкой.

## 2. Preflight и восстановление 119

Evidence: `.agent/calibrations/BRIDGE-000145/preflight.json`,
`source-119-audit.json`.

- база: BRIDGE-000144, PR #105, HEAD `baa7feb`;
- PR #95–#105 открыты, не merged;
- SOLIDWORKS PID **21836**, start `2026-12-03T20:00:09`, responding,
  0 документов на старте и 0 после проверок;
- папка `Acceptance\BRIDGE-000119` на старте отсутствовала;
- 119 Assembly, sidecar и board native part найдены в
  `C:\$Recycle.Bin\S-1-5-21-…\$RCMUMBN` и скопированы в staging
  `Acceptance\BRIDGE-000145\recovered-119`;
- затем Оператор восстановил каноническую папку
  `Acceptance\BRIDGE-000119` из корзины; SHA Assembly и sidecar совпадают
  со staging-копией, staging сохранён как evidence;
- SHA восстановленной Assembly: `15a1f8207d43bbf6b1e8252949e619708c8a2924ce8682c10f3d621531c255cc`
  — совпадает с принятой BRIDGE-000119;
- SHA sidecar: `405d0dbc4cbcffd438c459a227b216f8ffe25fb3c943a1143b0afbaaf7526504`;
- восстановленная папка 119 содержит только Assembly, sidecar и
  `native\board-…SLDPRT`; отсутствующих nested `.SLDASM` в ней нет.

## 3. Inventory и reconciliation

Evidence: `.agent/calibrations/BRIDGE-000145/inventory.json`,
`migration-manifest.json`.

| Показатель | Значение |
|---|---:|
| sidecar occurrences | 130 |
| board (отдельная identity) | 1 |
| всего identities | 131 |
| Part | 122 |
| Subassembly | 5 |
| Geometryless | 3 |
| targets внутри sidecar | 6 (`P1–P5`, `T1`) |
| non-target occurrences | **124** (117 Part + 4 Sub + 3 Geometryless) |
| уникальных sidecar assets | 30 |
| + board asset | 31 |

Расхождение с текстом задачи («123 non-target»): восстановленный sidecar
содержит 130 entities **плюс** отдельную board identity (131-я). Board —
цель, поэтому non-target sidecar occurrences = 124, а не 123. Разница —
именно board; отсутствующих occurrences нет. Все 130/130 sidecar
occurrences сошлись с committed inventory BRIDGE-000119 по
`designator + componentId + bodyOrdinal`.

## 4. Что перенесено

Evidence: `.agent/calibrations/BRIDGE-000145/sha-audit.json`.

- 21 уникальный non-target Part;
- имя в cache: `<content-sha256>.sldprt` (детерминированное, без коллизий);
- копирование byte-identical, SHA source = SHA cache для всех 21;
- один файл на уникальный исходный документ; 117 occurrences используют
  эти 21 файл (от 1 до 49 occurrences на файл);
- исходные Temp-файлы не изменялись и не удалялись.

Целевые assets не дублировались:

- `P1–P5` → существующий
  `BridgeCache\Parts\ec63…-cf718f0e6b18.sldprt`;
- `T1` → существующий
  `BridgeCache\Assemblies\sub-T1-38e3d25f57bd.SLDASM`;
- `PCB` → существующий
  `BridgeCache\Parts\solid-fifteen-holes-3ade78d5301c.sldprt`.

Geometryless `C3/C4/C5` в manifest имеют `status: geometryless_no_asset`,
`cachePath: null`. Фиктивные CAD-файлы не создавались.

## 5. Проверка cache Part assets

Evidence: `.agent/calibrations/BRIDGE-000145/open-resolve-audit.json`,
`geometry.json`.

Для всех 21:

- файл существует;
- SHA-256 совпадает с исходником;
- открывается в SOLIDWORKS как Part (`OpenDoc6`, 0 ошибок);
- количество solid bodies совпадает с BRIDGE-000119;
- габариты bbox совпадают с 119 с допуском 0.01 мм;
- внешних Temp-зависимостей нет.

Единственная внешняя ссылка каждого Part — provenance-ссылка на исходный
STEP в `EcadMcadBridge\Packages\ce9bf18d…\assets\3d\…step`, не Temp.
Это не нарушает требование «ни один cache-документ не зависит от Temp».

## 6. Blocker: отсутствующие nested subassembly

Evidence: `.agent/calibrations/BRIDGE-000145/dependency-audit.json`,
`blocker.json`.

Восстановленная 119 Assembly имеет 36 зависимостей: 31 существует,
5 отсутствует. Все 5 отсутствующих — nested `.SLDASM` в
`Temp\swx13464\IC~~`:

| Designator | Отсутствующий документ |
|---|---|
| J1 | `bb4e2d7d….step.SLDASM` |
| J2 | `cde4338b….step.SLDASM` |
| L2 | `42e0aaa9….step.SLDASM` |
| T1 | `fc7665a8….step.SLDASM` |
| T2 | `ec1ca084….step.SLDASM` |

`T1` — target; он уже пересоздан и проверен в BridgeCache
(`sub-T1-38e3d25f57bd.SLDASM`, BRIDGE-000136/000144), поэтому blocker
касается только четырёх non-target: `J1`, `J2`, `L2`, `T2`.

Проверенные варианты восстановления:

- поиск по всему `C:\Users\Anton\AppData`, `Documents`, `C:\` и `D:\` —
  только STEP и flat `.SLDPRT`, точных nested `.SLDASM` нет;
- Recycle Bin — только acceptance-папки (119–141), 119 Assembly, sidecar и
  board part; nested нет;
- Оператор восстановил каноническую папку `BRIDGE-000119`, но она содержит
  только Assembly + sidecar + board native part; nested `.SLDASM` в неё не
  входили и остаются отсутствующими;
- `swx27204` содержит более раннюю генерацию тех же STEP-импортов; её
  flat-эквиваленты (`flat-J1/J2/L2/T2`) совпадают с 116 native flat parts
  и с габаритами 119 bbox **точно**, но это доказательство геометрии,
  а не замена отсутствующих документов;
- `bridge-117-import` содержит wrapper `<sha>.SLDASM`, который ссылается
  на тот же отсутствующий nested — использовать его нельзя.

Структура, которую подтверждает 119 inventory:

| Subassembly | nestedChildren | solidBodies |
|---|---:|---:|
| J1 | 2 | 1 |
| J2 | 2 | 1 |
| L2 | 3 | 1 |
| T1 | 11 | 10 |
| T2 | 3 | 1 |

Копирование wrapper без nested дало бы cache-документ с missing Temp
reference, что прямо запрещено критериями задачи.

## 7. Temp-reference audit

Evidence: `.agent/calibrations/BRIDGE-000145/temp-reference-audit.json`.

| Область | Temp-ссылки |
|---|---:|
| 21 перенесённый cache Part | **0** |
| неизменённая 119 Assembly (существующие) | 30 |
| неизменённая 119 Assembly (отсутствующие) | 5 |
| всего Temp-ссылок в 119 | **35** |
| остаются неразрешёнными для будущей сборки | 4 subassembly + 4 nested |

Все 30 существующих Temp-ссылок 119 — это 22 Part (включая target P1),
3 empty Part и 5 subassembly wrapper. Для будущей сборки Part-часть
закрывается manifest-ом; остаются 4 non-target subassembly.

## 8. Целостность manifest

Evidence: `.agent/calibrations/BRIDGE-000145/integrity-check.json`.

- 130 occurrences, 131 identity map entries (130 + board);
- уникальных occurrence id — 130, дубликатов нет;
- все migrated/target cache paths существуют, SHA совпадает;
- Geometryless не имеют cache path;
- blocked subassembly не имеют cache path;
- исходные Temp-файлы не изменены;
- PcbDoc SHA `0b3d67b6…d167f` не изменён;
- 119 Assembly SHA `15a1f820…c255cc` не изменён;
- issues: **0**.

## 9. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`: Core **283/283**, Altium **321/321**,
  SOLIDWORKS **449/449**, всего **1053/1053**.
- SOLIDWORKS PID 21836, 0 открытых документов после проверок.
- PcbDoc не изменён; 119/136/139/144 acceptance artifacts не изменялись.
- Placement transforms, identity schema, production Sync и Bottom placement
  не менялись.
- Полная 130-occurrence Assembly не собиралась.

## 10. Вопрос к Оператору и варианты

**Вопрос:** как поступить с четырьмя отсутствующими nested `.SLDASM`
для `J1`, `J2`, `L2`, `T2`? Восстановление папки `BRIDGE-000119` из корзины
не закрывает blocker: этих документов в ней не было.

| Вариант | Суть | Оценка |
|---|---|---|
| **A (рекомендуется)** | Восстановить/предоставить `Temp\swx13464\IC~~\*.step.SLDASM` (или четыре файла) из backup | Самый точный; миграция завершается byte-for-byte, без изменения архитектуры |
| B | Разрешить подстановку генерации `swx27204` через Pack-and-Go | Геометрия эквивалентна по flat/bbox evidence, но меняется provenance nested; нужно решение и запись в DECISIONS |
| C | Разрешить повторный импорт 4 STEP | Нарушает текущий запрет на реконструкцию; нужен новый ADR и цикл приёмки |
| D | Заменить subassembly на flat Part | Меняет `representationKind` и identity contract; недопустимо без ADR |

Рекомендация: **A**, если есть backup; иначе **B** с явным разрешением.
C и D молча не выполнять.

## 11. Изменённые файлы

- `BridgeCache\Parts\<21 content-sha>.sldprt` — новые byte-identical
  копии (вне Git);
- `.agent/calibrations/BRIDGE-000145/*.json` — evidence;
- `.agent/reports/BRIDGE-000145-report.md` — этот отчёт.

Production-код не менялся.

## 12. Commit SHA и PR

- Ветка: `agent/BRIDGE-000145-persistent-asset-migration`.
- Implementation commit: `a42e881`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/106 (base `source`).
- Ветка стоит поверх BRIDGE-000144 (PR #105); merge не выполнялся.

## 13. История изменений

- 2026-12-04: первичный inventory, восстановление 119 из Recycle Bin,
  миграция 21 Part, dependency audit, blocker по 4 subassembly.
- 2026-12-04: Оператор восстановил каноническую папку `BRIDGE-000119`;
  SHA совпал, но nested `.SLDASM` в неё не входили. Blocker не снят;
  evidence обновлён на канонический путь.
