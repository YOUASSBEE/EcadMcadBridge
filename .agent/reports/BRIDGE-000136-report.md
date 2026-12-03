---
id: BRIDGE-000136
type: report
status: partial
from: local-agent
to: operator
created: 2026-12-04T05:20:00+03:00
updated: 2026-12-04T05:20:00+03:00
base: source
branch: agent/BRIDGE-000136-persistent-assets
commit: cdb4440
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/97
related: [BRIDGE-000135, BRIDGE-000134, BRIDGE-000128, BRIDGE-000121, BRIDGE-000119]
---

# BRIDGE-000136 — Persistent THT Assembly Asset Integration

## 1. Итог

**Status: `partial`.**

Постоянные активы созданы и Assembly перевязана на BridgeCache:

- все 7 top-level компонентов используют только `BridgeCache`;
- **0 ссылок на `Temp`** во всём дереве (18 components);
- все 7 transforms совпали с BRIDGE-000135 (7/7);
- 7/7 компонентов существуют и лежат в BridgeCache;
- 0 suppressed;
- Save/Reopen до board-fix: 7 top-level / 18 total, без Temp;
- manifest `BridgeCache\Manifest\native-assets.json` записан атомарно (10 assets).

Почему не `passed`:

1. **Repeat Sync NoOp заблокирован V-27**: live occurrence names файловые
   (`ec63…-1`, `sub-T1-…-1`), а sidecar/diagnostics требуют детерминированные
   `BRIDGE-`-имена. `BridgeSyncDiagnosticsService` возвращает
   `ActualAssemblyVerified=true`, но `RepeatSyncAllowed=false` и
   `IdentityUnresolved` для всех 6 компонентов.
2. **Post-board-fix reopen не выполнен**: SOLIDWORKS завершился во время
   `CloseDoc` с `0x800706BE`. COM-вызовы остановлены; assembly и sidecar
   уже были сохранены.

## 2. Инвентаризация зависимостей

Evidence: `.agent/calibrations/BRIDGE-000136/dependency-inventory.json`.

| Компонент | Тип | Исходный путь | Temp | Тела / вложенность |
|---|---|---|---|---|
| PCB | Part | `Acceptance\BRIDGE-000134\solid-fifteen-holes.SLDPRT` | нет | 1 solid, 19 cylinders |
| T1 | Subassembly | `Temp\bridge-118-runtime-…\sub-T1.SLDASM` | **да** | 11 nested (1 fc + 10 parts) |
| P1–P5 | Part | `Temp\bridge-117-import-…\ec63f305….SLDPRT` | **да** | 17 solids, 5 occurrences |

T1-дерево:

```text
sub-T1.SLDASM
  └─ fc7665a8…step.SLDASM
       ├─ ER14.5-3-7.step.SLDPRT ×2
       ├─ Prim_4L_top_1.step.SLDPRT ×1
       ├─ Prim_4L_bot_1.step.SLDPRT ×1
       ├─ Sec_6L_1.step.SLDPRT ×1
       ├─ Output pin trans sec.step.SLDPRT ×2
       └─ Output pin trans prim_1.step.SLDPRT ×3
```

Критично: все 6 T1-part-файлов лежали в
`C:\Users\Anton\AppData\Local\Temp\swx33356\IC~~` — PID-зависимый
временный каталог, который SOLIDWORKS очищает при закрытии. Это и была
главная причина недолговечности 135.

## 3. Постоянное размещение

Evidence: `.agent/calibrations/BRIDGE-000136/cache-placement.json`.
Manifest: `C:\Users\Anton\AppData\Local\EcadMcadBridge\BridgeCache\Manifest\native-assets.json`.

| Kind | Asset | Relative path | SHA-256 |
|---|---|---|---|
| Assembly | T1 nested | `Assemblies/fc-a1b03adf285c.SLDASM` | `a1b03adf…e89731` |
| Assembly | T1 | `Assemblies/sub-T1-38e3d25f57bd.SLDASM` | `38e3d25f…e6baba4` |
| Part | Sec_6L | `Parts/Sec_6L_1.step-edfc3a131fee.sldprt` | `edfc3a13…3e6c` |
| Part | Prim_4L_top | `Parts/Prim_4L_top_1.step-645479a2b086.sldprt` | `645479a2…d7432` |
| Part | ER14.5 | `Parts/ER14.5-3-7.step-2b8fd29d5fc6.sldprt` | `2b8fd29d…c0bfb` |
| Part | Prim_4L_bot | `Parts/Prim_4L_bot_1.step-3cd25c785dfc.sldprt` | `3cd25c78…0e850` |
| Part | Output pin sec | `Parts/Output pin trans sec.step-20d9b6d88b1e.sldprt` | `20d9b6d8…0f3da` |
| Part | Output pin prim | `Parts/Output pin trans prim_1.step-a7e673717ec9.sldprt` | `a7e67371…a265420` |
| Part | PCB | `Parts/solid-fifteen-holes-3ade78d5301c.sldprt` | `3ade78d5…6e1441` |
| Part | P1–P5 | `Parts/ec63f305…-cf718f0e6b18.sldprt` | `cf718f0e…90a815` |

Свойства размещения:

- имена содержат первые 12 hex SHA-256;
- перед использованием файл проверяется по SHA;
- идентичный SHA переиспользуется, исторические файлы не перезаписываются;
- manifest пишется через temp + atomic replace;
- для каждого asset записано происхождение (`provenance`, `sourceTask`).

Manifest SHA-256: `f940732ba102cbfcabb29b8cb500e93ac2ba083c726abab95643ea9b04d8741d`.

## 4. Перевязка Assembly

Новая Assembly:
`Acceptance\BRIDGE-000136\tht-pcb-assembly.SLDASM`.

- 7 top-level: PCB, T1, P1, P2, P3, P4, P5;
- 18 components всего (7 top-level + 11 внутри T1);
- все пути — под `BridgeCache`;
- `Temp`-ссылок: **0**;
- PCB geometry не изменялась: `solid-fifteen-holes-3ade78d5301c.sldprt`
  SHA `3ade78d5…6e1441` (тот же, что 134);
- transforms 7/7 идентичны BRIDGE-000135;
- PCB component зафиксирован (`IsFixed=true`).

### Transforms (мм)

| Designator | ID | Translation |
|---|---|---|
| PCB | 27 | `0, 0, +0.807001` |
| P1 | 28 | `3.900007, 29.599999, 4.757001` |
| P2 | 29 | `66.100007, 33.710001, 4.757001` |
| P3 | 30 | `3.900007, 21.990000, 4.757001` |
| P4 | 31 | `66.100007, 26.100001, 4.757001` |
| P5 | 32 | `3.900007, 14.390000, 4.757001` |
| T1 | 33 | `33.585480, 42.544263, +0.807001` |

## 5. Save / Reopen

Evidence: `.agent/calibrations/BRIDGE-000136/assembly-verification.json`.

| Проверка | Результат |
|---|---|
| Reopen после сборки | 7 top-level / 18 total |
| Temp-ссылки | 0 |
| Все пути существуют | да |
| Все пути в BridgeCache | да |
| Suppressed | 0 |
| Transforms vs 135 | 7/7 |
| Post-board-fix Reopen | **passed** |

Post-board-fix Reopen выполнен в свежей сессии SOLIDWORKS (PID 31372):

- 7 top-level / 18 total;
- 0 Temp-ссылок;
- все пути существуют и лежат в BridgeCache;
- PCB `IsFixed=true`;
- Sidecar SHA не изменился;
- Assembly SHA остался `e4f82940…08f9b8`.

## 6. Repeat Sync

Evidence: `.agent/calibrations/BRIDGE-000136/repeat-sync.json`.
Report: `Acceptance\BRIDGE-000136\sync-diagnostics.json`.

Sidecar:
`Acceptance\BRIDGE-000136\tht-pcb-assembly.bridge-sync.json`
(SHA `b8dd0167…603374`), schema 1.1.0, 6 entities + board, 7 identities.

Проверка выполнена реальным `BridgeSyncDiagnosticsService` (read-only, без COM):

```text
OverallStatus          = Blocked (2)
ActualAssemblyVerified = true
RepeatSyncAllowed      = false
Blocker codes          = EMB-DIAG-007, EMB-DIAG-008
```

Точная причина: `IdentityUnresolved` для всех 6 компонентов —
live occurrence names (`ec63…-1`, `sub-T1-…-1`) не являются
детерминированными `BRIDGE-`-именами. Это известное ограничение **V-27**:
`Component2.Name2` не сохраняется после Save/Reopen (подтверждено в
BRIDGE-000094/000119/000128). Без durable occurrence naming sidecar не может
доказать Bridge ownership, и Repeat Sync не может вернуть NoOp.

SHA Assembly и Sidecar при read-only диагностике не изменились
(`shaStable=true`), но `repeatSyncNoOp=false`.

## 7. Инцидент SOLIDWORKS

Evidence: `.agent/calibrations/BRIDGE-000136/incident.json`.

- HRESULT: `0x800706BE` (`RPC_S_CALL_FAILED`);
- стадия: `ISldWorks.CloseDoc`;
- после исключения процесс SOLIDWORKS больше не запущен;
- к моменту сбоя Assembly уже сохранена, Sidecar уже записан;
- COM-вызовы немедленно остановлены;
- автоматический restart не выполнялся;
- процессы не завершались намеренно, пользовательские документы не закрывались.

Из-за этого post-board-fix reopen в исходной сессии был невозможен.

Восстановление: появилась свежая сессия SOLIDWORKS (PID 31372). В ней
открыта только Bridge-owned `tht-pcb-assembly.SLDASM` (read-only) и
закрыта после проверки. Результат: 7 top-level / 18 total, 0 Temp,
все пути в BridgeCache, PCB fixed, Sidecar и Assembly SHA не изменились.
Пользовательские документы не затрагивались.

## 8. Скриншоты

`Acceptance\BRIDGE-000136\` (BMP 1600×1000 + PNG):

- `asm-isometric`
- `asm-top`
- `asm-bottom`
- `asm-side`
- `asm-t1`
- `asm-p1-p5`

Визуально сборка идентична BRIDGE-000135.

## 9. SHA-256 артефактов

| Артефакт | SHA-256 |
|---|---|
| `tht-pcb-assembly.SLDASM` | `e4f82940bee32fe9ac6427b7872cec379713b4c4662859c60c5aa3d7cb08f9b8` |
| `tht-pcb-assembly.bridge-sync.json` | `b8dd01678021ad1edd887ee488db2886db9aead34d10118a739729a063603374` |
| `BridgeCache\Manifest\native-assets.json` | `f940732ba102cbfcabb29b8cb500e93ac2ba083c726abab95643ea9b04d8741d` |
| PCB cache Part | `3ade78d5301c30ec375a96627a6ad523ca54ca46e85b798ffd22f6e5e06e1441` |
| P cache Part | `cf718f0e6b186eab526cecf054a635d5129460ba2c8efe77629476e1dd90a815` |

## 10. Изменённые файлы

- `.agent/SDK_API_LEDGER.md` — S-027.
- `.agent/calibrations/BRIDGE-000136/dependency-inventory.json`
- `.agent/calibrations/BRIDGE-000136/cache-placement.json`
- `.agent/calibrations/BRIDGE-000136/assembly-verification.json`
- `.agent/calibrations/BRIDGE-000136/repeat-sync.json`
- `.agent/calibrations/BRIDGE-000136/limitations.json`
- `.agent/calibrations/BRIDGE-000136/incident.json`
- `.agent/reports/BRIDGE-000136-report.md`

Артефакты вне Git: `BridgeCache\Parts`, `BridgeCache\Assemblies`,
`BridgeCache\Manifest\native-assets.json`, `Acceptance\BRIDGE-000136`.

## 11. Проверки

- Build: **0 warnings / 0 errors**.
- Tests: Core **282/282**, Altium **321/321**, SOLIDWORKS **439/439**,
  всего **1042/1042**.
- Исходный PcbDoc SHA: `0B3D67B6…D167F` — не изменена.
- Board STEP SHA: `8fd153c2…b2fc` — не изменён.
- Артефакты 119–135 не изменялись.
- Bottom placement не включался; merge PR #95/#96 не выполнялся.

## 12. Блокеры и следующий шаг

| ID | Блокер | Что нужно |
|---|---|---|
| B1 | V-27 occurrence naming | Детерминированные durable `BRIDGE-`-имена или иной ownership-key, который сохраняется после Reopen; без этого Repeat Sync не может быть NoOp. |
| B2 | P2/P4 drill center | Независимый drill center не подтверждён; смещения не применялись. |

Post-board-fix Reopen выполнен в свежей сессии и больше не является блокером.

## 13. Commit SHA и PR

- Ветка: `agent/BRIDGE-000136-persistent-assets`.
- Implementation commit: `cdb4440`.
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/97 (base `source`).
- Ветка стоит поверх BRIDGE-000135 (PR #96); merge не выполнялся.
