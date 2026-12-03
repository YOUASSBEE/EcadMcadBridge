---
id: BRIDGE-000142
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-04T13:00:00+03:00
updated: 2026-12-04T13:00:00+03:00
base: source
branch: agent/BRIDGE-000142-full-devboard-audit
commit: f049662
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/103
related: [BRIDGE-000141, BRIDGE-000140, BRIDGE-000139, BRIDGE-000138, BRIDGE-000119]
---

# BRIDGE-000142 — Full Dev_board Visual Placement Audit

## 1. Итог

**Status: `blocked`.**

Полная 130-occurrence Assembly BRIDGE-000142 **не создана**. Попытка
применить исправленные 136/140 transforms к 119-based копии упала на
`IComponent2.SetTransformAndSolve3` с **RPC_E_SERVERFAULT (0x80010105)**.
COM-вызовы немедленно остановлены; `Save3` не выполнялся. Файл 142 на
диске остаётся байт-в-байт копией 119.

## 2. Preflight

Evidence: `.agent/calibrations/BRIDGE-000142/preflight.json`.

- HEAD `a15e418`, ветка `agent/BRIDGE-000141-t1-geometry`;
- интеграционная база — BRIDGE-000141 (PR #102), включает 138/139/140/141;
- PR #95–#102 остаются открытыми и не считаются merged;
- SOLIDWORKS PID 31372, `Responding=True`;
- 119 source: 130 entities + board, 131 identities, SHA `15a1f820…c255cc`;
  P1–P5 Z `−3.14299854`, T1 Z `−1.9675983` (pre-121 signed);
- 136 source: 6 entities + board, 7 identities; P1–P5 Z `4.7570009`,
  T1 Z `0.80700118` (persistent BridgeCache).

### План

1. Скопировать 119 `.SLDASM`/sidecar в `Acceptance\BRIDGE-000142`.
2. Заменить 7 references на 136 BridgeCache assets (PCB, P1–P5, T1).
3. Применить 136/140 transforms (X/Y/rotation сохранены, Z исправлен).
4. Остальные 123 оставить 119 transforms/native cache.
5. Save/Reopen, identity audit, visual/geometric audit, Repeat Sync NoOp.

## 3. Инцидент

Evidence: `.agent/calibrations/BRIDGE-000142/incident.json`.

```text
IComponent2.SetTransformAndSolve3 -> RPC_E_SERVERFAULT (0x80010105)
```

- ошибка возникла при применении исправленного transform к одному из
  7 компонентов 119-based копии;
- `Save3` не вызывался;
- 142 `.SLDASM` SHA `15a1f820…c255cc` = SHA 119 (изменения не сохранены);
- 142 sidecar — копия 119 sidecar с обновлённым `assemblyFileName`;
- процесс SOLIDWORKS остаётся запущенным/отвечающим; повторных COM-вызовов
  не было; документы не закрывались; процесс не перезапускался.

## 4. Blockers

Evidence: `.agent/calibrations/BRIDGE-000142/blockers.json`.

| ID | Область | Что нужно |
|---|---|---|
| B1 | CAD | `SetTransformAndSolve3` вернул `RPC_E_SERVERFAULT` на полной 119-based копии. Нужна свежая сессия SOLIDWORKS и безопасная последовательность: transform до `ReplaceReference`, либо `Transform2` после resolve нового reference, либо сборка 7 компонентов в новой Assembly. |
| B2 | persistent assets | 123 non-target occurrence всё ещё ссылаются на Temp `bridge-117-import`/`bridge-118-runtime`, не на BridgeCache. Полный persistent copy 130 assets не сделан. |
| B3 | placement | 119 transforms P1–P5/T1 — pre-121 signed (Z −3.143/−1.968); исправленные 136/140 (Z 4.757/0.807) не удалось сохранить в новой полной сборке. |
| B4 | acceptance | 130/131 identity audit, visual/geometric audit, Save/Reopen, Repeat Sync, screenshots не выполнены на persisted 142. |

## 5. Что не выполнялось

- 142 Assembly не сохранена (файл = 119 copy).
- 130 logical occurrences / 122 Part / 5 Subassembly / 3 Geometryless /
  112 Top / 18 Bottom не проверены в 142.
- GetID/sidecar identity audit 131 не выполнен.
- Геометрический аудит 127 geometric occurrences не выполнен.
- Isometric/Top/Bottom/Side/T1/P1–P5/edge screenshots 142 не сделаны.
- Save/Reopen, Repeat Sync NoOp, SHA before/after не проверены.
- Исходный PcbDoc и старые 119/136/139 не изменялись.
- Bottom placement не активировался.

## 6. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **283/283**, Altium **321/321**, SOLIDWORKS **449/449**,
  всего **1053/1053**.
- Исходный PcbDoc SHA `0B3D67B6…D167F` — не изменена.
- 142 `.SLDASM` SHA = 119 `15a1f820…c255cc` (no save).
- 119/136/139/140/141 артефакты не изменялись.

## 7. Следующий шаг

1. Оператор запускает свежую сессию SOLIDWORKS (PID 31372 мог быть
   повреждён RPC).
2. Повторить 142 build с безопасной последовательностью:
   - открыть 119 copy;
   - **сначала** применить transforms к 7 компонентам;
   - затем `ReplaceReference` на 136 cache;
   - либо собрать 7 компонентов в новой Assembly через `AddComponents3`
     и объединить с остальными 123;
   - после каждого шага проверять `Responding`/readback, не делать
     массовых операций.
3. Для полного persistence скопировать 123 native parts/subassemblies в
   BridgeCache и заменить references (отдельный шаг, не смешивать с
   transform fix).
4. Затем 130/131 identity, visual/geometric audit, Save/Reopen,
   Repeat Sync NoOp.

## 8. Commit SHA и PR

- Ветка: `agent/BRIDGE-000142-full-devboard-audit`.
- Implementation commit: `f049662`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/103 (base `source`).
- Ветка стоит поверх BRIDGE-000141 (PR #102); merge не выполнялся.
