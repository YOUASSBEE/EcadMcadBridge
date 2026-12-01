---
id: BRIDGE-000097
type: report
status: blocked
from: local-agent
to: operator
created: 2026-12-01T22:10:00+03:00
updated: 2026-12-01T22:10:00+03:00
base: source
branch: agent/BRIDGE-000097-step-import-hang-recovery
commit: d655858acb2a29876e76f9e94440ee630348eb62
pr: https://github.com/YOUASSBEE/EcadMcadBridge/pull/60
related: [BRIDGE-000096, BRIDGE-000095, BRIDGE-000094, BRIDGE-000093]
---

# BRIDGE-000097 вЂ” STEP import hang isolation and recovery

## 1. РС‚РѕРі

**Passed = false.** РџСЂРёС‡РёРЅР° Р·Р°РІРёСЃР°РЅРёСЏ СЃС‚Р°С‚РёС‡РµСЃРєРё РЅРµ СѓСЃС‚Р°РЅРѕРІР»РµРЅР°, runtime-РїСЂРѕРІРµСЂРєР° РЅРµРІРѕР·РјРѕР¶РЅР°:
СЌРєР·РµРјРїР»СЏСЂ SOLIDWORKS PID 10608 РѕСЃС‚Р°С‘С‚СЃСЏ РЅРµРѕС‚Р·С‹РІС‡РёРІС‹Рј, Р°РІС‚РѕРјР°С‚РёС‡РµСЃРєРѕРµ Р·Р°РІРµСЂС€РµРЅРёРµ Р·Р°РїСЂРµС‰РµРЅРѕ.

РЎРґРµР»Р°РЅРѕ:

1. **Preflight** Р·Р°С„РёРєСЃРёСЂРѕРІР°РЅ: HEAD, PR #59, СЃРѕСЃС‚РѕСЏРЅРёРµ РїСЂРѕС†РµСЃСЃР°, РґРѕСЃС‚СѓРїРЅРѕСЃС‚СЊ COM, С†РµР»РѕСЃС‚РЅРѕСЃС‚СЊ
   РїР°РєРµС‚Р°, СЃРѕРїРѕСЃС‚Р°РІР»РµРЅРёРµ 105 assets СЃ Р¶СѓСЂРЅР°Р»РѕРј РїСЂРµРґС‹РґСѓС‰РµРіРѕ РёРјРїРѕСЂС‚Р°.
2. **РџСЂРѕР±Р»РµРјРЅС‹Р№ asset РёР·РѕР»РёСЂРѕРІР°РЅ:** СЌС‚Рѕ 89-Р№ РїРѕ РґРµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅРѕРјСѓ РїРѕСЂСЏРґРєСѓ РёРјРїРѕСЂС‚Р°
   `d204a619fc07вЂ¦step` (`altium:component:OBHJKVFK`, BodyOrdinal 0), 57 986 Р±Р°Р№С‚.
3. **РЎС‚Р°С‚РёС‡РµСЃРєРёР№ Р°РЅР°Р»РёР· 105/105 STEP assets** СЂРµР°Р»РёР·РѕРІР°РЅ РІ РїСЂРѕРґСѓРєС‚Рµ
   (`StepAssetDiagnostics`) Рё РІС‹РїРѕР»РЅРµРЅ: РЅРё РѕРґРёРЅ asset РЅРµ РёРјРµРµС‚ СЃС‚СЂСѓРєС‚СѓСЂРЅС‹С… РґРµС„РµРєС‚РѕРІ; РїСЂРѕР±Р»РµРјРЅС‹Р№
   С„Р°Р№Р» СЃС‚СЂСѓРєС‚СѓСЂРЅРѕ РѕР±С‹С‡РµРЅ.
4. **Guard РІСЂРµРјРµРЅРё/СЃРѕСЃС‚РѕСЏРЅРёСЏ COM** СЂРµР°Р»РёР·РѕРІР°РЅ (`BridgeComCallGuard`) Рё РїРѕРґРєР»СЋС‡С‘РЅ Рє С†РёРєР»Сѓ РёРјРїРѕСЂС‚Р°:
   РєР»Р°СЃСЃРёС„РёРєР°С†РёСЏ Slow / RpcUnavailable / Unresponsive, РѕСЃС‚Р°РЅРѕРІРєР° РІСЃРµС… РїРѕСЃР»РµРґСѓСЋС‰РёС… COM-РІС‹Р·РѕРІРѕРІ,
   РѕС‚РєР°Р· РѕС‚ cleanup С‡РµСЂРµР· РїРѕС‚РµСЂСЏРЅРЅРѕРµ СЃРѕРµРґРёРЅРµРЅРёРµ, Р±РµР· Thread.Abort Рё Р±РµР· Р·Р°РІРµСЂС€РµРЅРёСЏ РїСЂРѕС†РµСЃСЃР°.
5. **РўРµСЃС‚С‹:** 13 РЅРѕРІС‹С… unit-С‚РµСЃС‚РѕРІ; РїРѕР»РЅС‹Р№ РїСЂРѕРіРѕРЅ вЂ” 948 РїСЂРѕР№РґРµРЅРѕ, 0 РЅРµ РїСЂРѕР№РґРµРЅРѕ.

РќРµ СЃРґРµР»Р°РЅРѕ (Р·Р°Р±Р»РѕРєРёСЂРѕРІР°РЅРѕ):

6. РР·РѕР»РёСЂРѕРІР°РЅРЅРѕРµ runtime-РІРѕСЃРїСЂРѕРёР·РІРµРґРµРЅРёРµ (РїСЂРѕР±Р»РµРјРЅС‹Р№ STEP + РєРѕРЅС‚СЂРѕР»СЊРЅС‹Рµ) вЂ” Р·Р°РїСЂРµС‰РµРЅРѕ preflight.
7. РџРѕР»РЅС‹Р№ runtime acceptance BRIDGE-000096 (105/105 STEP, 371 occurrence, Save/Reopen, NoOp).
8. РџСЂРёС‡РёРЅР° Р·Р°РІРёСЃР°РЅРёСЏ РІ СЏРґСЂРµ SOLIDWORKS РЅРµ РґРѕРєР°Р·Р°РЅР°; pipeline-РёСЃРїСЂР°РІР»РµРЅРёРµ РёРјРїРѕСЂС‚Р° РЅРµ РІРІРѕРґРёР»РѕСЃСЊ
   (РїРѕ СѓСЃР»РѕРІРёСЋ Р·Р°РґР°С‡Рё вЂ” С‚РѕР»СЊРєРѕ РїРѕСЃР»Рµ СѓСЃС‚Р°РЅРѕРІР»РµРЅРёСЏ РїСЂРёС‡РёРЅС‹).

## 2. Preflight

| РџСЂРѕРІРµСЂРєР° | Р РµР·СѓР»СЊС‚Р°С‚ |
|---|---|
| Git HEAD | `d655858acb2a29876e76f9e94440ee630348eb62` (РІРµС‚РєР° `agent/BRIDGE-000096вЂ¦`, РґРµСЂРµРІРѕ Р±РµР· РёР·РјРµРЅРµРЅРёР№) |
| PR #59 | `open`, base `source`, head `d655858aвЂ¦`, РЅРµ СЃРјРµСЂР¶РµРЅ |
| РќРѕРІР°СЏ РІРµС‚РєР° | `agent/BRIDGE-000097-step-import-hang-recovery` РѕС‚ `d655858` |
| PID 10608 | Р¶РёРІ; `Responding=False`; CPU 20 378 в†’ 20 438 c Р·Р° 30 c (+60 c, ~2 СЏРґСЂР°); WS 11.4 Р“Р‘; 88 РїРѕС‚РѕРєРѕРІ |
| Р—Р°РіРѕР»РѕРІРѕРє РѕРєРЅР° | `BRIDGE-000092-owned.SLDASM`-СЃРµСЃСЃРёСЏ, Р°РєС‚РёРІРЅС‹Р№ РґРѕРєСѓРјРµРЅС‚ `2bc28fe489174b41b095312b546a535b.SLDPRT` |
| COM-РґРѕСЃС‚СѓРїРЅРѕСЃС‚СЊ | **РЅРµ РѕС‚РІРµС‡Р°РµС‚**: РѕРіСЂР°РЅРёС‡РµРЅРЅС‹Р№ probe (20 c, РѕС‚РґРµР»СЊРЅС‹Р№ РєР»РёРµРЅС‚СЃРєРёР№ РїСЂРѕС†РµСЃСЃ) РЅРµ Р·Р°РІРµСЂС€РёР» РЅРё РѕРґРЅРѕРіРѕ РІС‹Р·РѕРІР°; РѕСЃС‚Р°РЅРѕРІР»РµРЅ С‚РѕР»СЊРєРѕ РєР»РёРµРЅС‚, SOLIDWORKS РЅРµ Р·Р°С‚СЂРѕРЅСѓС‚ |
| РћС‚РєСЂС‹С‚С‹Рµ РґРѕРєСѓРјРµРЅС‚С‹ | РїРµСЂРµС‡РёСЃР»РёС‚СЊ РЅРµР»СЊР·СЏ Р±РµР· COM; РїРѕ Р¶СѓСЂРЅР°Р»Сѓ РїРѕСЃР»РµРґРЅРµР№ СЃРµСЃСЃРёРё вЂ” СЃР±РѕСЂРєР° + РґРµС‚Р°Р»Рё, Р·Р°РіСЂСѓР¶РµРЅРЅС‹Рµ РёРјРїРѕСЂС‚РѕРј |
| РџРѕР»СЊР·РѕРІР°С‚РµР»СЊСЃРєРёРµ РґРѕРєСѓРјРµРЅС‚С‹ | РЅРµ РІС‹СЏРІР»РµРЅС‹ РІ СЌС‚РѕР№ СЃРµСЃСЃРёРё; РїСЂРѕРІРµСЂРёС‚СЊ Р±РµР· COM РЅРµРІРѕР·РјРѕР¶РЅРѕ вЂ” СЃС‡РёС‚Р°С‚СЊ РЅРµРїРѕРґС‚РІРµСЂР¶РґС‘РЅРЅС‹Рј |
| Р¦РµР»РѕСЃС‚РЅРѕСЃС‚СЊ РїР°РєРµС‚Р° | `checksums.sha256`: 110 С„Р°Р№Р»РѕРІ, 0 РЅРµСЃРѕРІРїР°РґРµРЅРёР№ (105 body STEP + 1 board STEP + 4 metadata) |
| РџР°РєРµС‚ | `1ef17806-a69c-48cc-9140-ada6cc556c2d`, 105 СѓРЅРёРєР°Р»СЊРЅС‹С… STEP assets |

РџРѕ РїСЂР°РІРёР»Сѓ В§1 Р·Р°РґР°С‡Рё runtime-С‡Р°СЃС‚СЊ РѕСЃС‚Р°РЅРѕРІР»РµРЅР°: РїРѕРґРєР»СЋС‡РµРЅРёРµ Рє PID 10608 РґР»СЏ Р»СЋР±С‹С… РѕРїРµСЂР°С†РёР№ РЅРµ
РІС‹РїРѕР»РЅСЏР»РѕСЃСЊ, РІС‚РѕСЂРѕР№ СЌРєР·РµРјРїР»СЏСЂ SOLIDWORKS РЅРµ Р·Р°РїСѓСЃРєР°Р»СЃСЏ, РїРѕР»СЊР·РѕРІР°С‚РµР»СЊСЃРєРёРµ РґРѕРєСѓРјРµРЅС‚С‹ РЅРµ
Р·Р°РєСЂС‹РІР°Р»РёСЃСЊ, РїСЂРѕС†РµСЃСЃ РЅРµ Р·Р°РІРµСЂС€Р°Р»СЃСЏ.

## 3. РЎРѕРїРѕСЃС‚Р°РІР»РµРЅРёРµ СЃ Р¶СѓСЂРЅР°Р»РѕРј РїСЂРµРґС‹РґСѓС‰РµРіРѕ РёРјРїРѕСЂС‚Р°

РРјРїРѕСЂС‚ РёРґС‘С‚ РїРѕСЃР»РµРґРѕРІР°С‚РµР»СЊРЅРѕ РїРѕ `SolidWorksImportPlan.Assets` (Р°Р»С„Р°РІРёС‚РЅС‹Р№ РїРѕСЂСЏРґРѕРє asset path) Рё
СЃРѕС…СЂР°РЅСЏРµС‚ РЅР°С‚РёРІРЅС‹Р№ Part СЃСЂР°Р·Сѓ РїРѕСЃР»Рµ РєР°Р¶РґРѕРіРѕ asset (`SaveAs3`).

- Р’ РєР°С‚Р°Р»РѕРіРµ `вЂ¦\bridge-096-runtime\owned\apply1\native` вЂ” **88** РіРѕС‚РѕРІС‹С… `.SLDPRT`
  (РїРѕСЃР»РµРґРЅРёР№ `d14f2b44вЂ¦` РІ 19:28:11) Рё РґРІР° СЂР°Р±РѕС‡РёС… С„Р°Р№Р»Р° SOLIDWORKS (`.bridge-temp`,
  `.bridge-verify`) СЃ С‚РѕР№ Р¶Рµ РјРµС‚РєРѕР№ 19:28:11;
- РІ РїРѕСЂСЏРґРєРµ РёРјРїРѕСЂС‚Р° РѕС‚СЃСѓС‚СЃС‚РІСѓСЋС‚ **17** assets, РЅР°С‡РёРЅР°СЏ СЃ РёРЅРґРµРєСЃР° **89**;
- СЃР»РµРґРѕРІР°С‚РµР»СЊРЅРѕ 89-Р№ asset (`d204a619fc07вЂ¦`) Р±С‹Р» РІ СЂР°Р±РѕС‚Рµ РІ РјРѕРјРµРЅС‚ Р·Р°РІРёСЃР°РЅРёСЏ; СЃР»РµРґСѓСЋС‰РёРµ 16 РЅРµ
  РЅР°С‡РёРЅР°Р»РёСЃСЊ.

## 4. Inventory 105 STEP assets

РЎС‚РѕР»Р±С†С‹: РёРЅРґРµРєСЃ РёРјРїРѕСЂС‚Р°; asset (SHA-256 = package asset ID, РѕРЅ Р¶Рµ РёРјСЏ С„Р°Р№Р»Р°); ComponentId/BodyOrdinal;
СЂР°Р·РјРµСЂ, Р±Р°Р№С‚; С‡РёСЃР»Рѕ solid bodies; С‡РёСЃР»Рѕ РіСЂР°РЅРµР№; РјРёРЅРёРјР°Р»СЊРЅРѕРµ С‡РёСЃР»Рѕ СЂС‘Р±РµСЂ РІ loop; bounding box, РјРј;
СЃС‚СЂСѓРєС‚СѓСЂРЅР°СЏ РїСЂРѕРІРµСЂРєР°; СЃС‚Р°С‚СѓСЃ РёРјРїРѕСЂС‚Р°.

| # | asset (SHA-256) | ComponentId/Body | size | solids | faces | minLoop | bbox (mm) | check | import |
|---|---|---|---|---|---|---|---|---|---|
| 1 | `00059ae0f4387af04622251968f8b58b0cd17ba598fc6cb4861658ea1284e816.step` | FUICPQQY/0 | 137902 | 3 | 30 | 1 | 13.65x13.65x0 | ok | imported |
| 2 | `02f8c743f86a7f9a7793d73aafdfe1e253682a829fdfdb43d7f7d3cfbf50f7e8.step` | TEVQFRYE/0 | 118220 | 1 | 81 | 4 | 2x1.6x0 | ok | imported |
| 3 | `098ac8f949f6119491f42b93cb5218171d7569521cc9378dc805371bd415178e.step` | DPXWBNHQ/0 | 162282 | 1 | 108 | 1 | 3.3x3.3x0 | ok | imported |
| 4 | `0c4f281e134bf39212639fe2cb8b4b229dc17c51f8d3127d3ddb072e104029a0.step` | MCBYRAWJ/2 | 11041 | 1 | 6 | 4 | 0.55x0.55x0 | ok | imported |
| 5 | `0e90fca95a6d118b8aa9bd3337ef88ab80faf8c7cd45e6d94d2123679a56c0d7.step` | TGLUWCAT/0 | 78221 | 2 | 46 | 4 | 7.038x6.657x0 | ok | imported |
| 6 | `0f8f5b230b4b44299316c01f0f328ab421131ce39bdab27df3305747100dc0f0.step` | KDBSOKNL/0 | 178819 | 1 | 126 | 1 | 5.89x4.9x0 | ok | imported |
| 7 | `0fee05c71aa282ee93644927d33f8434121733429d4aaaa67a02999ead6fb99a.step` | MCBYRAWJ/1 | 11041 | 1 | 6 | 4 | 0.25x0.55x0 | ok | imported |
| 8 | `12635bc0c616a0904c63a17a0064981c86be6a421bf7168aebcb0947c735a6bf.step` | DHQMVUPF/0,GNVMTGUO/0,HJMPAXYB/0,HKCHQBPH/0,NIDHYBMW/0,OSWSSKBQ/0,QEELPDKL/0,SRJMGKUY/0,UIHDIVTH/0,XOWXSPWG/0,YODNLLCF/0 | 142343 | 3 | 46 | 3 | 5.1x2.7x0 | ok | imported |
| 9 | `14985369830360806d5c03e777d10ff0d07e6b50c486b9a5e7c230e62099b555.step` | BPTSQNRV/0 | 3142394 | 1 | 582 | 2 | 40x3.3x0 | ok | imported |
| 10 | `16fa85c25a625f8e044d095f490b17c1d6201025239283a4b7b11835245b67ce.step` | YVYXDRIQ/0 | 178819 | 1 | 126 | 1 | 5.89x4.9x0 | ok | imported |
| 11 | `1774c360ecbb194a3a303acea3c08a20ddc12c75b8c58a5f9f8747fdde87f1c8.step` | AGWROKEK/0,APEPRDNE/0,ATQUDVIP/0,BIEQVCBP/0,BLMVSLKS/0,BMMLHPTN/0,BQNQWJNT/0,DELOFYXR/0,DHBMXIQR/0,DNWKIGTR/0,DRAKEBNV/0,DXUHXXOK/0,EAAODJMF/0,EKPYEUXP/0,ERQNGETQ/0,ETGKMBYY/0,FFMAYXML/0,FXBRNBSM/0,FYDSIGEA/0,FYUPQFHN/0,GXIVWSNM/0,GXTFISIF/0,HAQEUMRU/0,HGLNDQUI/0,HKAJYSQA/0,HNEMFWRX/0,IDKCRMON/0,IGKSPHSQ/0,ILFTOTJA/0,IOTVMDGQ/0,ITQELXGF/0,IYEQSMGN/0,JAQJMVPW/0,JIMFYPQN/0,KAAUVYXJ/0,KIEGIMLA/0,KLACVERJ/0,KMBYOQKY/0,KNRIYPGV/0,KOLIHTJE/0,KUBAIMWC/0,KXVHKOBS/0,LBBGUDBY/0,MATUNHII/0,MIBAUEVB/0,MVWLRUTO/0,NDKHYKBY/0,OEXCEIGW/0,OFXKSXAR/0,OQDQPCKO/0,OUWXYMTA/0,OWMSJYNC/0,PJMILWKA/0,POKIDJET/0,PXFHJJAU/0,QLPCRREP/0,QVPCHWLE/0,TBRLMENQ/0,TTOCNBIP/0,VKQULCUB/0,VPSQXELC/0,VQFKKEFK/0,VSYGSNHF/0,WILOBMGT/0,WMGBCHBQ/0,XHHXNLWC/0,XICSKKNW/0,XUFQDPTS/0,XUOLGLJE/0,YHNCQMGC/0,YQVTAYWL/0 | 71378 | 3 | 22 | 4 | 1.535x0.825x0 | ok | imported |
| 12 | `17963a117bee1f09be785941e1df9f0e334eb32080cea76be7e3f4dfe3799fdd.step` | HBGQANOC/0 | 1190935 | 1 | 678 | 4 | 61.173x97.388x0 | ok | imported |
| 13 | `17b7498fda6b5509a7a2a0d63090faf388cfaddfe6bbb99f387e426656036166.step` | VVFRNNBY/0 | 101721 | 4 | 63 | 3 | 1.6x0.8x0 | ok | imported |
| 14 | `183634a3b679c76dd655138cb5f248a14c31184c401587250b081c7e5d384a7e.step` | GHOTXEMX/0 | 39432 | 2 | 28 | 3 | 0.8x1x0 | ok | imported |
| 15 | `18ba18573afb30023df5bf965a2ca3a269cf71f3872bb132dfa683276f51ef1a.step` | JCPOOOYL/0,OXJLXQJB/0 | 118262 | 2 | 10 | 1 | 24x24x0 | ok | imported |
| 16 | `1c0d478ff6ebe58658a1a94d9d8b3c881817b25782d1a080d5180efc6b876abd.step` | VJTBMURH/0 | 19669158 | 395 | 8337 | 2 | 85.731x74.664x0 | ok | imported |
| 17 | `1c8b8e3ea16a7fca0101029d3a33903dfb7456eceb5eb97ce7a515456add8df1.step` | LNFIIFTW/0 | 101721 | 4 | 63 | 3 | 1.6x0.8x0 | ok | imported |
| 18 | `1df8a87a5de3c7345da87f16764375a760135408556326faac1c30ad328608b1.step` | MMPLNFTO/0,OTCLVVUU/0,YUDHQQOI/0 | 142222 | 3 | 46 | 3 | 1.575x0.825x0 | ok | imported |
| 19 | `1ec0b6aeac2c04a2a61e4c0b2233d8ce583c2ecf1f73e1ce8a5cfa50df3757db.step` | DEYKSJDE/0 | 44667 | 2 | 10 | 1 | 9x12x0 | ok | imported |
| 20 | `20ac2a63903a92681fb4d223497d1569eabead7fdb3b395b7e0d7752c55c84bb.step` | ATWDIQAE/0 | 1742414 | 1 | 1191 | 2 | 17.785x8.75x0 | ok | imported |
| 21 | `225c71310cace655d7c982b61d19a507b962482c35e11ac99431a6f14cb8ce45.step` | SPJRCPYP/0 | 71698 | 3 | 22 | 4 | 5.086x2.775x0 | ok | imported |
| 22 | `241948e828e248b813c10fc1eda963599891e8db5d55b2978baa22c5a3d3b178.step` | DWWYDOSX/0 | 191455 | 1 | 41 | 1 | 6.562x6.562x0 | ok | imported |
| 23 | `2553c7e74ea7dcacaf63b15e085439c4b81b7fac2f097bc5a4b4ba259e169e1b.step` | IIVFXSCM/0 | 101721 | 4 | 63 | 3 | 1.6x0.8x0 | ok | imported |
| 24 | `281c647544d80934b3e2158b2675f6f3127dd815ec16862e591f9d90bc2d1a88.step` | QIMLKXXG/1 | 4517219 | 1 | 1220 | 2 | 30.003x6.252x0 | ok | imported |
| 25 | `2c73ae7da8c8692dcc15bbf9dc6300f0c3acd0bd5f29c4a9dd9c936942b89051.step` | PTTMGUEJ/0 | 120453 | 3 | 30 | 1 | 10.5x10.5x0 | ok | imported |
| 26 | `2d4c94888fe747a24ea01d50b6b3a073464856fd4f43b7ce24b1938b94135ee6.step` | WDQQCDEQ/0 | 1780205 | 1 | 1032 | 3 | 15.605x21.1x0 | ok | imported |
| 27 | `2da73171c0b7ef7eb3838fec0ea41e54d7225f50b2d7becde22e5576476c85d4.step` | EDKAJBYX/0 | 71335 | 3 | 22 | 4 | 3.23x2.025x0 | ok | imported |
| 28 | `2e73348e61d4fd582c08e49e13397b3424d8c3cb218776b5afd2e304b023e270.step` | MCBYRAWJ/0 | 11041 | 1 | 6 | 4 | 0.25x0.55x0 | ok | imported |
| 29 | `351a822b99641ecf4f9495a5c122474e27a07dced71b33276e9960ddc24ac460.step` | WFVLEUSN/0 | 78225 | 2 | 46 | 4 | 7.038x6.657x0 | ok | imported |
| 30 | `3616ab1b688bbc3f2d8978a493f85e6cb82706bd081912cffc879b5d552229a6.step` | TAGLEWWL/0 | 119895 | 1 | 82 | 4 | 3.2x2.5x0 | ok | imported |
| 31 | `363a059ef99b635553d5a182d81453cc32c137260437c591f29cbc751abc8868.step` | BEUWDACY/0 | 49547 | 2 | 16 | 1 | 4.5x4.5x0 | ok | imported |
| 32 | `3758c8fe229a24f3ca203c7c6184d25e42e6057ea9fe568ebe025eddd90c6a75.step` | OLOBYJYY/0 | 1175153 | 1 | 777 | 1 | 11x10x0 | ok | imported |
| 33 | `385c154c9410b3272946fc9af4f9396171a42c0e49a67e76fae966ede0d56fd0.step` | CEXBHUVK/0 | 20092088 | 395 | 8574 | 2 | 83.435x40.542x0 | ok | imported |
| 34 | `39591171c808d91c476a3e5e354789390cf37027b0640041c85cd2eeb197af78.step` | HIJSPJJB/0 | 178819 | 1 | 126 | 1 | 5.89x4.9x0 | ok | imported |
| 35 | `3a63b67701228e671f18907b74f8ae5046d2cee5be3caa23c292a1018495e802.step` | LKNGDSVW/0 | 13478 | 1 | 8 | 4 | 12x7x0 | ok | imported |
| 36 | `3c4baf2602b5ad4effd5482b5122336b554a66919b673a8c87aa7dbf00fcb70d.step` | JBVVYXKT/0 | 567862 | 2 | 348 | 4 | 16.51x30.912x0 | ok | imported |
| 37 | `3d53c3193cb6d6d0492bfb0ae6b838c5a6b7e711bff6f9fcbc6159dde335287d.step` | XAOKKVQP/0 | 373780 | 2 | 89 | 1 | 6.755x7.655x0 | ok | imported |
| 38 | `3d7ab145354921f37c4671287c635f1ab514dcc1d6a4c731999924ab8f770311.step` | AMLXACHM/0,BFBOMHTL/0,BVWRGTIL/0,DKGOCUNQ/0,EVJFYIEH/0,FRQXAGGS/0,GBYHTQHP/0,GLRQYPRI/0,IULKAMNT/0,KQDCKSXP/0,LKEUWCKJ/0,MSGXKTDP/0,NYFVMOTC/0,OMLMJKKM/0,OPBIGHSX/0,OXCIRPGY/0,OXWJGUQC/0,PBWGKEEJ/0,PCVJCCYW/0,PDLNMCBD/0,QQHPUWFY/0,SOHSCHMN/0,UERBUSBK/0,ULACRPMG/0,UTRYHPRX/0,VMJBJFXR/0,VPACXNTA/0,VWITXJRK/0,WRSLVRYL/0,XBHITLWU/0,YIBJADMQ/0 | 142229 | 3 | 46 | 3 | 1.575x0.825x0 | ok | imported |
| 39 | `438ee214487db4e8c23e6d350f968ed0dc1ac2ba74d9dd320b9b77727eda98d6.step` | XECWMHLK/0 | 142311 | 3 | 46 | 3 | 1.575x0.825x0 | ok | imported |
| 40 | `4810b0d79eefee4a7e4b4328db8c36f16bcb59fcb6e21ebf15ee9c05b1d2ae53.step` | VVWRLSLA/0 | 13478 | 1 | 8 | 4 | 12x7x0 | ok | imported |
| 41 | `4bbc255c1a909ff991d059c34f332c00e70b221e10b311ae5a0af26b6420a6e3.step` | SHGGSSML/0,URCKWPAA/0 | 142477 | 3 | 46 | 3 | 0.945x0.495x0 | ok | imported |
| 42 | `4e91743e84bfe01b9d4a537eccedcb1c564fa6e6cdc19a362ce41cbeedaee8fa.step` | BALMRBOC/0 | 151844 | 2 | 98 | 3 | 9.73x5.689x0 | ok | imported |
| 43 | `4ef6db95f9f049077af27be76ba3ba504477f2150924dbbb4f73b4b5190da82a.step` | TJVAIAHN/0 | 39598 | 2 | 28 | 3 | 0.5x0.5x0 | ok | imported |
| 44 | `4f47e67c3c39ff63d4dca4eadfd8617b7dd70337093c5c50fb8fc85c71bc0b51.step` | WLOBMCCG/0 | 101721 | 4 | 63 | 3 | 1.6x0.8x0 | ok | imported |
| 45 | `53f1728b28017cd789610523ac1d6ac658195f5fc4c85b759f837e3e2bcaabdd.step` | YGWTPUFV/0 | 233018 | 1 | 145 | 4 | 23.994x21.709x0 | ok | imported |
| 46 | `54f1518d2f0e2bc7d9df5f140df712bfbbbe46ab4f8db50dd1e98eb2d8e4ff65.step` | GWWYGWAC/0 | 162283 | 1 | 108 | 1 | 3.3x3.3x0 | ok | imported |
| 47 | `566f946bfea9bddb4fd0ecb0c1cb8407d603b21a6e8c79226bb1b8bbc8809d23.step` | TVYBNTQK/0 | 304398 | 1 | 196 | 1 | 21.18x24x0 | ok | imported |
| 48 | `5832c063856b4af90b9f981a8d0bfdf9e7951600a04576b546e09bf6255ffd7a.step` | JNWEWSCB/0,NOYOWVNG/0,PWSLKEJS/0,PXWGNMQG/0,QFGVTTHO/0,QNCAIDIF/0,WPDEWIFM/0 | 142228 | 3 | 46 | 3 | 1.575x0.825x0 | ok | imported |
| 49 | `590b467ed1dea93e73c76dcf9a34483a95921249aa36dd96d505a897fb20d92d.step` | BQHYCTFA/0,DBHINAKX/0,JNLTLBPT/0 | 83372 | 2 | 23 | 1 | 6x6x0 | ok | imported |
| 50 | `5e64451a137c2b3bea97d0600f45a14011cc142f484aa34d48570ee778175029.step` | HAEEDKLS/0,UTSXAJIN/0 | 556044 | 1 | 116 | 2 | 3.2x2.5x0 | ok | imported |
| 51 | `5ffa51c4941dbf2d467b6d41d1e18cdf151acc18368e38252bbd7be9e6b4d2d4.step` | SNLMUCLA/0 | 13478 | 1 | 8 | 4 | 12x7x0 | ok | imported |
| 52 | `6068605d4167d89c17d5f81355ccaf94cc5c1a104085f55b5b776b5452e19f78.step` | NYTGWSWY/0 | 1054137 | 1 | 697 | 1 | 11x8x0 | ok | imported |
| 53 | `633514c2f323f0192428535d62c13ff9c22a4ba7dd5eec499ca11a053d3ce103.step` | CFEUBTBQ/0,CODIPVFH/0,DPKYDVKS/0,EDKYUBID/0,KARFJSOR/0,LGHTXUJF/0,OWEDAXUK/0,PUWXQJPF/0,QAVIDOKT/0,YYTBSMKJ/0 | 142348 | 3 | 46 | 3 | 5.25x2.85x0 | ok | imported |
| 54 | `65e6bb3a16b82441f1abaafacc0f6bb4d9c3002cff6c26da9d1c030178a23106.step` | MRUAEHEB/0 | 101721 | 4 | 63 | 3 | 1.6x0.8x0 | ok | imported |
| 55 | `67a9fd02a22530db9b1017bd204b13056eeb7adf9c758aab2ba74bc60e42b79f.step` | TBWVKSFA/0 | 118221 | 1 | 81 | 4 | 2x1.6x0 | ok | imported |
| 56 | `6d9a654b3b0908322bdc42462cf2f453fc662e2e8a01455b4086bc971c515dd3.step` | BGRNGQFW/0,GWWJWOJW/0,UDXDQNGI/0 | 142337 | 3 | 46 | 3 | 2.55x1.35x0 | ok | imported |
| 57 | `6f80d9b376d661f17373f69090ca3f66ab337b80a30ec51a41ffaca3894cd79e.step` | HHOXTIUG/0,QJBURWWD/0 | 205142 | 3 | 60 | 1 | 11.588x10.5x0 | ok | imported |
| 58 | `71a4c2eb4516f61fc2c210aaff3e2ba0431d5db3e7d770935d1f3e5c244aa986.step` | QQECHCJP/0 | 89413 | 2 | 54 | 1 | 2.976x0.928x0 | ok | imported |
| 59 | `720a50fd89a07d6b5aff3592622d61c7fc0cb7a264b76c8fe45ef673cefbb397.step` | VFNROBFS/0 | 118220 | 1 | 81 | 4 | 2x1.6x0 | ok | imported |
| 60 | `7518c47dee4725a1069d08c33a4641e6264b5bfc196e577ca35d48a0ce62793b.step` | EUEHDPYO/0 | 594736 | 1 | 397 | 1 | 7x4x0 | ok | imported |
| 61 | `7a998e36f1024e47762a8d3bebcca540e3111b76f07ba54e33fb4662443fb51c.step` | EPVKXNAB/0,JPTMBILG/0,TXWNHPBG/0 | 142233 | 3 | 46 | 3 | 1.575x0.825x0 | ok | imported |
| 62 | `7cd380b282a6004a398f0fd31b513d93b901dcf6aae3723431141b62030e3167.step` | INQCYOFR/0 | 2444471 | 4 | 1351 | 1 | 11x15.65x0 | ok | imported |
| 63 | `809352baacf6fdab6aeb4f0562bcfca0958a683f00dceb9374210cfc8558daef.step` | JKXFSBWD/0 | 748703 | 1 | 488 | 1 | 9x9x0 | ok | imported |
| 64 | `83b97b8799bf1c2ee698f5c5170421371a2604274258c37f2dd1943cae6949c1.step` | PCOXXQUU/0,UQAIEPYW/0 | 88271 | 2 | 10 | 1 | 11.25x20.25x0 | ok | imported |
| 65 | `87e66b85f9e43b759168e0adb320e917d6ebc4296fc822a2cd0fda44078dea9b.step` | QOEGIIQD/0 | 101721 | 4 | 63 | 3 | 1.6x0.8x0 | ok | imported |
| 66 | `89b2596f098a3c644cd15980ca57b369be3f5b344058403fb4758fb7983208bf.step` | PHLYKUDM/0 | 1770355 | 5 | 820 | 2 | 114.628x67.656x0 | ok | imported |
| 67 | `8c1ad92e01b6821f797ad57ff2df271b4442874a54e0ee529d134f6555b0cafd.step` | ROOTNYAJ/0 | 78221 | 2 | 46 | 4 | 7.038x6.657x0 | ok | imported |
| 68 | `8e0a95260bdba9800bd1d750a8ba124602685eb58de7ce57ae8ec59ae22d2d7a.step` | KQUCGEGD/0 | 101721 | 4 | 63 | 3 | 1.6x0.8x0 | ok | imported |
| 69 | `8e3531c0d67efe564dd358207aa41fd49db0440b2c379d49d8ce34164458bb2c.step` | FDMJLVEM/0 | 162282 | 1 | 108 | 1 | 3.3x3.3x0 | ok | imported |
| 70 | `8eb241f00dd550fe9113ff0302478edf2d3ab2dad78d37e363c54d5e71c14fc3.step` | NNLPCUUK/0 | 39432 | 2 | 28 | 3 | 0.8x1x0 | ok | imported |
| 71 | `9162fab45944553484d74d6658f72117cb021da0c1a91d9de184ee88fb5d0447.step` | EPEAUEVA/0,FTXIMLYC/0,JURFOMQK/0,RXWRQEVY/0 | 336007 | 2 | 80 | 3 | 2.105x4.505x0 | ok | imported |
| 72 | `93adc8c7e51317fc43730be374fa1d7e356617221f44647aa8ce78d730b990e4.step` | QIMLKXXG/0 | 10156 | 1 | 5 | 3 | 0x0x0 | ok | imported |
| 73 | `94c5143d0c385d3beddde390d2b10aa1e32a5d1226292769610c14d139f0bce9.step` | FOERFJPY/0 | 13478 | 1 | 8 | 4 | 12x7x0 | ok | imported |
| 74 | `993d8201937f73bbb35f29f7d55050d479a5901ba1c54a7baaa1842dee6d786d.step` | KICWKTUB/0 | 118220 | 1 | 81 | 4 | 2x1.6x0 | ok | imported |
| 75 | `9dffff4b9843d27d7f8d6b2e8d91bc09bff431dabe921894628bc3728a33ff4f.step` | BJMDHTGC/0,SJOIVVLO/0,VSFQKDSB/0 | 325939 | 2 | 76 | 3 | 2.105x4.505x0 | ok | imported |
| 76 | `a2590c97b6bec129195f9eaab830bfae76893954228265004055782ca15baacb.step` | DMLTJYET/0,FRMCPYSW/0,INUTEULC/0,KATOKAHV/0,LBRIPKNP/0,LVDKMKQK/0,MHSPFBBH/0,OGBMGQEY/0,QCFSUGJY/0,SKGSLHXG/0,YOIKPEUP/0,YTBTMRHU/0 | 142295 | 3 | 46 | 3 | 1.575x0.825x0 | ok | imported |
| 77 | `ab2c4ab83650e3b1833f476b63cd4de1b2ec62e325cb531d202c8c6e0decf24d.step` | UTDNQNTD/0 | 162282 | 1 | 108 | 1 | 3.3x3.3x0 | ok | imported |
| 78 | `abe17fe9a9b70c1abba3fcaa7fd1ecc51224af02961f3346c804e78b05806832.step` | TJTDFGJS/0 | 1770360 | 5 | 820 | 2 | 114.628x67.656x0 | ok | imported |
| 79 | `acc17abfd5d60c0eeb581f1d75e8e1915df4196206ac9f23ded790dc803a9cd5.step` | ODXBRXLH/0 | 521576 | 5 | 280 | 1 | 11.49x16.86x0 | ok | imported |
| 80 | `ae42cfc29b465bd699499c87656542aece80e1d5c695f13823c943d8a733c9e5.step` | XRNDGCAF/0 | 191456 | 1 | 41 | 1 | 6.562x6.562x0 | ok | imported |
| 81 | `b11ebb5826ad49502fd8ba39df3cc433711a6bb85147ba464a711e03de62b158.step` | JOBUTKQG/0 | 1175152 | 1 | 777 | 1 | 11x10x0 | ok | imported |
| 82 | `b2be14568b74ca0a8a00313ab42afebe422d0390d29cb9b269aeadd5c745f28f.step` | EPFYBHGT/0,YRWPVAYU/0 | 94126 | 3 | 30 | 1 | 3x3x0 | ok | imported |
| 83 | `b3963681709983b379dc38f208ff7477cb04ef42241670d6e07b261e6474b42f.step` | EAHYLFYV/0 | 7602060 | 3 | 4052 | 1 | 56x20.385x0 | ok | imported |
| 84 | `c09f1914eaf2853af7eb8e5235a4a8db80152bcce85a68372b17b626225a9e67.step` | IVSKPHUE/0 | 39432 | 2 | 28 | 3 | 0.8x1x0 | ok | imported |
| 85 | `c09f63194d9daa2f03fb4ef0baae5de073f64cd4dc23895364a770908316284e.step` | CBLHIAYL/0,DYJNKGEC/0,KJSINBNB/0,ORUASFRW/0,WGMWAOUA/0 | 71444 | 3 | 22 | 4 | 1.615x0.9x0 | ok | imported |
| 86 | `ccfeff8543c68517e6b473ab052c5ab66ffa720fd68f6d61412f557ce0448934.step` | HPOCRTOD/0 | 101721 | 4 | 63 | 3 | 1.6x0.8x0 | ok | imported |
| 87 | `ce9658e5c669f5c55004705384860046557438c242b448115a96b621e9bc3f0e.step` | DLAQHKMX/0,DSFQJBEG/0,ETJVIKGX/0,FRLAWGAE/0,IGARWDDL/0,JKTVBJSC/0,LHYMFKXO/0,LXRSVDSM/0,MBATDBKQ/0,MFKRCLLN/0,NTDVJTHX/0,PEPNBPPL/0,QXEEGHXP/0,SFFACSLV/0,SIBJCGFF/0,STYITSAD/0,UAQGLPWN/0,WFNXONTK/0,XDVYMIAN/0,YUSLGKJP/0,YVUBCQCK/0 | 142228 | 3 | 46 | 3 | 1.575x0.825x0 | ok | imported |
| 88 | `d14f2b449884745202bbfb36c9fad8fb42cdd2709d0868a6ddc8ebe6b46591a5.step` | AFSSISOD/0,AKWCPUSW/0,AOKYYYEJ/0,BLCNOOIR/0,EEXUPDXM/0,EPMWTMCK/0,ERGCFHQD/0,GAFDHGJJ/0,GUQAVRNK/0,HOENYIFT/0,HQRAGKLI/0,IHLGRCRG/0,JOBWGVWF/0,JQQWIQKO/0,JTVEGHHS/0,JTWJVXMN/0,JWQKOPHX/0,KDQPTEBF/0,KOWEWGPE/0,KQKYKKDJ/0,LYIHGRRA/0,MAPFYIWC/0,MFUSMYTA/0,NJCJJTHX/0,NUXNOEKL/0,NVNBWBIS/0,OCPYVXGX/0,OWEMUESB/0,OYAEAFWX/0,PVDWFTUS/0,RUBQUFNF/0,SKWUDIVQ/0,SMJCJXVH/0,SSEYUSHL/0,VBNGSNKG/0,VHSGLGMH/0,VKNIENKL/0,VVRWKTWF/0,WCACVJIV/0,WOFBTRDW/0,WVBSCSJK/0 | 71380 | 3 | 22 | 4 | 1.535x0.825x0 | ok | imported |
| 89 | `d204a619fc07ba6b7227b5188325dbf941e5cf9ea0b7f8fa1411b870a1b9651b.step` | OBHJKVFK/0 | 57986 | 1 | 40 | 1 | 21.044x14.503x0 | ok | STALLED |
| 90 | `d7b599030fb44ba74d2c0ccf14184913b191e83db8b34d3e5334e232aa9038d5.step` | LIGRTVQP/0 | 2444466 | 4 | 1351 | 1 | 11x15.65x0 | ok | not-imported |
| 91 | `d9f07cd76a2938837e2569e24a2f996ebee97fb00b6a43975567d41b6c4967d2.step` | EOVLAWMV/0 | 748703 | 1 | 488 | 1 | 9x9x0 | ok | not-imported |
| 92 | `dd094cf8dccd444517f91be1d7aaf183145eaef6f6f80162dbfeba1f15776723.step` | DXQAKERC/0 | 119896 | 1 | 82 | 4 | 3.2x2.5x0 | ok | not-imported |
| 93 | `de623ee0f8274e2bf9ada92d5a57d40c64e81b20ced12a212d0221c35fcfffe4.step` | MAWQWPXV/0 | 78225 | 2 | 46 | 4 | 7.038x6.657x0 | ok | not-imported |
| 94 | `de6f5fb3c10f92c6147bdda6369e226be4319af8bdd177a8c5123748e286896e.step` | FEDBVTBW/0 | 3465420 | 5 | 834 | 2 | 135.889x57.101x0 | ok | not-imported |
| 95 | `e5f44d66d7124349c5b86934288e0bf4ac6cf80352b12c9154f3127d435477d4.step` | CRGBJMXV/0,CSQWQOOA/0,FFPUPAKY/0,KROKQGYH/0,LEDWRKXO/0,LIOQCVBW/0,NCOPIDOX/0,NDXGLJXI/0,QIJVOLYO/0,RAAHGPJU/0,TKBKODKJ/0,VOWGRRIU/0,WKKRSVRC/0,WXUKSYBA/0,XWMBTJJB/0 | 27834 | 1 | 12 | 2 | 12x7x0 | ok | not-imported |
| 96 | `ea55c29c0fcbe142e60e154cd361ae6ddcb315d7f7667dc4f464fcd817b79b8f.step` | AQASTPPO/0,BGSVEOQR/0,CXCFYQVI/0,DSAVEECP/0,EEKHDXUE/0,FAWLLYTQ/0,GLPITMFL/0,GTPYJTNW/0,HNADETKR/0,JGHGWYBR/0,JVPGMXXP/0,LGUIFYDT/0,NEDSEYHV/0,OHPDPNOX/0,OYJLFNMQ/0,PABPISWK/0,PTILACOI/0,PXGMXGKF/0,QJSYMRFY/0,QVHYDVCW/0,RATTFVSU/0,RLMNLCFI/0,SKNPAJGI/0,SQPNYBNN/0,SYBSILJW/0,WBCRLFGS/0,WFKCFAJM/0,WMFKSTIR/0,XGLCHYKU/0,YDDKJHBT/0,YOXVFPMQ/0,YUTEDSRQ/0 | 71380 | 3 | 22 | 4 | 1.535x0.825x0 | ok | not-imported |
| 97 | `eaea45d390085e99e24e64cb8eac2dec04901ab55bc67c8f8625cb9b0352a58b.step` | KMYAAINA/0 | 567859 | 2 | 348 | 4 | 16.51x30.912x0 | ok | not-imported |
| 98 | `eb20ef97bc92f26c4ee67b6caf1d8c5a4f9afc6cc76869e45605175c38d2d883.step` | FIVJJNOO/0 | 28749 | 1 | 9 | 1 | 7.5x10.5x0 | ok | not-imported |
| 99 | `eeab5dfb5762ef5a2b896f8c4ef30347933ad8c8b979752cdf2c026f48fde4d0.step` | GESWJNIL/0,YIVWGXHN/0 | 142348 | 3 | 46 | 3 | 5.1x2.7x0 | ok | not-imported |
| 100 | `f49a3e9310b2b3face9afad4f0cbf0879165db97e157321834b76c8d46b1ba83.step` | IOGYEFUH/0 | 101720 | 4 | 63 | 3 | 1.6x0.8x0 | ok | not-imported |
| 101 | `f5a64ab43a54571bbce47cc3aa2ddc5fed6ab91b3ff890f35764c1a312d74497.step` | BELKAOVO/0 | 101727 | 4 | 63 | 3 | 1.6x0.8x0 | ok | not-imported |
| 102 | `f6dd3b24551f03dd98981991518b4e2a08678f1591cda76338a3a29a4fa41db7.step` | NOIVFLJY/0 | 119896 | 1 | 82 | 4 | 3.2x2.5x0 | ok | not-imported |
| 103 | `fcf6bd3179a431fd51ced918f32c1421321afe30af4f41422ea9cf5a507983a9.step` | PXHYHARC/0,QFFTMTMQ/0 | 71189 | 3 | 22 | 4 | 10.466x10.05x0 | ok | not-imported |
| 104 | `fe3f053cbb87f4010c22fdda5dfb8bb346bf7e949a3fe108d0b28364e30a2612.step` | HXQSSBXH/0 | 96407 | 3 | 30 | 1 | 4.5x4.5x0 | ok | not-imported |
| 105 | `ff8fa4b6cec7ff1c1b824e2e5a65f24198adaf57e663bdc0d91d35d4f1dd31dd.step` | XEWKTEOY/0 | 191455 | 1 | 41 | 1 | 6.562x6.562x0 | ok | not-imported |

РЎРІРѕРґРєР°: 105/105 вЂ” СЃС…РµРјР° AP203/AP214/AP242, РµРґРёРЅРёС†С‹ `mm`, в‰Ґ1 solid body, РЅРѕР»СЊ РЅРµСЂР°Р·СЂРµС€С‘РЅРЅС‹С…
СЃСЃС‹Р»РѕРє, РЅРѕР»СЊ РґСѓР±Р»РёРєР°С‚РѕРІ entity id. РЎС‚СЂСѓРєС‚СѓСЂРЅС‹С… РґРµС„РµРєС‚РѕРІ РЅРµ РЅР°Р№РґРµРЅРѕ РЅРё РІ РѕРґРЅРѕРј asset, РІРєР»СЋС‡Р°СЏ
РїСЂРѕР±Р»РµРјРЅС‹Р№.

## 5. РџСЂРѕР±Р»РµРјРЅС‹Р№ asset

`assets/3d/d204a619fc07ba6b7227b5188325dbf941e5cf9ea0b7f8fa1411b870a1b9651b.step`

| РЎРІРѕР№СЃС‚РІРѕ | Р—РЅР°С‡РµРЅРёРµ |
|---|---|
| ComponentId / BodyOrdinal | `altium:component:OBHJKVFK` / 0 |
| Р Р°Р·РјРµСЂ | 57 986 Р±Р°Р№С‚ (РѕРґРёРЅ РёР· СЃР°РјС‹С… РјР°Р»С‹С… РІ РїР°РєРµС‚Рµ) |
| SHA-256 | `d204a619fc07ba6b7227b5188325dbf941e5cf9ea0b7f8fa1411b870a1b9651b` |
| Producer | Open CASCADE 7.9, AP214 |
| РўРµР»Р° / РіСЂР°РЅРё / loop | 1 / 40 / 43 |
| РњРёРЅРёРјР°Р»СЊРЅС‹Р№ loop | 1 СЂРµР±СЂРѕ (СЃРѕРІРїР°РґР°РµС‚ СЃ СѓСЃРїРµС€РЅРѕ РёРјРїРѕСЂС‚РёСЂРѕРІР°РЅРЅС‹РјРё assets) |
| Р•РґРёРЅРёС†С‹ / bbox | mm; 21.044 Г— 14.503 Г— 0 |
| РљРѕРѕСЂРґРёРЅР°С‚С‹ | 206 CARTESIAN_POINT, 42 РіСЂСѓРїРїС‹ СЃРѕРІРїР°РґР°СЋС‰РёС… РєРѕРѕСЂРґРёРЅР°С‚ |
| РЎС‚СЂСѓРєС‚СѓСЂРЅР°СЏ РїСЂРѕРІРµСЂРєР° | Р±РµР· Р·Р°РјРµС‡Р°РЅРёР№ (0 unresolved, 0 duplicate, 1 solid) |

Р”Р»СЏ СЃСЂР°РІРЅРµРЅРёСЏ: СЃР°РјС‹Рµ РєСЂСѓРїРЅС‹Рµ assets (20 РњР‘, 8 574 РіСЂР°РЅРё; 19.7 РњР‘, 8 337 РіСЂР°РЅРµР№; 7.6 РњР‘,
4 052 РіСЂР°РЅРё) РёРјРїРѕСЂС‚РёСЂРѕРІР°РЅС‹ СѓСЃРїРµС€РЅРѕ. Р Р°Р·РјРµСЂ Рё СЃР»РѕР¶РЅРѕСЃС‚СЊ РЅРµ РєРѕСЂСЂРµР»РёСЂСѓСЋС‚ СЃ Р·Р°РІРёСЃР°РЅРёРµРј.

## 6. РР·РѕР»РёСЂРѕРІР°РЅРЅРѕРµ runtime-РІРѕСЃРїСЂРѕРёР·РІРµРґРµРЅРёРµ вЂ” РЅРµ РІС‹РїРѕР»РЅРµРЅРѕ

Р—Р°РїСЂРµС‰РµРЅРѕ preflight: COM РЅРµ РѕС‚РІРµС‡Р°РµС‚, Р·Р°РІРµСЂС€РµРЅРёРµ РїСЂРѕС†РµСЃСЃР° Р·Р°РїСЂРµС‰РµРЅРѕ, РІС‚РѕСЂРѕР№ СЌРєР·РµРјРїР»СЏСЂ
Р·Р°РїСѓСЃРєР°С‚СЊ РЅРµР»СЊР·СЏ. РџР»Р°РЅ (РґР»СЏ РѕРїРµСЂР°С‚РѕСЂР° РїРѕСЃР»Рµ СЂСѓС‡РЅРѕРіРѕ РїРµСЂРµР·Р°РїСѓСЃРєР° SOLIDWORKS):

1. `OpenDoc6` РїСѓСЃС‚РѕР№ С‚РµСЃС‚РѕРІРѕР№ СЃР±РѕСЂРєРё (С‚РѕР»СЊРєРѕ Bridge-owned РґРѕРєСѓРјРµРЅС‚С‹).
2. `LoadFile4` С‚РѕР»СЊРєРѕ `d204a619вЂ¦step` СЃ С„РёРєСЃР°С†РёРµР№ РІСЂРµРјРµРЅРё Рё HRESULT; РїСЂРµРґРµР» РѕР¶РёРґР°РЅРёСЏ вЂ” 120 c,
   Р·Р°С‚РµРј `BridgeComCallGuard.MarkUnresponsive` Рё РѕСЃС‚Р°РЅРѕРІРєР°, Р±РµР· РїРѕРїС‹С‚РєРё РѕС‚РјРµРЅС‹.
3. РџСЂРё СѓСЃРїРµС…Рµ вЂ” РєРѕРЅС‚СЂРѕР»СЊРЅС‹Р№ РїСЂРѕСЃС‚РѕР№ STEP Рё STEP СЃРѕРїРѕСЃС‚Р°РІРёРјРѕР№ СЃР»РѕР¶РЅРѕСЃС‚Рё (РЅР°РїСЂРёРјРµСЂ,
   `098ac8f949f6вЂ¦`, `ae42cfc29b46вЂ¦`), Р·Р°С‚РµРј Save/Reopen Рё СЃРІРµСЂРєР° С‚РµР»Р°.
4. РљР°Р¶РґС‹Р№ С€Р°Рі вЂ” РѕС‚РґРµР»СЊРЅС‹Р№ РґРѕРєСѓРјРµРЅС‚; РїРѕСЃР»Рµ РєР°Р¶РґРѕРіРѕ С€Р°РіР° РїСЂРѕРІРµСЂРєР° РѕРєРЅР° (`Responding`) Рё COM
   (РѕРіСЂР°РЅРёС‡РµРЅРЅС‹Р№ probe).
5. РџСЂРё РїРѕРІС‚РѕСЂРЅРѕРј Р·Р°РІРёСЃР°РЅРёРё вЂ” Р·Р°С„РёРєСЃРёСЂРѕРІР°С‚СЊ С‚РѕС‡РЅС‹Р№ РІС‹Р·РѕРІ Рё HRESULT, РѕСЃС‚Р°РЅРѕРІРёС‚СЊ runtime.

## 7. РџСЂРёС‡РёРЅР°

**РќРµ СѓСЃС‚Р°РЅРѕРІР»РµРЅР°.** РЎС‚Р°С‚РёС‡РµСЃРєРёР№ Р°РЅР°Р»РёР· РёСЃРєР»СЋС‡Р°РµС‚: РїРѕРІСЂРµР¶РґС‘РЅРЅС‹Р№ С„Р°Р№Р», РѕС‚СЃСѓС‚СЃС‚РІСѓСЋС‰РёРµ СЃСЃС‹Р»РєРё,
РЅРµРІРµСЂРЅС‹Рµ РµРґРёРЅРёС†С‹, РѕС‚СЃСѓС‚СЃС‚РІРёРµ С‚РµР»Р°, Р°РЅРѕРјР°Р»СЊРЅС‹Р№ СЂР°Р·РјРµСЂ/СЃР»РѕР¶РЅРѕСЃС‚СЊ. Р“РёРїРѕС‚РµР·С‹, С‚СЂРµР±СѓСЋС‰РёРµ runtime:

- Р·Р°РІРёСЃР°РЅРёРµ С‚РµСЃСЃРµР»СЏС†РёРё/BO-РѕРїРµСЂР°С†РёРё СЏРґСЂР° SOLIDWORKS РЅР° РєРѕРЅРєСЂРµС‚РЅРѕР№ B-rep-СЃС‚СЂСѓРєС‚СѓСЂРµ (РЅР°РїСЂРёРјРµСЂ,
  РІС‹СЂРѕР¶РґРµРЅРЅС‹Рµ РіСЂР°РЅРё/СЃРѕРІРїР°РґР°СЋС‰РёРµ РІРµСЂС€РёРЅС‹, 42 РіСЂСѓРїРїС‹ СЃРѕРІРїР°РґР°СЋС‰РёС… РєРѕРѕСЂРґРёРЅР°С‚);
- Р±РµСЃРєРѕРЅРµС‡РЅС‹Р№ С†РёРєР» РІ STEP-РєРѕРЅРІРµСЂС‚РµСЂРµ РЅР° РєРѕРјР±РёРЅР°С†РёРё `NEXT_ASSEMBLY_USAGE_OCCURRENCE` + РѕРґРЅРѕРіРѕ
  solid body (СЃС‚СЂСѓРєС‚СѓСЂР° РµСЃС‚СЊ Сѓ РІСЃРµС… assets, РЅРѕ РєРѕРЅРєСЂРµС‚РЅР°СЏ РіРµРѕРјРµС‚СЂРёСЏ вЂ” СЂР°Р·РЅР°СЏ);
- РІРЅРµС€РЅРёР№ С„Р°РєС‚РѕСЂ (СЃРѕСЃС‚РѕСЏРЅРёРµ СЃРµСЃСЃРёРё РїРѕСЃР»Рµ 88 РёРјРїРѕСЂС‚РѕРІ: 11.4 Р“Р‘, РґР»РёС‚РµР»СЊРЅР°СЏ СЂР°Р±РѕС‚Р°).

Р’С‹СЂРѕР¶РґРµРЅРЅС‹Рµ РїСЂРёР·РЅР°РєРё (loop РёР· 1 СЂРµР±СЂР°, СЃРѕРІРїР°РґР°СЋС‰РёРµ РєРѕРѕСЂРґРёРЅР°С‚С‹) РїСЂРёСЃСѓС‚СЃС‚РІСѓСЋС‚ Рё РІ СѓСЃРїРµС€РЅРѕ
РёРјРїРѕСЂС‚РёСЂРѕРІР°РЅРЅС‹С… assets, РїРѕСЌС‚РѕРјСѓ СЃР°РјРё РїРѕ СЃРµР±Рµ РїСЂРёС‡РёРЅРѕР№ РЅРµ СЏРІР»СЏСЋС‚СЃСЏ.

## 8. РР·РјРµРЅРµРЅРёСЏ import pipeline

РџСЂРёС‡РёРЅР° РЅРµ РґРѕРєР°Р·Р°РЅР°, РїРѕСЌС‚РѕРјСѓ РїРѕРІРµРґРµРЅРёРµ РёРјРїРѕСЂС‚Р° РїРѕ СЃСѓС‰РµСЃС‚РІСѓ РЅРµ РјРµРЅСЏР»РѕСЃСЊ (РЅРѕСЂРјР°Р»РёР·Р°С†РёСЏ
BRIDGE-000093, bounded loading BRIDGE-000094, identity BRIDGE-000096 РЅРµ С‚СЂРѕРЅСѓС‚С‹). Р”РѕР±Р°РІР»РµРЅРѕ С‚РѕР»СЊРєРѕ
С‚Рѕ, С‡С‚Рѕ С‚СЂРµР±СѓРµС‚СЃСЏ В§4 Р·Р°РґР°С‡Рё:

1. **`StepAssetDiagnostics`** (`Importing/StepAssetDiagnostics.cs`) вЂ” РґРµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅС‹Р№
   read-only РёРЅРІРµРЅС‚Р°СЂСЊ STEP: SHA-256, СЂР°Р·РјРµСЂ, СЃС…РµРјР°, РµРґРёРЅРёС†С‹, С‚РµР»Р°/РіСЂР°РЅРё/loop, РјРёРЅРёРјР°Р»СЊРЅС‹Р№ loop,
   РЅРµСЂР°Р·СЂРµС€С‘РЅРЅС‹Рµ СЃСЃС‹Р»РєРё, РґСѓР±Р»РёРєР°С‚С‹ id, bbox, findings, verdict. РќРµ РІР»РёСЏРµС‚ РЅР° identity.
2. **`BridgeComCallGuard`** (`Interop/BridgeComCallGuard.cs`) вЂ” РёР·РјРµСЂРµРЅРёРµ Рё РєР»Р°СЃСЃРёС„РёРєР°С†РёСЏ COM:
   `Completed` / `Slow` / `RpcUnavailable` / `Unresponsive` / `Refused`; РїРѕСЃР»Рµ РїРѕРґС‚РІРµСЂР¶РґС‘РЅРЅРѕР№
   РїРѕС‚РµСЂРё RPC РёР»Рё watchdog-РІРµСЂРґРёРєС‚Р° РІСЃРµ РїРѕСЃР»РµРґСѓСЋС‰РёРµ РІС‹Р·РѕРІС‹ РѕС‚РєР»РѕРЅСЏСЋС‚СЃСЏ.
3. **РџРѕРґРєР»СЋС‡РµРЅРёРµ Рє РёРјРїРѕСЂС‚Сѓ** (`SolidWorksImportService`): РєР°Р¶РґС‹Р№ asset РёРјРїРѕСЂС‚РёСЂСѓРµС‚СЃСЏ С‡РµСЂРµР· guard;
   РїСЂРё `!CanCall` С†РёРєР» РїСЂРµРєСЂР°С‰Р°РµС‚СЃСЏ СЃ РґРёР°РіРЅРѕСЃС‚РёРєРѕР№ `SW-IMP-RPC-LOST`; cleanup РІ `finally`
   РІС‹РїРѕР»РЅСЏРµС‚СЃСЏ С‚РѕР»СЊРєРѕ РїСЂРё Р¶РёРІРѕРј СЃРѕРµРґРёРЅРµРЅРёРё, РёРЅР°С‡Рµ РґРѕРєСѓРјРµРЅС‚С‹ РїРѕРјРµС‡Р°СЋС‚СЃСЏ РєР°Рє РЅРµРїРѕРґС‚РІРµСЂР¶РґС‘РЅРЅС‹Рµ.

## 9. Timeout / watchdog semantics

- CancellationToken РЅРµ РїСЂРµСЂС‹РІР°РµС‚ СѓР¶Рµ РІС‹РїРѕР»РЅСЏСЋС‰РёР№СЃСЏ СЃРёРЅС…СЂРѕРЅРЅС‹Р№ COM-РІС‹Р·РѕРІ; guard СЌС‚РѕРіРѕ Рё РЅРµ
  РѕР±РµС‰Р°РµС‚.
- `Slow` (РїРѕСЂРѕРі 30 c РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ) вЂ” С‚РѕР»СЊРєРѕ РґРёР°РіРЅРѕСЃС‚РёРєР°, СЃРµСЃСЃРёСЏ РїСЂРѕРґРѕР»Р¶Р°РµС‚СЃСЏ.
- `RpcUnavailable` вЂ” РїРѕРґС‚РІРµСЂР¶РґС‘РЅРЅР°СЏ РїРѕС‚РµСЂСЏ RPC (`SolidWorksComFailure.IsUnavailable`), СЃРµСЃСЃРёСЏ
  РїРµСЂРµРІРѕРґРёС‚СЃСЏ РІ `Abandoned`; РґР°Р»СЊРЅРµР№С€РёРµ РІС‹Р·РѕРІС‹ РЅРµ РґРµР»Р°СЋС‚СЃСЏ.
- `Unresponsive` вЂ” РІРµСЂРґРёРєС‚ watchdog (`MarkUnresponsive`) РїСЂРё РїСЂРµРІС‹С€РµРЅРёРё РґРёР°РіРЅРѕСЃС‚РёС‡РµСЃРєРѕРіРѕ Р±СЋРґР¶РµС‚Р°;
  РЅРёРєР°РєРѕРіРѕ Thread.Abort, РЅРёРєР°РєРѕРіРѕ Р·Р°РІРµСЂС€РµРЅРёСЏ РїСЂРѕС†РµСЃСЃР°, РЅРёРєР°РєРёС… РїР°СЂР°Р»Р»РµР»СЊРЅС‹С… COM-РІС‹Р·РѕРІРѕРІ.
- РџРѕСЃР»Рµ `Abandoned`/`Unresponsive` РјР°СЃСЃРѕРІРѕРµ Р·Р°РєСЂС‹С‚РёРµ РґРѕРєСѓРјРµРЅС‚РѕРІ Р·Р°РїСЂРµС‰РµРЅРѕ: cleanup РїСЂРѕРїСѓСЃРєР°РµС‚СЃСЏ.

## 10. Checkpoint Рё recovery

РЎСѓС‰РµСЃС‚РІСѓСЋС‰Р°СЏ СЃРµРјР°РЅС‚РёРєР° СЃРѕС…СЂР°РЅРµРЅР° Рё СѓСЃРёР»РµРЅР°:

- bounded loading СЃРѕС…СЂР°РЅСЏРµС‚ РїРѕРґС‚РІРµСЂР¶РґС‘РЅРЅС‹Р№ СЂРµР·СѓР»СЊС‚Р°С‚ РєР°Р¶РґРѕР№ РіСЂСѓРїРїС‹ (8 Part) С‡РµСЂРµР· Save/Reopen вЂ”
  checkpoint РѕС‚СЂР°Р¶Р°РµС‚ С‚РѕР»СЊРєРѕ Р·Р°РІРµСЂС€С‘РЅРЅС‹Рµ РѕРїРµСЂР°С†РёРё;
- sidecar РїСѓР±Р»РёРєСѓРµС‚СЃСЏ С‚РѕР»СЊРєРѕ РїРѕСЃР»Рµ РїСЂРѕРІРµСЂРєРё С„Р°РєС‚РёС‡РµСЃРєРѕР№ СЃР±РѕСЂРєРё (BRIDGE-000096, fail-closed);
- РїСЂРё РїРѕС‚РµСЂРµ RPC СЃРѕСЃС‚РѕСЏРЅРёРµ СЃС‡РёС‚Р°РµС‚СЃСЏ РЅРµРѕРїСЂРµРґРµР»С‘РЅРЅС‹Рј РґРѕ РїРѕРІС‚РѕСЂРЅРѕРіРѕ С‡С‚РµРЅРёСЏ Assembly; РЅРѕРІС‹Р№ РєРѕРґ
  С„РёРєСЃРёСЂСѓРµС‚ СЌС‚Рѕ РґРёР°РіРЅРѕСЃС‚РёРєРѕР№ `SW-IMP-RPC-LOST` Рё РЅРµ РїС‹С‚Р°РµС‚СЃСЏ В«РґРѕС‡РёСЃС‚РёС‚СЊВ» РґРѕРєСѓРјРµРЅС‚С‹;
- РЅРµРёР·РІРµСЃС‚РЅС‹Рµ occurrences Р±Р»РѕРєРёСЂСѓСЋС‚ Р°РІС‚РѕРјР°С‚РёС‡РµСЃРєРѕРµ РїСЂРёРјРµРЅРµРЅРёРµ (`EMB-DIAG-013`);
- `NoOp` РґРѕРїСѓСЃРєР°РµС‚СЃСЏ С‚РѕР»СЊРєРѕ РїРѕСЃР»Рµ РїРѕР»РЅРѕР№ РїСЂРѕРІРµСЂРєРё СЃРѕСЃС‚Р°РІР° Рё identity.

## 11. РўРµСЃС‚С‹

- `dotnet build -c Release` вЂ” 0 РїСЂРµРґСѓРїСЂРµР¶РґРµРЅРёР№, 0 РѕС€РёР±РѕРє.
- `dotnet test -c Release --no-build` вЂ” **948 РїСЂРѕР№РґРµРЅРѕ, 0 РЅРµ РїСЂРѕР№РґРµРЅРѕ**:
  Core 241, SOLIDWORKS 410, Altium 297.
- РќРѕРІРѕРµ: 7 С‚РµСЃС‚РѕРІ STEP-РґРёР°РіРЅРѕСЃС‚РёРєРё (СЃС‚СЂСѓРєС‚СѓСЂР°, units, bbox, unresolved, duplicate, РѕС‚СЃСѓС‚СЃС‚РІРёРµ
  solid, spaced-Р·Р°РіРѕР»РѕРІРѕРє SOLIDWORKS, РґРµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅРѕСЃС‚СЊ РёРЅРІРµРЅС‚Р°СЂСЏ) Рё 6 С‚РµСЃС‚РѕРІ COM-guard
  (completed, RPC-РєР»Р°СЃСЃРёС„РёРєР°С†РёСЏ + РѕС‚РєР°Р· РїРѕСЃР»РµРґСѓСЋС‰РёС… РІС‹Р·РѕРІРѕРІ, РѕР±С‹С‡РЅР°СЏ РѕС€РёР±РєР° РЅРµ Р·Р°РєСЂС‹РІР°РµС‚ СЃРµСЃСЃРёСЋ,
  `MarkUnresponsive` Р±Р»РѕРєРёСЂСѓРµС‚ РІС‹Р·РѕРІС‹, slow-РєР»Р°СЃСЃРёС„РёРєР°С†РёСЏ, РѕС‚СЃСѓС‚СЃС‚РІРёРµ API Р·Р°РІРµСЂС€РµРЅРёСЏ РїСЂРѕС†РµСЃСЃР°).

## 12. Runtime acceptance

РќРµ РІС‹РїРѕР»РЅСЏР»СЃСЏ (СЃРј. В§1, В§6). Р’СЃРµ РєСЂРёС‚РµСЂРёРё В§7 Р·Р°РґР°С‡Рё РѕСЃС‚Р°СЋС‚СЃСЏ РЅРµРїРѕРґС‚РІРµСЂР¶РґС‘РЅРЅС‹РјРё: 105/105 STEP,
371/371 occurrences, Save/Reopen, 371/371 identity, geometry/transforms, РѕС‚СЃСѓС‚СЃС‚РІРёРµ Bottom Рё
РґСѓР±Р»РёРєР°С‚РѕРІ, РїРѕРІС‚РѕСЂРЅС‹Р№ NoOp.

## 13. РћС‚РєР»РѕРЅРµРЅРёСЏ Рё РѕРіСЂР°РЅРёС‡РµРЅРёСЏ

1. COM-РїСЂРѕРІРµСЂРєР° РІС‹РїРѕР»РЅРµРЅР° РѕРіСЂР°РЅРёС‡РµРЅРЅС‹Рј РєР»РёРµРЅС‚СЃРєРёРј probe (20 c) РІРјРµСЃС‚Рѕ РїСЂСЏРјРѕРіРѕ РІС‹Р·РѕРІР° РёР·
   РѕСЃРЅРѕРІРЅРѕРіРѕ РїСЂРѕС†РµСЃСЃР°; СЌС‚Рѕ РµРґРёРЅСЃС‚РІРµРЅРЅС‹Р№ Р±РµР·РѕРїР°СЃРЅС‹Р№ СЃРїРѕСЃРѕР± РїСЂРё РЅРµРѕС‚Р·С‹РІС‡РёРІРѕРј СЃРµСЂРІРµСЂРµ.
2. РџРѕР»РЅС‹Р№ inventory РїРѕР»СѓС‡РµРЅ СЃС‚Р°С‚РёС‡РµСЃРєРёРј Р°РЅР°Р»РёР·Р°С‚РѕСЂРѕРј; В«С‡РёСЃР»Рѕ С‚РµР»В» вЂ” РєРѕР»РёС‡РµСЃС‚РІРѕ
   `MANIFOLD_SOLID_BREP`/`BREP_WITH_VOIDS`, С‡С‚Рѕ СЃРѕРѕС‚РІРµС‚СЃС‚РІСѓРµС‚ СЌРєСЃРїРѕСЂС‚Сѓ Bridge, РЅРѕ РЅРµ СЏРІР»СЏРµС‚СЃСЏ
   CAD-РїСЂРѕРІРµСЂРєРѕР№.
3. bbox вЂ” РїРѕ РІСЃРµРј `CARTESIAN_POINT` С„Р°Р№Р»Р° (РІРєР»СЋС‡Р°СЏ С‚РѕС‡РєРё СЂР°Р·РјРµС‰РµРЅРёСЏ), РїРѕСЌС‚РѕРјСѓ СЌС‚Рѕ РІРµСЂС…РЅСЏСЏ РѕС†РµРЅРєР°.
4. РџСЂРёС‡РёРЅР° Р·Р°РІРёСЃР°РЅРёСЏ РЅРµ СѓСЃС‚Р°РЅРѕРІР»РµРЅР°; pipeline-РёСЃРїСЂР°РІР»РµРЅРёРµ РЅРµ РІРІРѕРґРёР»РѕСЃСЊ.
5. PID 10608 РЅРµ Р·Р°РІРµСЂС€Р°Р»СЃСЏ; СЂСѓС‡РЅРѕРµ Р·Р°РІРµСЂС€РµРЅРёРµ вЂ” С‚РѕР»СЊРєРѕ РѕРїРµСЂР°С‚РѕСЂРѕРј РїРѕСЃР»Рµ РїСЂРѕРІРµСЂРєРё РѕС‚СЃСѓС‚СЃС‚РІРёСЏ
   РїРѕР»СЊР·РѕРІР°С‚РµР»СЊСЃРєРёС… РґРѕРєСѓРјРµРЅС‚РѕРІ Рё РЅРµСЃРѕС…СЂР°РЅС‘РЅРЅРѕР№ СЂР°Р±РѕС‚С‹.

## 14. Commit SHA Рё PR

- Р‘Р°Р·Р°: `d655858acb2a29876e76f9e94440ee630348eb62` (PR #59).
- Commit: `e014d3363be92ce388704c743291dc0adcb05103` (диагностика, guard, тесты, отчёт).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/60 → `source`. Не смержен.


