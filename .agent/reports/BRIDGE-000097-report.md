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

# BRIDGE-000097 — STEP import hang isolation and recovery

## 1. Итог

**Passed = false.** Причина зависания статически не установлена, runtime-проверка невозможна:
экземпляр SOLIDWORKS PID 10608 остаётся неотзывчивым, автоматическое завершение запрещено.

Сделано:

1. **Preflight** зафиксирован: HEAD, PR #59, состояние процесса, доступность COM, целостность
   пакета, сопоставление 105 assets с журналом предыдущего импорта.
2. **Проблемный asset изолирован:** это 89-й по детерминированному порядку импорта
   `d204a619fc07…step` (`altium:component:OBHJKVFK`, BodyOrdinal 0), 57 986 байт.
3. **Статический анализ 105/105 STEP assets** реализован в продукте
   (`StepAssetDiagnostics`) и выполнен: ни один asset не имеет структурных дефектов; проблемный
   файл структурно обычен.
4. **Guard времени/состояния COM** реализован (`BridgeComCallGuard`) и подключён к циклу импорта:
   классификация Slow / RpcUnavailable / Unresponsive, остановка всех последующих COM-вызовов,
   отказ от cleanup через потерянное соединение, без Thread.Abort и без завершения процесса.
5. **Тесты:** 13 новых unit-тестов; полный прогон — 948 пройдено, 0 не пройдено.

Не сделано (заблокировано):

6. Изолированное runtime-воспроизведение (проблемный STEP + контрольные) — запрещено preflight.
7. Полный runtime acceptance BRIDGE-000096 (105/105 STEP, 371 occurrence, Save/Reopen, NoOp).
8. Причина зависания в ядре SOLIDWORKS не доказана; pipeline-исправление импорта не вводилось
   (по условию задачи — только после установления причины).

## 2. Preflight

| Проверка | Результат |
|---|---|
| Git HEAD | `d655858acb2a29876e76f9e94440ee630348eb62` (ветка `agent/BRIDGE-000096…`, дерево без изменений) |
| PR #59 | `open`, base `source`, head `d655858a…`, не смержен |
| Новая ветка | `agent/BRIDGE-000097-step-import-hang-recovery` от `d655858` |
| PID 10608 | жив; `Responding=False`; CPU 20 378 → 20 438 c за 30 c (+60 c, ~2 ядра); WS 11.4 ГБ; 88 потоков |
| Заголовок окна | `BRIDGE-000092-owned.SLDASM`-сессия, активный документ `2bc28fe489174b41b095312b546a535b.SLDPRT` |
| COM-доступность | **не отвечает**: ограниченный probe (20 c, отдельный клиентский процесс) не завершил ни одного вызова; остановлен только клиент, SOLIDWORKS не затронут |
| Открытые документы | перечислить нельзя без COM; по журналу последней сессии — сборка + детали, загруженные импортом |
| Пользовательские документы | не выявлены в этой сессии; проверить без COM невозможно — считать неподтверждённым |
| Целостность пакета | `checksums.sha256`: 110 файлов, 0 несовпадений (105 body STEP + 1 board STEP + 4 metadata) |
| Пакет | `1ef17806-a69c-48cc-9140-ada6cc556c2d`, 105 уникальных STEP assets |

По правилу §1 задачи runtime-часть остановлена: подключение к PID 10608 для любых операций не
выполнялось, второй экземпляр SOLIDWORKS не запускался, пользовательские документы не
закрывались, процесс не завершался.

## 3. Сопоставление с журналом предыдущего импорта

Импорт идёт последовательно по `SolidWorksImportPlan.Assets` (алфавитный порядок asset path) и
сохраняет нативный Part сразу после каждого asset (`SaveAs3`).

- В каталоге `…\bridge-096-runtime\owned\apply1\native` — **88** готовых `.SLDPRT`
  (последний `d14f2b44…` в 19:28:11) и два рабочих файла SOLIDWORKS (`.bridge-temp`,
  `.bridge-verify`) с той же меткой 19:28:11;
- в порядке импорта отсутствуют **17** assets, начиная с индекса **89**;
- следовательно 89-й asset (`d204a619fc07…`) был в работе в момент зависания; следующие 16 не
  начинались.

## 4. Inventory 105 STEP assets

Столбцы: индекс импорта; asset (SHA-256 = package asset ID, он же имя файла); ComponentId/BodyOrdinal;
размер, байт; число solid bodies; число граней; минимальное число рёбер в loop; bounding box, мм;
структурная проверка; статус импорта.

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

Сводка: 105/105 — схема AP203/AP214/AP242, единицы `mm`, ≥1 solid body, ноль неразрешённых
ссылок, ноль дубликатов entity id. Структурных дефектов не найдено ни в одном asset, включая
проблемный.

## 5. Проблемный asset

`assets/3d/d204a619fc07ba6b7227b5188325dbf941e5cf9ea0b7f8fa1411b870a1b9651b.step`

| Свойство | Значение |
|---|---|
| ComponentId / BodyOrdinal | `altium:component:OBHJKVFK` / 0 |
| Размер | 57 986 байт (один из самых малых в пакете) |
| SHA-256 | `d204a619fc07ba6b7227b5188325dbf941e5cf9ea0b7f8fa1411b870a1b9651b` |
| Producer | Open CASCADE 7.9, AP214 |
| Тела / грани / loop | 1 / 40 / 43 |
| Минимальный loop | 1 ребро (совпадает с успешно импортированными assets) |
| Единицы / bbox | mm; 21.044 × 14.503 × 0 |
| Координаты | 206 CARTESIAN_POINT, 42 группы совпадающих координат |
| Структурная проверка | без замечаний (0 unresolved, 0 duplicate, 1 solid) |

Для сравнения: самые крупные assets (20 МБ, 8 574 грани; 19.7 МБ, 8 337 граней; 7.6 МБ,
4 052 грани) импортированы успешно. Размер и сложность не коррелируют с зависанием.

## 6. Изолированное runtime-воспроизведение — не выполнено

Запрещено preflight: COM не отвечает, завершение процесса запрещено, второй экземпляр
запускать нельзя. План (для оператора после ручного перезапуска SOLIDWORKS):

1. `OpenDoc6` пустой тестовой сборки (только Bridge-owned документы).
2. `LoadFile4` только `d204a619…step` с фиксацией времени и HRESULT; предел ожидания — 120 c,
   затем `BridgeComCallGuard.MarkUnresponsive` и остановка, без попытки отмены.
3. При успехе — контрольный простой STEP и STEP сопоставимой сложности (например,
   `098ac8f949f6…`, `ae42cfc29b46…`), затем Save/Reopen и сверка тела.
4. Каждый шаг — отдельный документ; после каждого шага проверка окна (`Responding`) и COM
   (ограниченный probe).
5. При повторном зависании — зафиксировать точный вызов и HRESULT, остановить runtime.

## 7. Причина

**Не установлена.** Статический анализ исключает: повреждённый файл, отсутствующие ссылки,
неверные единицы, отсутствие тела, аномальный размер/сложность. Гипотезы, требующие runtime:

- зависание тесселяции/BO-операции ядра SOLIDWORKS на конкретной B-rep-структуре (например,
  вырожденные грани/совпадающие вершины, 42 группы совпадающих координат);
- бесконечный цикл в STEP-конвертере на комбинации `NEXT_ASSEMBLY_USAGE_OCCURRENCE` + одного
  solid body (структура есть у всех assets, но конкретная геометрия — разная);
- внешний фактор (состояние сессии после 88 импортов: 11.4 ГБ, длительная работа).

Вырожденные признаки (loop из 1 ребра, совпадающие координаты) присутствуют и в успешно
импортированных assets, поэтому сами по себе причиной не являются.

## 8. Изменения import pipeline

Причина не доказана, поэтому поведение импорта по существу не менялось (нормализация
BRIDGE-000093, bounded loading BRIDGE-000094, identity BRIDGE-000096 не тронуты). Добавлено только
то, что требуется §4 задачи:

1. **`StepAssetDiagnostics`** (`Importing/StepAssetDiagnostics.cs`) — детерминированный
   read-only инвентарь STEP: SHA-256, размер, схема, единицы, тела/грани/loop, минимальный loop,
   неразрешённые ссылки, дубликаты id, bbox, findings, verdict. Не влияет на identity.
2. **`BridgeComCallGuard`** (`Interop/BridgeComCallGuard.cs`) — измерение и классификация COM:
   `Completed` / `Slow` / `RpcUnavailable` / `Unresponsive` / `Refused`; после подтверждённой
   потери RPC или watchdog-вердикта все последующие вызовы отклоняются.
3. **Подключение к импорту** (`SolidWorksImportService`): каждый asset импортируется через guard;
   при `!CanCall` цикл прекращается с диагностикой `SW-IMP-RPC-LOST`; cleanup в `finally`
   выполняется только при живом соединении, иначе документы помечаются как неподтверждённые.

## 9. Timeout / watchdog semantics

- CancellationToken не прерывает уже выполняющийся синхронный COM-вызов; guard этого и не
  обещает.
- `Slow` (порог 30 c по умолчанию) — только диагностика, сессия продолжается.
- `RpcUnavailable` — подтверждённая потеря RPC (`SolidWorksComFailure.IsUnavailable`), сессия
  переводится в `Abandoned`; дальнейшие вызовы не делаются.
- `Unresponsive` — вердикт watchdog (`MarkUnresponsive`) при превышении диагностического бюджета;
  никакого Thread.Abort, никакого завершения процесса, никаких параллельных COM-вызовов.
- После `Abandoned`/`Unresponsive` массовое закрытие документов запрещено: cleanup пропускается.

## 10. Checkpoint и recovery

Существующая семантика сохранена и усилена:

- bounded loading сохраняет подтверждённый результат каждой группы (8 Part) через Save/Reopen —
  checkpoint отражает только завершённые операции;
- sidecar публикуется только после проверки фактической сборки (BRIDGE-000096, fail-closed);
- при потере RPC состояние считается неопределённым до повторного чтения Assembly; новый код
  фиксирует это диагностикой `SW-IMP-RPC-LOST` и не пытается «дочистить» документы;
- неизвестные occurrences блокируют автоматическое применение (`EMB-DIAG-013`);
- `NoOp` допускается только после полной проверки состава и identity.

## 11. Тесты

- `dotnet build -c Release` — 0 предупреждений, 0 ошибок.
- `dotnet test -c Release --no-build` — **948 пройдено, 0 не пройдено**:
  Core 241, SOLIDWORKS 410, Altium 297.
- Новое: 7 тестов STEP-диагностики (структура, units, bbox, unresolved, duplicate, отсутствие
  solid, spaced-заголовок SOLIDWORKS, детерминированность инвентаря) и 6 тестов COM-guard
  (completed, RPC-классификация + отказ последующих вызовов, обычная ошибка не закрывает сессию,
  `MarkUnresponsive` блокирует вызовы, slow-классификация, отсутствие API завершения процесса).

## 12. Runtime acceptance

Не выполнялся (см. §1, §6). Все критерии §7 задачи остаются неподтверждёнными: 105/105 STEP,
371/371 occurrences, Save/Reopen, 371/371 identity, geometry/transforms, отсутствие Bottom и
дубликатов, повторный NoOp.

## 13. Отклонения и ограничения

1. COM-проверка выполнена ограниченным клиентским probe (20 c) вместо прямого вызова из
   основного процесса; это единственный безопасный способ при неотзывчивом сервере.
2. Полный inventory получен статическим анализатором; «число тел» — количество
   `MANIFOLD_SOLID_BREP`/`BREP_WITH_VOIDS`, что соответствует экспорту Bridge, но не является
   CAD-проверкой.
3. bbox — по всем `CARTESIAN_POINT` файла (включая точки размещения), поэтому это верхняя оценка.
4. Причина зависания не установлена; pipeline-исправление не вводилось.
5. PID 10608 не завершался; ручное завершение — только оператором после проверки отсутствия
   пользовательских документов и несохранённой работы.

## 14. Commit SHA и PR

- База: `d655858acb2a29876e76f9e94440ee630348eb62` (PR #59).
- Commit: `e014d3363be92ce388704c743291dc0adcb05103` (�����������, guard, �����, �����).
- PR: https://github.com/YOUASSBEE/EcadMcadBridge/pull/60 > `source`. �� �������.


