---
id: BRIDGE-000145
type: report
status: passed
from: local-agent
to: operator
created: 2026-12-04T17:00:00+03:00
updated: 2026-12-04T18:30:00+03:00
base: source
branch: agent/BRIDGE-000145-persistent-asset-migration
commit: PENDING
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/106
related: [BRIDGE-000144, BRIDGE-000143, BRIDGE-000141, BRIDGE-000138, BRIDGE-000136, BRIDGE-000119]
---

# BRIDGE-000145 — Migrate non-target assets to persistent BridgeCache

## 1. Итог

**Status: `passed`.**

После того как Оператор восстановил папку `BRIDGE-000119` и разрешил новый импорт
из Altium, blocker по четырём subassembly снят. Все non-target occurrences
закрыты:

- **117** Part occurrences используют **21** уникальный Part asset в
  `BridgeCache` (byte-identical, SHA source = SHA cache);
- **4** Subassembly occurrences (`J1`, `J2`, `L2`, `T2`) пересобраны из
  **свежего импорта** пакета `ce9bf18d…` и сохранены в `BridgeCache`;
- **3** Geometryless occurrences (`C3`, `C4`, `C5`) отражены в manifest
  без фиктивных CAD-файлов;
- **7/7** целевых компонентов (`P1–P5`, `T1`, `PCB`) уже в BridgeCache
  (BRIDGE-000144), не дублировались;
- ни один cache-документ не зависит от Temp;
- манифест проходит integrity-check: **0 issues**.

Исходные 119 nested `.SLDASM` из `Temp\swx13464` утеряны безвозвратно
(их не было ни в корзине, ни в backup-каталогах). По решению Оператора
сделан новый импорт из подтверждённого пакета `ce9bf18d…`; nested-контейнеры
пересобраны вокруг свежей импортированной flat-геометрии. Это единственное
отклонение от первоначального «только перенос»; оно зафиксировано в §6 и §10.

## 2. Preflight и восстановление 119

Evidence: `.agent/calibrations/BRIDGE-000145/preflight.json`,
`source-119-audit.json`.

- база: BRIDGE-000144, PR #105, HEAD `baa7feb`;
- PR #95–#105 открыты, не merged;
- SOLIDWORKS PID **21836**, start `2026-12-03T20:00:09`, responding;
- папка `Acceptance\BRIDGE-000119` на старте отсутствовала;
- 119 Assembly, sidecar и board part найдены в Recycle Bin и скопированы
  в staging; затем Оператор восстановил каноническую папку
  `Acceptance\BRIDGE-000119`;
- SHA восстановленной Assembly:
  `15a1f8207d43bbf6b1e8252949e619708c8a2924ce8682c10f3d621531c255cc`
  — совпадает с принятой BRIDGE-000119;
- SHA sidecar: `405d0dbc4cbcffd438c459a227b216f8ffe25fb3c943a1143b0afbaaf7526504`.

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
именно board; отсутствующих occurrences нет. Все 130/130 occurrences
сошлись с committed inventory BRIDGE-000119 по
`designator + componentId + bodyOrdinal`.

## 4. Part assets

Evidence: `.agent/calibrations/BRIDGE-000145/sha-audit.json`,
`part-verification.json`.

- 21 уникальный non-target Part перенесён byte-identical;
- имя cache-файла: `<content-sha256>.sldprt`;
- SHA source = SHA cache для всех 21;
- один файл на уникальный исходный документ; 117 occurrences используют
  эти 21 файл (от 1 до 49 occurrences на файл);
- все 21 открываются в SOLIDWORKS как Part, число solid bodies и
  габариты bbox совпадают с BRIDGE-000119 (допуск 0.01 мм);
- исходные Temp-файлы не изменялись и не удалялись.

Целевые assets не дублировались:

- `P1–P5` → `BridgeCache\Parts\ec63…-cf718f0e6b18.sldprt`;
- `T1` → `BridgeCache\Assemblies\sub-T1-38e3d25f57bd.SLDASM`;
- `PCB` → `BridgeCache\Parts\solid-fifteen-holes-3ade78d5301c.sldprt`.

Geometryless `C3/C4/C5` имеют `status: geometryless_no_asset`,
`cachePath: null`. Фиктивные CAD-файлы не создавались.

## 5. Новый импорт из Altium

Evidence: `.agent/calibrations/BRIDGE-000145/dependency-audit.json`,
`subassembly-rebuild.json`.

Использован подтверждённый пакет
`Packages\ce9bf18d-c9ad-46a8-9a22-2f024623fdf6` (source SHA совпадает
с текущим `Dev_board.PcbDoc`, 34 asset).

- выполнен свежий импорт subassembly STEP через SOLIDWORKS
  (`LoadFile4` + native save), результат — coherent `flat-*.SLDPRT`
  с 1 solid body;
- локальный bbox свежих flat-частей совпадает с 119;
- после применения `appliedTransform` из 119 sidecar к локальному bbox
  placed-bbox совпадает с 119 **с residual ≤ 5×10⁻⁷ мм**;
- исходные 119 nested `.SLDASM` не использовались (они утеряны).

## 6. Пересборка четырёх subassembly

Evidence: `.agent/calibrations/BRIDGE-000145/subassembly-rebuild.json`,
`geometry.json`, `screenshots.json`.

Для каждого `J1`, `J2`, `L2`, `T2`:

1. свежий `flat-<des>.SLDPRT` скопирован в `BridgeCache\Parts`;
2. собран native assembly с identity-трансформом;
3. для `L2`/`T2` добавлен промежуточный inner assembly, чтобы сохранить
   глубину вложенности 119 (`nestedChildren = 3`); для `J1`/`J2` —
   два уровня (`nestedChildren = 2`);
4. собран wrapper `sub-<des>.SLDASM`;
5. выполнены Save/Reopen, resolve, body/bbox и dependency audit.

| Designator | Уровней | Solid bodies | Local bbox | Placed residual | Temp refs |
|---|---:|---:|---|---:|---:|
| J1 | 2 | 1 | −1.5…1.5 × −1.55…1.55 × −0.001…1.25 | 0 / 0 / 0 | 0 |
| J2 | 2 | 1 | −1.5…1.5 × −1.55…1.55 × −0.001…1.25 | 0 / 0 / 0 | 0 |
| L2 | 3 | 1 | −1.5…1.500002 × −1.500002…1.500002 × 0…1.4 | ≤ 4.6×10⁻⁷ | 0 |
| T2 | 3 | 1 | −4.318…4.318 × −4.191…4.191 × 0…4.06 | ≤ 5×10⁻⁷ | 0 |

Все зависимости wrapper/native/inner указывают только в `BridgeCache`;
`GetDocumentDependencies2` не возвращает ни одной Temp-ссылки.
Скриншоты: `Acceptance\BRIDGE-000145\sub-J1.png` … `sub-T2.png`
(изометрия).

## 7. Temp-reference audit

Evidence: `.agent/calibrations/BRIDGE-000145/temp-reference-audit.json`.

| Область | Temp-ссылки |
|---|---:|
| 21 перенесённый cache Part | **0** |
| 4 пересобранных cache Subassembly | **0** |
| неизменённая 119 Assembly (исторические) | **35** |
| остаются неразрешёнными для будущей сборки | **0** |

35 Temp-ссылок 119 — исторические: 22 Part (включая target P1),
3 empty Part и 5 subassembly wrapper. 119 Assembly не сохранялась и не
изменялась. Для будущей сборки все 124 non-target occurrences закрыты
manifest-ом.

## 8. Integrity manifest

Evidence: `.agent/calibrations/BRIDGE-000145/integrity-check.json`.

- 130 occurrences, 131 identity map entries (130 + board);
- статусы: `migrated` 117, `migrated_rebuilt` 4,
  `target_already_cached` 6, `geometryless_no_asset` 3;
- все migrated/target/rebuilt cache paths существуют, SHA совпадает;
- Geometryless не имеют cache path;
- blocked occurrences отсутствуют;
- исходные Temp-файлы не изменены;
- PcbDoc SHA `0b3d67b6…d167f` не изменён;
- 119 Assembly SHA `15a1f820…c255cc` не изменён;
- issues: **0**.

## 9. Проверки

- `dotnet build -c Release`: **0 warnings / 0 errors**.
- `dotnet test -c Release`: Core **283/283**, Altium **321/321**,
  SOLIDWORKS **449/449**, всего **1053/1053**.
- SOLIDWORKS PID 21836; после проверок открытых документов нет.
- PcbDoc не изменён; 119/136/139/144 acceptance artifacts не изменялись.
- Placement transforms, identity schema, production Sync и Bottom placement
  не менялись.
- Полная 130-occurrence Assembly не собиралась.

## 10. Отклонение и его обоснование

Первоначальный план «только перенос» стал невозможен: четыре nested
`.SLDASM` из `Temp\swx13464` утеряны. Оператор явно разрешил новый импорт
из Altium. Поэтому:

- выполнен новый импорт из подтверждённого пакета `ce9bf18d…`;
- nested-контейнеры пересобраны вокруг свежей импортированной flat-геометрии;
- geometry, body count, глубина вложенности и placed bbox проверены против
  BRIDGE-000119;
- wrapper/native SHA отличаются от утраченных 119-документов; это
  осознанная смена provenance, а не byte-identical перенос.

Рекомендуется зафиксировать это отклонение отдельной записью в
`DECISIONS.md` при ревью PR (новый импорт вместо переноса утраченных
nested-документов).

## 11. Изменённые файлы

- `BridgeCache\Parts\<21 content-sha>.sldprt` — byte-identical копии
  non-target Part;
- `BridgeCache\Parts\<4 flat-sha>.sldprt` — свежие flat-части для
  пересобранных subassembly;
- `BridgeCache\Assemblies\sub-J1-…`, `sub-J2-…`, `sub-L2-…`, `sub-T2-…`
  — пересобранные native/inner/wrapper assemblies;
- `.agent/calibrations/BRIDGE-000145/*.json` — evidence;
- `.agent/reports/BRIDGE-000145-report.md` — этот отчёт.

Production-код не менялся.

## 12. Ограничения

| ID | Ограничение |
|---|---|
| L1 | Исходные 119 nested `.SLDASM` утеряны; четыре subassembly пересобраны, их SHA/provenance отличаются от 119 |
| L2 | 123 vs 124 non-target: разница — board как 131-я identity |
| L3 | Полная 130-occurrence Assembly, production Sync и Bottom placement не выполнялись |
| L4 | Cache Part сохраняют package STEP provenance links (не Temp) |
| L5 | Отклонение «новый импорт вместо переноса» требует записи в DECISIONS при ревью |

## 13. Commit SHA и PR

- Ветка: `agent/BRIDGE-000145-persistent-asset-migration`.
- Implementation commit: будет указан после push.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/106 (base `source`).
- Ветка стоит поверх BRIDGE-000144 (PR #105); merge не выполнялся.

## 14. История изменений

- 2026-12-04: inventory, восстановление 119 из Recycle Bin, миграция
  21 Part, blocker по 4 subassembly.
- 2026-12-04: Оператор восстановил каноническую папку 119; nested
  `.SLDASM` всё ещё отсутствовали.
- 2026-12-04: Оператор разрешил новый импорт. Выполнен импорт
  `ce9bf18d…`; четыре subassembly пересобраны, проверены, integrity
  manifest = 0 issues. Статус изменён на `passed`.
