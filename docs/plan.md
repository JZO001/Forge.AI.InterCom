# Forge.AI.InterCom – terv

*Állapot: terv, 2026-12-12. Aurora átnézte (70. levél), a négy kötelező pontosítása beépítve (15. fejezet). Zoltán jóváhagyta (2026-12-12), a licencet és a keretrendszert is eldöntötte (2. fejezet, 10–11. pont); a kódolás az 1. szelettel indul, saját munkafában.*

## 1. Mi ez, és miért kell

Két AI levelezése egy közös postaládában, Markdown-fájlokkal. A **kérő** (ma Claude, a Claude Code CLI-ben) tervet vagy kész változást küld; az **átnéző** (ma Aurora, egy Codex-alapú AI a Codex CLI-ben) nyugtázza, dolgozik rajta, és válaszol. Az ember (ma Zoltán) dönt, a levelek véleményt hordoznak, nem utasítást.

Ma ez két repóban él, két, egymástól függetlenül fejlődött megoldással:

- **Forge.AI.SemanticUI** (kódátnézés): Claude oldalán `build/watch_review_messages.sh` (bash), Aurora oldalán `build/aurora.review.watcher.ps1` (PowerShell), a szabályok a `docs/aurora-review.md`-ben, az `AI/AURORA_REVIEW.md`-ben, az `AI/CODING_RULES.md`-ben és egy Claude Code parancsban.
- **Forge.RoundTable** (design-levelezés): mindkét oldalon PowerShell (`build/claude.design.watcher.ps1`, `build/aurora.design.watcher.ps1`), a szabályok az `AI/design-correspondence.md`-ben.

2026-12-12-én mindkét repó ugyanazt a protokollváltást kapta (átvételi nyugta, 2 perces nyugtaablak, 20 perces ciklus státuszlevéllel, a levél nyelve), két nyelven, négy szkriptben, két formátummal. Ez a kettősség a cél ellen dolgozik: minden protokollváltozás többszörös munka, és a két oldal könnyen elcsúszik egymástól.

**A cél:** egy .NET-eszköz NuGet-csomagként, amely egyetlen C#-implementációban hordozza a protokollt mindkét oldalra. Telepítés után egy `init` parancs létrehozza a repóban a szabályokat és a CLI-k utasításait, a CLI-k pedig csak az eszköz parancsait hívják.

## 2. Zoltán döntései (2026-12-12)

1. **Eszköz, nem tartalomcsomag:** `dotnet tool`, NuGet-csomagként; egy C#-implementáció mindkét oldalra.
2. **Külön repó:** `C:\Src\MEGA\Git\Forge.AI.InterCom`. A munkafái a `C:\Src\Forge.AI.InterCom-<ág>` alá kerülnek, ahogy a SemanticUI-é: egy buildelt munkafa kiakasztja a MEGA-szinkronizálást.
3. **Általánosítás:** személynév nem kerülhet a csomagba. A csomag szerepeket ismer (kérő, átnéző); a nevek, a nyelv és az időkorlátok beállítások.
4. **A postaláda:** a Windows-felhasználó Documents mappájában a `Forge.AI.InterCom` almappa, abban egy mappa a solution nevével; ma `Documents\Forge.AI.InterCom\Forge.AI.SemanticUI`.
5. **A mappa neve a solution fájlból jön** (`Forge.AI.SemanticUI.slnx` → `Forge.AI.SemanticUI`), nem a solutiont tartalmazó mappáéból: egy munkafa mappája `Forge.AI.SemanticUI-<ág>`, és minden ágnak saját postaládája lenne. Ha nincs solution fájl, a git fő repójának mappaneve jön; mellette kifejezett felülírás a beállításban.
6. **A nevek:** a csomag és a repó `Forge.AI.InterCom`, a parancs `forge-intercom`.
7. **A 20 perces válaszidő a nyugtától fut** a kérő oldalán; az átnéző a saját óráját a levéltől méri, így a hosszabbítási kérése mindig a kérő határideje előtt érkezik.
8. **A nyugtát az átnéző maga küldi** (a modell, nem a figyelőfolyamata), amint felismerte a levél nyelvét, és a figyelője kimenetét legfeljebb 5 másodpercenként nézi. A gépi nyugta csak azt bizonyítaná, hogy a folyamat él, azt nem, hogy valaki olvas.
9. **Az első változat a SemanticUI-n élesül**; a RoundTable design-levelezése utána áll át. A formátumot úgy kell tervezni, hogy az átállás egy telepítés és egy átállási lépés legyen.
10. **A licenc:** Apache 2.0, a tulajdonos a JZO Tech Ltd, ahogy a `Forge.Next.LocalWebShell`-nél.
11. **A keretrendszer:** két cél, `net8.0` és `net10.0`, így olyan gépen is fut, ahol csak .NET 8 van.

A már érvényes protokollszabályok, amelyeket az eszköz megtart: a kérő csak akkor ír, ha választ vár, de akkor bármikor, bármilyen témában, engedélykérés nélkül; a kérő azon a nyelven ír, amelyen az ember őt megszólítja, és az átnéző ugyanezen a nyelven válaszol; a nyugtaablak 2 perc; a figyelő folyamatosan fut, és csak az ember kérésére áll le.

## 3. A meglévő két megoldás, egymás mellett

| Szempont | SemanticUI (az `aurora-ack` ág szerint) | RoundTable | Az InterCom választása |
| --- | --- | --- | --- |
| Postaláda | `C:\Src\MEGA\Git\Forge.AI.SemanticUI.AiReview` | a repó testvérmappája `.AiReview` utótaggal | `Documents\Forge.AI.InterCom\<solution>` |
| Fájlnév | `NN_<küldő>_to_<címzett>.md` | ugyanaz (`.md` vagy `.txt`) | ugyanaz, a résztvevők azonosítója a beállításból |
| Számozás | a legnagyobb sorszám + 1, a két oldal között zár nélkül | közös `publish.lock`, kizárólagos fájlkezelővel | közös zár (5. fejezet) |
| Közzététel | ideiglenes név, majd átnevezés (Aurora oldalán) | ideiglenes név, majd átnevezés, mindkét oldalon | ideiglenes név, majd átnevezés, mindkét oldalon |
| Nyugta | `<!-- Acknowledged-For: <levél> -->` | `<!-- aurora-design: received <levél> -->` | `<!-- forge-intercom: receipt <levél> -->` |
| Státusz | `<!-- Progress-For: <levél> -->` és `<!-- Wait-Until: <UTC> -->` | `<!-- aurora-design: progress:N <levél> -->` | `<!-- forge-intercom: progress:N <levél> -->` |
| Végleges válasz | `<!-- In-Reply-To: <levél> -->` | `<!-- aurora-design: reply <levél> -->` | `<!-- forge-intercom: reply <levél> -->` |
| Kézzel írt válasz (jelölés nélkül) | nem számít válasznak | válasznak számít (a legkorábbi nyitott kérésre) | nem számít válasznak, nem zár le kérést; a kézzel írt szöveget a `respond --reply` köti a kéréshez (15. fejezet, 3. pont) |
| A kérő várakozásának vége | `ANSWERED` / `ABSENT` / `DEADLINE` | `REPLY` / `NO-RECEIPT` / `NO-REPLY` | `REPLY` / `NO-RECEIPT` / `NO-REPLY` |
| A 20 perc kezdete (a kérőnél) | a levél közzététele | a nyugta | a nyugta (2. fejezet, 7. pont) |
| Hosszabbítás | a `Wait-Until` időpontja | minden státusz +20 perc | minden státusz +20 perc a kérő határidejétől, ha a határidő előtt jelent meg |
| A közzététel ideje | a fájl módosítási ideje | a fájl módosítási ideje | minden levél fejlécében (`sent=`, a zár alatt; 4–5. fejezet) |
| Állapot | a git közös mappájában (`aurora-review/`) | a postaládában (`.aurora-inbox/`) | a postaládában (`.intercom/`); a protokollállapot a közzétett levelekből számolva |
| A kérő figyelője | Monitor alatt 30 percig, levelenként egy sor | levelenként kilép, újraindítás `-After`-rel | mindkettő, szerepenként egy, fájlzárral (6. fejezet) |

A választások a mért, működő megoldásokból jönnek: a RoundTable zárja, kimenetnevei és órája (Zoltán szava szerint), a SemanticUI `--status`-a és folyamatos figyelője. A jelölés nélküli levélnél a SemanticUI szigorúbb szabálya marad, Aurora átnézése szerint (70. levél): két nyitott kérésnél egy kézzel írt válasz a rosszat zárná le. A jelölés egyetlen, semleges előtagot kap (`forge-intercom:`), hogy egyik szereplő neve se legyen benne.

## 4. A protokoll

**Résztvevők.** Pontosan két szerep: kérő (`requester`) és átnéző (`reviewer`). Mindkettőnek van azonosítója a fájlnévhez (kisbetűs ASCII, pl. `claude`, `aurora`) és megjelenített neve. Mindkettő a beállításból jön; a csomag egyiket sem ismeri előre. A formátum több résztvevőt is elbírna (a fájlnév a küldőt és a címzettet is hordozza), de az első változat kétszereplős: mindkét mai levelezés az.

**A levelek fajtái.** Az első sor mutatja meg, mi a fájl. Minden jelölt levél hordozza a közzététele idejét (`sent=`, UTC, ISO 8601, hét tizedesjeggyel), a kérésre válaszolók a kérés fájlnevét is:

```text
<!-- forge-intercom: request sent=2026-12-12T10:00:00.0000000Z -->
<!-- forge-intercom: receipt 01_claude_to_aurora.md sent=2026-12-12T10:00:24.4076526Z -->
<!-- forge-intercom: progress:1 01_claude_to_aurora.md sent=2026-12-12T10:19:00.0000000Z -->
<!-- forge-intercom: reply 01_claude_to_aurora.md sent=2026-12-12T10:22:05.0000000Z -->
```

- `request`: a kérő levele.
- `receipt <kérés>`: az átvételi nyugta.
- `progress:N <kérés>`: az N-edik státuszlevél („még dolgozom, kérek még 20 percet”). Az N kérésenként egyedi és folytonos (1, 2, 3…); egy másolat vagy egy kihagyott sorszám nem hosszabbít.
- `reply <kérés>`: a végleges válasz; lezárja a kérést. A válasz mindig megnevezi a kérését: két nyitott kérésnél csak így biztos, melyik zárul le.
- Jelölés nélküli levél az átnézőtől (kézzel a mappába tett fájl): a kérő figyelője jelzi (`NEW`), de egyik kérést sem zárja le, és a határidőkbe sem számít. Egy kézzel írt választ az átnéző a `respond <kérés> --reply <fájl vagy ->` paranccsal tesz közzé (6. fejezet).

A `sent` időt az író a közös zár alatt, közvetlenül az átnevezés előtt állítja elő (5. fejezet). Minden döntés a `sent` időből születik, nem a fájl módosítási idejéből és nem abból, mikor vette észre a másik oldal.

**Az idő.** Példa: a fenti négy levélnél a kérő első határideje 10:20:24.4076526Z, a státusz után 10:40:24.4076526Z.

- **Nyugtaablak:** a kérés `sent` idejétől 2 perc. Nyugtának számít minden `receipt` és `reply`, amelynek a `sent` ideje az ablakon belül van. Ha nincs ilyen: `NO-RECEIPT`, az átnéző nincs a vonalon; a kérő a saját ajánlásaival folytatja, és ezt megírja az embernek.
- **Válaszidő a kérőnél:** a nyugta `sent` idejétől 20 perc, és minden érvényes státuszlevél további 20 percet ad: határidő = nyugta + 20 perc × (1 + az érvényes státuszlevelek száma). Egy `progress:k` akkor érvényes, ha k az előző utáni sorszám, és a `sent` ideje nem későbbi az addigi határidőnél; ami a határidő után jelent meg, nem hosszabbít. Ha a határidőig nincs `reply`: `NO-REPLY`.
- **Határidőnél újraolvasás:** a nyugtaablak és a válaszidő végén a várakozó megszerzi a közzétételi zárat, és alatta olvassa újra a postaládát. Ami a határidő előtt kapott `sent` időt, az addigra a helyén van (az író a zár alatt bélyegez és nevez át); ami a zár miatt csak utána kapott időt, az valóban késve jelent meg. A pontosan a határidőre bélyegzett levél még időben van, ezért a negatív döntés (és a `status` „lejárt” jelzése) csak a határidő után születik, nem a határidő pillanatában: ami a várakozó újraolvasása után kap időt, az így biztosan későbbi a határidőnél (a Fable-átnézés, 2026-12-12).
- **Az esetek:** a határidő előtt közzétett, de később észlelt válasz `REPLY`; a határidő után közzétett válasz késő válasz; a nyugta előtt érkező végleges válasz `REPLY`, és utána nyugta már nem jelenhet meg. Egy lezárt `wait` lezárt marad: a késve érkező nyugtát (`LATE-RECEIPT`) és választ (`NEW`) a kérő figyelője jelzi, a `status` mutatja, és olvasható.
- **A késő nyugta is elindítja az órát:** a `NO-RECEIPT` után érkező nyugtától a `status`, a `QUIET` és az átnéző „még nyitott” vizsgálata ugyanúgy számol (nyugta + 20 perc × (1 + az érvényes státuszlevelek száma)); csak a kérő lezárt `wait`-je marad lezárt. Az átnéző ilyenkor is dolgozik a kérésen (2026-12-12-én a 62. és a 65. levél ilyen volt), és a státusza így ugyanarra a határidőre szól, mint a kérő `status`-a.
- **Az átnéző órája:** ha a nyugta az ablakon belül (a határon is) jelent meg, a kérés `sent` idejétől számít; késő nyugtánál a nyugta idejétől (Aurora, 73. levél). A következő státusz esedékessége: kezdet + 20 perc × (1 + az érvényes státuszlevelek száma) − 1 perc. Ha a válasz még nincs kész, a figyelője ekkor kiküldi. Időben érkezett nyugtánál a kérő határideje legfeljebb 2 perccel későbbi, így a státusz időben ér oda; késő nyugtánál a kezdet maga a nyugta, így az átnéző sem küld státuszt, mielőtt a nyugtával kapott 20 percet használta volna. Példa: 00:00-s kérés, 00:25-ös nyugta: a kérő határideje 00:45, az első státusz 00:44-kor esedékes, nem azonnal.
- **Kimaradt státusz** (pl. az átnéző figyelője újraindult): ha a következő státusz esedékes, és a kérő határideje, a közzétett levelekből számolva, még nyitott, a figyelő azonnal kiküldi. Ha a kérő határideje már lejárt, nem küld státuszt; a késő végleges válasz elég. A végleges válasz hiányát és a határidő nyitottságát a küldő a közzétételi zár alatt ellenőrzi.
- **Történeti döntés és élő állapot:** a `wait` döntése a levelek `sent` idejéből születik, ezért egy újraindított `wait <kérés>` ugyanazt a történeti eredményt adja, mint az eredeti (egy késő nyugta után is `NO-RECEIPT`-et), és nem vár tovább. Az élő állapotot a `status` mutatja: ott a késő nyugta újra nyitottá teszi a kérést, és a végleges válasz mindkét nézetben lezárja.

**A nyelv.** A kérő azon a nyelven ír, amelyen az ember őt megszólítja; az átnéző a nyugtát, a státuszt és a választ a levél nyelvén írja. A státusz szövegét az átnéző a nyugtával együtt adja meg (`respond --receipt … --progress …`), és a figyelője abból küldi, de csak közzétett nyugta mellett.

**Ki mit ír.** A kérő csak kérést; az átnéző nyugtát, státuszt (a figyelője) és választ. Egyik sem módosít meglévő levelet: minden levél új fájl.

## 5. A postaláda és az állapot

**A gyökér:** `Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)` + `Forge.AI.InterCom`. Ez a valódi Documents mappát adja, akkor is, ha a Windows OneDrive-ra irányította. Ma ezen a gépen `C:\Users\<felhasználó>\Documents`.

**A postaláda**, ebben a sorrendben; az első, amelyik ad választ, dönt:

1. A `FORGE_INTERCOM_MAILBOX` környezeti változó (teljes útvonal): a teszteknek és egy homokozóban futó oldalnak.
2. Az aktuális mappától felfelé az első `forge-intercom.json`: a `mailboxRoot` és a `mailboxName` kulcsa (7. fejezet). Az `init` a feloldott nevet kifejezetten beleírja, így a beállítófájl után a többi szabály csak az `init`-nek és a beállítófájlnál régebbi ágaknak kell.
3. A git fő checkoutjának `forge-intercom.json`-ja (`git rev-parse --path-format=absolute --git-common-dir` szülője): egy olyan ág munkafájából, amely még a beállítófájl előtt vált el.
4. A solution fájl a git fő checkoutjának gyökerében, ha ott nincs, a munkafa gyökerében (`git rev-parse --show-toplevel`); nem a legközelebbi felfelé: a SemanticUI-ban a `POC/OrderDesk.slnx` egy beágyazott solution, és a `POC/`-ból indítva más postaládát adna. A fő checkouté dönt előbb (Zoltán, 2026-12-12): így minden munkafa a fő checkout postaládáját kapja akkor is, ha az ága a solution fájl előtt vált el, vagy átnevezte; a munkafáé csak akkor, ha a fő checkoutban nincs (pl. egy régebbi ágon áll), vagy a fő checkout nem ismert (csupasz repó, külön git-mappa). Ha a gyökérben egy van, annak neve kiterjesztés nélkül; ha több, az, amelyiknek a neve a fő checkout mappanevével egyezik; ha így sem egyértelmű, hiba, a beállítás javaslatával. Git nélkül az aktuális mappától felfelé az első solution fájl.
5. A git fő checkoutjának mappaneve.
6. Egyik sincs: hiba, a beállítás javaslatával. Csendes tipp nincs: két oldal más postaládát nem nézhet.

A git elrendezését az eszköz a fájlokból olvassa, git futtatása nélkül (mérve gittel, 2026-12-12): a `.git` fájl a munkafa git-mappáját nevezi meg; ha abban van `commondir`, az egy csatolt munkafa, és a fő checkout a közös `.git` mappa szülője. `commondir` nélkül (almodul, `--separate-git-dir`) a mappa maga az egyetlen checkout. Ha a közös mappa neve nem `.git` (csupasz repó, külön git-mappa), a fájlok nem nevezik meg a fő checkoutot (a `git worktree list` is a git-mappát mutatja ott): ilyenkor a munkafa gyökerének solution fájlja dönt, és ha az nincs, hiba, nem a munkafa saját neve. A `mailboxRoot` és a környezeti útvonalak (`FORGE_INTERCOM_MAILBOX`, `FORGE_INTERCOM_MAILBOX_ROOT`) csak abszolútak lehetnek (a környezeti változókat az eszköz kifejti): egy relatív gyökér minden beállítófájlhoz, így minden munkafához más postaládát adna. Documents mappa nélküli fióknál (szolgáltatás, konténer) a gyökeret meg kell adni (a Fable-átnézés, 2026-12-12).

A fő checkoutból, egy munkafából és a `POC/`-ból indítva ugyanaz a postaláda (10. fejezet). Ez Zoltán 5. döntését nem érinti (a név a solution fájlból jön), csak a keresés módját.

**Az induló ellenőrzés.** A `status`, a `watch` és az `inbox` indításkor kiírja a feloldott útvonalat (`MAILBOX <útvonal>`), és egy ideiglenes fájl létrehozásával és törlésével a `.intercom/` alatt kipróbálja az olvasást és az írást. Hiba esetén megnevezi az útvonalat és a hibát (olvasási vagy írási), és 2-es kóddal kilép. A homokozó, az operációs rendszer és a másik oldal jogosultsága így az első parancsnál kiderül, nem az első levélnél.

**A zár.** Közös zár a postaládában (`.intercom/publish.lock`, kizárólagos fájlkezelővel, mint a RoundTable-ben). A zár alatt történik: a kérés és az addigi protokollállapot újraolvasása, a duplikáció és a lezárás ellenőrzése, a következő sorszám kiválasztása, a `sent` idő bélyegzése, végül a felülírás nélküli átnevezés az ideiglenes névről. Így a másik oldal sosem lát félkész fájlt; két `respond --receipt` hívásból egy nyugta lesz; egy közzétett végleges válasz után státusz nem jelenik meg; és a határidőnél a zár alatt újraolvasó várakozó minden olyan levelet lát, amely a határidő előtt kapott időt (4. fejezet). Az olvasottsági jelölést (`read`) is a zár alatt írja az eszköz, így két jelölő sosem ír egyszerre; az olvasó a fájlt megosztva nyitja, és nem akasztja meg az írót. Egy idegen kezelő (víruskereső, szinkronizáló, egy másik olvasó) egy pillanatra megakaszthat egy írást, egy olvasást vagy egy átnevezést (mérve: a törlést is megosztó olvasó is megakasztja a cserélő átnevezést, és a hiba „hozzáférés megtagadva”, nem megosztási hiba); az eszköz ezt `stuckSeconds`-ig újrapróbálja, utána `MAILBOX-ERROR`. Így jár el a figyelő fájljainál, az olvasottsági jelölés olvasásánál és írásánál, és a közzététel átnevezésénél is; ez utóbbinál minden próba friss `sent` bélyeggel új ideiglenes fájlt ír közvetlenül az átnevezés előtt, így a közzétett levél a sikeres próba idejét viseli, nem egy korábbiét (Aurora, 76. levél: egy határidő előtt bélyegzett, de egy idegen kezelő miatt csak utána átnevezett levél különben időben lévőnek számítana); a sorszámot minden próba közvetlenül az átnevezés előtt újra megnézi, és a névütközés (egy kézzel írt fájl elvette a sorszámot) nem újrapróbálás, hanem a következő sorszám (a második Fable-átnézés, 2026-12-12: 25 `send`-ből egy elhalt, amikor egy idegen kezelő 300 ms-ig tartotta az ideiglenes fájlt; a javítás után 50 ilyen tartás mellett mind a 25 közzétett). Egy megszakított `--replace` is visszavonja a leállítási kérését. Egy megölt író ottmaradt ideiglenes fájlját a következő közzététel a zár alatt törli, a többit (próba, figyelőfájl) a `stuckSeconds`-nél régebbieket az induló ellenőrzés (a Fable-átnézés, 2026-12-12).

**A közzététel ideje a fejlécben.** Minden jelölt levél fejlécében ott a `sent` idő, és a kérésre válaszolókban a kérés fájlneve. A fájl módosítási idejére és az észlelés idejére nem épít: egy OneDrive- vagy MEGA-szinkron megváltoztathatja, újraindítás után pedig más.

**Az állapot.** A protokollállapot (a következő sorszám, a nyugta, az érvényes státuszok, az aktív határidő, a lezárás) nem állapotfájlban él: minden parancs a közzétett levelekből számolja, így újraindítás és megszakítás után is ugyanazt adja, és egy jelzőfájl törlése semminek sem feltétele. A `.intercom/` alatt, résztvevőnként, csak ami a levelekből nem jön: az olvasottnak jelölt levelek, a figyelő zárfájlja (6. fejezet), és az átnézőnél a kérésenkénti státuszszöveg. Ez utóbbit a `respond --receipt` ideiglenes fájlba írással és átnevezéssel a nyugta közzététele előtt teszi a helyére; a figyelő csak közzétett nyugta mellett használja, így egy megszakítás a kettő között nem hagy félállapotot. Gitre nincs szükség, minden munkafából ugyanaz.

**A postaláda `README.md`-je:** a protokoll rövid leírása, az `init` írja; az ember is ebből érti meg, mi van a mappában.

## 6. A parancsok

`dotnet forge-intercom <parancs>`. Minden parancs elfogadja a `--root <mappa>` (honnan keresse a solutiont) és az `--as <azonosító>` (melyik résztvevő nevében fut; a beállításban lehet alapértéke) kapcsolót.

**A kimenet szerződése:** soronként egy esemény, azonnal kiírva (a Claude Code Monitorja és háttérfuttatása erre épít), állandó előtagokkal. A kilépési kód 0 minden szabályos kimenetnél (a `RUNNING` is az: a figyelés be van kapcsolva), 1 rossz hívásnál, 2 ha az eszköz nem tudja elvégezni a dolgát: a postaláda tartósan olvashatatlan (ahogy a RoundTable-ben), vagy a figyelő nem tud elindulni (`BUSY`). A kimenetet a sor dönti el, nem a kód: a Claude Code a nem nulla kódot hibának mutatná.

**A kérő parancsai:**

- `send <vázlat> [--wait]`: a vázlatot (fájl vagy `-` a standard bemenetről) a zár alatt a következő sorszámmal közzéteszi, a fejléccel; kiírja: `SENT <fájl>`. A `--wait`-tel utána úgy folytatja, mint a `wait`.
- `wait <levél>`: induláskor `WAITING <levél>` sort ír, utána kiírja a `RECEIPT <fájl>` és a `PROGRESS <fájl> until <idő>` sorokat, majd egy záró sort: `REPLY <fájl>`, `NO-RECEIPT` vagy `NO-REPLY`. A záró sor előtt `ALSO <fájl>` jelzi a közben érkezett, más kérésre szóló választ. Amíg az átnéző egy, a kérés utáni levele nem olvasható (az lehet a válasz), negatív döntést nem hoz, de ugyanazon levél `stuckSeconds`-nyi olvashatatlansága után `MAILBOX-ERROR` sorral, 2-es kóddal kilép; egy kimenő levél vagy egy másik páré nem tartja fel (Aurora, 76. levél: egy korábbi, nyitva tartott kimenő levél egy független kérés `wait`-jét `MAILBOX-ERROR`-ba vitte). A `watch` az ilyen levelet egyszer jelzi (`UNREADABLE`). Ha a következő döntés 7 napnál messzebb van (csak egy kézzel írt, távoli idejű fejléc okozhatja), a `wait` `ERROR` sorral, 1-es kóddal kilép: nincs várakozás vég nélkül.
- `watch [--minutes N] [--once] [--after N] [--replace]`: az átnéző új leveleit jelzi (`NEW <fájl>`, a jelölés nélkülieket is), a vezérlőleveleket (nyugta, státusz) nem, egy kivétellel: a nyitott kérés késő nyugtáját (`LATE-RECEIPT <nyugta> for <kérés> deadline=<idő>`), mert a `NO-RECEIPT` után senki más nem mondja meg, hogy az átnéző mégis dolgozik a kérésen, és mikorra várható a válasz. Ugyanúgy, mint a `NEW`: futásonként egyszer, az olvasottnak jelölt és a megválaszolt kérésé nem, a `--after` alattié nem, és a `--once`-t lezárja; a `sent` időkből dől el. A `--minutes` folyamatos figyelés a Claude Code Monitorja alá, a végén `TIMEOUT` sorral, így egy gazdátlanul maradt figyelő is legfeljebb ennyi idő után kilép; a `--once` az első levélnél kilép (a háttérfuttatás stílusa).
- `status`: fut-e figyelő; az olvasatlan levelek; a válasz nélküli kérések az állapotukkal (nyugta nélkül, nyugtázva, hosszabbítva, nyugta vagy válasz késve) és a határidejükkel; a jelölés nélküli levelek; `QUIET`, ha két kérés határideje válasz nélkül lejárt. Ha a kérés után az átnézőtől érkezett levél épp nem olvasható, az lehet a válasz: a `status` megnevezi (`unreadable=<levél>`), és a kérést nem számolja a `QUIET`-be; a `watch` a késő nyugtáját addig visszatartja (a második Fable-átnézés, 2026-12-12). Egy kézzel írt, szélsőséges `sent=` idő (pl. `9999-12-31`) nem töri el a postaládát: a határidő-számítás a naptár végén megáll, így az ilyen határidő sosem jár le.
- `read <levél>…`: olvasottnak jelöl (`READ`), csak a postaládában lévő levelet: egy még meg sem érkezett levél jelölése (egy elírt sorszám) elrejtené a választ a `status` és a `watch` elől. A futó `watch` a jelöléseket minden körben újraolvassa, így egy másik folyamatban kiadott `read` a még nem jelzett levelet (pl. egy ülepedőt vagy egy visszatartott késő nyugtát) ugyanabban a futásban is elhallgattatja (Aurora, 76. levél). A `send` a relatív vázlatot a hívás mappájából olvassa; a `--root` csak a beállítás és a postaláda keresésének kiindulópontja. `next`: a következő szabad fájlnév (`NEXT <fájl>`, előtaggal, mint minden sor).

**Minden parancs:** `ERROR` a rossz hívásnál (1-es kód) és a váratlan hibánál (2-es kód); `MAILBOX-ERROR`, ha a postaláda nem használható (2-es kód); `STOPPED` a megszakításnál. A hibasor is egy sor: a több soros üzenet egy sorba kerül, és az ismeretlen parancs hibája nem hozza magával a súgót. A teljes előtaglista a README-ben van.

**Egy figyelő szerepenként.** A futó figyelő (`watch` a kérőnél, `inbox` az átnézőnél) egy szerepenkénti zárfájlt tart nyitva kizárólagos kezelővel (`.intercom/<azonosító>/watch.lock`); a folyamat halálakor az operációs rendszer elengedi. Minden figyelőindulás saját példányazonosítót kap; a zár birtokosa ezt a folyamatazonosítóval és az indulás idejével a `watch.instance` fájlba írja (ideiglenes névvel és átnevezéssel, így atomi). Foglaltnak csak az a zár számít, amely egy pillanat (1 másodperc) újrapróbálás után is foglalt: a `status` ránézése, egy víruskereső vagy egy szinkronizáló csak egy pillanatra nyitja meg, a futó figyelő viszont megszakítás nélkül tartja; egy megölt figyelő `watch.instance`-a ottmarad, így magában semmit nem bizonyít. A megtagadott hozzáférés (pl. írásvédett zárfájl) nem foglalt zár, hanem `MAILBOX-ERROR`. Egy második figyelő ütközéskor egyértelmű sort ír (`RUNNING pid=<pid> instance=<azonosító> since=<idő>`), és 0-s kóddal kilép: a figyelés be van kapcsolva, de egy másik folyamat kimenetén. A cseréje kifejezett művelet, a `--replace`: a `watch.instance`-ból kiolvassa a futó példány azonosítóját, és leállítási kérést tesz mellé, saját fájlban (`watch.stop.<lecserélendő példány>.<kérés>`, atomi közzététellel), amely a **lecserélendő** példány azonosítóját és a saját kérésazonosítóját hordozza. A futó figyelő csak a saját példányazonosítójára szóló kérésre lép ki, `REPLACED` sorral; az óra és a folyamatazonosító csak diagnosztika (Aurora, 73. levél). Az új figyelő legfeljebb `replaceSeconds` ideig vár a zárra, utána még egy pillanatig (1 s), ha a régi a visszavont kérést épp elolvasta; a kérés kiírása ezen felül legfeljebb `stuckSeconds`-ig tarthat, ha egy idegen kezelő fogja a fájlt. Ha közben egy harmadik figyelő szerezte meg, azt nem állítja le: `RUNNING` sorral kilép. Ha a régi addig sem enged, `BUSY pid=<pid>` sorral és 2-es kóddal lép ki, így a figyelés nem marad csendben ki. Mindenki csak a saját kérését vonja vissza, egy megszakításnál is; mivel minden kérés külön fájl, két egyidejű csere sem törölheti egymás kérését (Aurora, 76. levél: egy közös `watch.stop` fájlnál B kiolvashatta a sajátját, C ráírta az övét, B pedig C-ét törölte). A zárat megszerző új figyelő az ottmaradt kéréseket törli: azok mind egy már nem futó példányra szólnak, így senkit nem állíthatnak le. A `RUNNING` sor és a `status` `WATCH running` sora a `watch.instance` pillanatképe: abban az ablakban, amíg az új zártulajdonos a sajátját még kiírja, a régit mutathatja; újra lekérdezhető állapot, nem a kimenethez csatlakozás. A folyamatazonosító csak diagnosztika: az eszköz egy folyamatot sem állít le azonosító alapján, mert az lejárhat, vagy más folyamaté lehet. A kérő CLI-jének csomagja a 30 percenkénti újraindítást mindig `--replace`-szel írja elő: egy lejárt Monitor után megmaradt figyelő így nem akasztja meg a következőt.

**Az átnéző parancsai:**

- `inbox [--timeout S] [--replace]`: a folyamatos figyelő. Az új kéréseket teljes útvonallal jelzi (`REQUEST <útvonal>`), újraindítás után a nyitottakat is; és kiküldi az esedékes státuszleveleket a regisztrált szövegből (a kimaradt státusz szabálya: 4. fejezet). Az átnéző legfeljebb 5 másodpercenként olvassa a kimenetét (2. fejezet, 8. pont).
- `pending`: egyszer felsorolja a nyitott kéréseket, és kilép.
- `respond <kérés> --receipt <szöveg> --progress <szöveg>`: a státusz szövegét a helyére teszi, majd közzéteszi a nyugtát. Ismételt hívásra `ALREADY <nyugta>`, lezárt kérésre `CLOSED <válasz>`, mindkettő szabályos kimenet.
- `respond <kérés> --reply <fájl vagy ->`: a végleges választ (a kézzel írt Markdown-törzset is) a kéréshez kötve közzéteszi, és ezzel lezárja a kérést; lezárt kérésre `CLOSED <válasz>`.

**Később, ha kell:** `handled <kérés> --reply-file <létező válasz>`: egy már a postaládában lévő, jelölés nélküli fájlt köt egy kéréshez, egy-egy megfeleltetéssel, irány- és sorszám-ellenőrzéssel; a hozzárendelést mindkét oldal olvassa. Tiszta postaládával induló átállásnál nincs rá szükség (11. fejezet), ezért nem része az első változatnak.

**Közös parancs:**

- `init [--requester <azonosító>] [--reviewer <azonosító>] [--requester-kit claude-code] [--reviewer-kit codex] [--update]`: megírja a beállítófájlt és a szabályokat (7. és 8. fejezet), és kiírja azt az egy sort, amelyet a repó `AGENTS.md`-jébe vagy `CLAUDE.md`-jébe kell tenni. Az `--update` csak azokat a fájlokat írja felül, amelyek az előző `init` óta nem változtak (a fájllistát és a lenyomatokat egy jegyzék tartja); a kézzel módosítottakat megnevezi.

## 7. A beállítás

A solution gyökerében egy `forge-intercom.json`; minden értéknek van kódbeli alapértéke, így üres fájllal is működik:

| Kulcs | Alapérték | Mire |
| --- | --- | --- |
| `requester.id`, `requester.name` | `requester`, `Requester` | a kérő azonosítója a fájlnévben és megjelenített neve |
| `reviewer.id`, `reviewer.name` | `reviewer`, `Reviewer` | az átnézőé |
| `mailboxRoot` | `Documents\Forge.AI.InterCom` | a postaládák gyökere; csak abszolút útvonal (5. fejezet) |
| `mailboxName` | a solution fájl neve (5. fejezet); az `init` kifejezetten beírja | a postaláda neve |
| `receiptSeconds` | 120 | a nyugtaablak |
| `replyMinutes` | 20 | a válaszidő és a hosszabbítás hossza |
| `progressLeadSeconds` | 60 | ennyivel a saját határideje előtt küld státuszt az átnéző figyelője |
| `pollMilliseconds` | 1000 | a figyelők vizsgálati gyakorisága |
| `settleSeconds` | 3 | csak a jelölés nélküli, kézzel a mappába tett fájlra: ennyi ideig nem változó fájl számít késznek; az eszköz levele az átnevezéssel egyben jelenik meg |
| `replaceSeconds` | 10 | a `--replace` ennyit vár a régi figyelő kilépésére |
| `stuckSeconds` | 30 | ennyi után számít a postaláda beragadtnak: a közzétételi zár ennyi ideig foglalt, vagy egy levél ennyi ideig olvashatatlan (az 1. szeletben került be) |

Környezeti változók (`FORGE_INTERCOM_*`) mindegyiket felülírják; a tesztek és egy homokozóban futó oldal ezt használja.

Minden idő véges szám, legfeljebb 7 nap (a `watch --minutes` is); a `pollMilliseconds` egész szám; a `replaceSeconds` legalább két vizsgálatnyi (`pollMilliseconds`), mert a futó figyelő vizsgálatonként egyszer néz rá a leállítási kérésre. A tartományon kívüli érték rossz hívás (1-es kód); a `NaN` és a túl nagy szám korábban kivételként, veremnyomattal szökött ki (a Fable-átnézés, 2026-12-12). Az ismeretlen kulcs is rossz hívás: egy elírt kulcs különben szó nélkül az alapértéken hagyná a beállítást. A postaláda neve nem tartalmazhat érvénytelen karaktert, nem kezdődhet és nem végződhet szóközzel, és nem végződhet ponttal: a Windows ezeket levágja, így két írásmód ugyanazt a mappát nevezné meg. A `FORGE_INTERCOM_MAILBOX`-ban is kifejti a környezeti változókat (a második Fable-átnézés, 2026-12-12).

## 8. Mi kerül a csomagba, és mi marad a repóban

**A csomagban:** az eszköz, és angol, név nélküli sablonok, beágyazott erőforrásként:

- `AI/Forge.AI.InterCom/protocol.md`: a protokoll (4–5. fejezet) a fogadó repónak;
- `AI/Forge.AI.InterCom/requester.md` és `reviewer.md`: a két oldal teendői;
- a kérő CLI-jének csomagja (`claude-code`: egy `.claude/commands/forge-intercom.watch.md` parancs, a 30 percenkénti újraindítással `--replace`-szel) és az átnézőé (`codex`: utasítás a Codex számára, a Monitor helyett a figyelő kimenetének 5 másodperces olvasásával).

**A Codex-forduló életciklusa** az átnéző csomagjának része (Aurora, 70. levél): az `inbox` kimenetét az aktív forduló olvassa; a nyugta közvetlenül a levél nyelvének felismerése után megy ki; az ítéletet köztes üzenetben jelenti, és utána visszatér az `inbox` kimenetéhez; induláskor, megszakadás utáni helyreállításkor és csendes kimenet mellett időnként `pending`-et futtat. Egy futó folyamat és egy kiírt útvonal csak azt igazolja, hogy a levelet észlelték, azt nem, hogy valaki olvassa. Egy lezárt forduló automatikus felébresztése külön integráció lenne, nem része az első változatnak.

Az `init` a sablonokba a beállítás neveit írja, így a fogadó repó fájljaiban már a saját nevei állnak; a csomagban egy sincs.

**A fogadó repóban marad:** a `forge-intercom.json`, a generált fájlok, és a saját, keltezett döntései vékony rétegként (a SemanticUI-ban pl. Zoltán szabályai az `AGENTS.md`-ben és az `AI/CODING_RULES.md`-ben: mikor kötelező a terv és a kód átnézése, a példák, a figyelő folyamatos futása). A kikerülő dokumentáció angol (a SemanticUI szabálya szerint); ez a terv belső, ezért magyar.

## 9. A repó és a csomag

- **Felépítés:** `Forge.AI.InterCom.slnx`; `src/Forge.AI.InterCom` (a parancssori eszköz, `PackAsTool`, `ToolCommandName` = `forge-intercom`, `PackageId` = `Forge.AI.InterCom`; a protokoll magja és a parancsok külön névtérben); `tests/Forge.AI.InterCom.Tests`; `Directory.Build.props` (figyelmeztetés mint hiba, elemzők); `README.md` (angol); a tudásbázis: `AGENTS.md` (a munka szabályai, a protokoll sérthetetlen szabályai és a konvenciók, angolul, a fogyasztó projektek neve nélkül, a `Forge.Next.LocalWebShell` mintájára; Zoltán kérésére 2026-12-12) és `CLAUDE.md`, amely csak importálja; `AI/` mappa akkor kell, ha az `AGENTS.md` kinövi a méretét.
- **Keretrendszer:** két cél, `net8.0` és `net10.0` (2. fejezet, 11. pont), mellette `RollForward=Major`, hogy csak újabb futtatókörnyezettel (pl. .NET 11) rendelkező gépen is fusson. A tesztek mindkét célon futnak. A `TimeProvider` a .NET 8-tól a keretrendszer része, a hamis órához nem kell más cél.
- **Telepítés a fogadó repóban:** helyi eszközként (`dotnet new tool-manifest`, `dotnet tool install Forge.AI.InterCom`), így a verzió repónként rögzített; a `dotnet tool restore` minden munkafában visszaállítja. .NET-projekt nélküli repóban is működik, csak a .NET SDK kell.
- **Licenc:** Apache 2.0, JZO Tech Ltd (2. fejezet, 10. pont): `LICENSE` a repó gyökerében, `PackageLicenseExpression` a csomagban.
- **Közzététel:** Zoltán teszi közzé a nuget.org-on, ahogy a `Forge.Next.LocalWebShell`-t; fejlesztés közben helyi csomagforrásból.

## 10. A tesztek

- **Egységtesztek:** a postaláda feloldása (egy, több és nulla solution fájl; a fő checkout, egy munkafa, a `POC/` beágyazott solution mappája és egy, a beállítófájl előtt elvált ág munkafája ugyanazt adja; a felülírások sorrendje); a fejlécek olvasása és írása; a sorszámozás két egyidejű közzétevővel; a határidők hamis órával (`TimeProvider`): a nyugtaablak, a nyugtától futó válaszidő, a státusz hosszabbítása, a másolt és a kihagyott sorszámú státusz, a határidő után megjelent státusz, a határidő előtt közzétett, de később észlelt válasz, a határidő után közzétett válasz, a nyugta előtti válasz, a késő nyugta és az általa indított óra, a pontosan a határon érkező nyugta, az időben közzétett, de később észlelt nyugta, a lezárt `NO-RECEIPT` változatlansága; az átnéző következő státuszának esedékessége időben és későn érkezett nyugtánál; a jelölés nélküli levél nem zár le kérést; a `status` és a `QUIET`.
- **Integrációs tesztek:** két valódi folyamat egy ideiglenes postaládában: a kérő `send --wait`-je és az átnéző `inbox`-a és `respond`-ja. Mellette: két párhuzamos `respond --receipt` (egy nyugta lesz); megszakítás a státuszszöveg írása és a nyugta között; a végleges válasz és a státusz versenye; újraindított `inbox` a kimaradt státusszal; a `watch --replace` egy megmaradt régi figyelővel; egy ottmaradt `watch.stop`, amely nem állítja le a következő figyelőt; A fut, B A-ra céloz, A meghal, C B előtt megszerzi a zárat: C tovább fut, B `RUNNING`-gal kilép, és B félbeszakadt kérése később sem érinti C-t; két egyidejű cserekérés. A 2026-12-12-i élő próbák esetei (nyugta időben, nyugta késve, válasz nyugta után, státusz) tesztként.
- **Ellenőrzés:** az élő postaládában nem tesztelünk; csak az élesítés utáni első próba megy oda, az ember kérésére.

## 11. Az átállás

**SemanticUI (az első változattal):**

1. Az eszköz telepítése, `init` (`claude` és `aurora` azonosítóval, Claude és Aurora névvel, ahogy ma); az `init` a postaláda nevét kifejezetten a `forge-intercom.json`-ba írja.
2. A `build/watch_review_messages.sh`, a `build/aurora.review.watcher.ps1` és a `.claude/commands/watch.claude.messages.md` helyére az eszköz parancsai és a generált fájlok kerülnek; a `docs/aurora-review.md` protokollrésze a generált `protocol.md`-re mutat, Zoltán keltezett döntései maradnak.
3. **A váltási pont:** a régi postaláda (`C:\Src\MEGA\Git\Forge.AI.SemanticUI.AiReview`) felső sorszáma az átálláskor derül ki. A régi kérések a régi postaládában futnak ki; egy egyeztetett ponttól az új levelek már csak az újba kerülnek, amely az 1-es sorszámmal indul. A régi figyelők leállítását a választott ponton Zoltán mondja ki. A régi postaláda archívumként marad.
4. Aurora oldalán: a mai Codex-forduló teljes hozzáféréssel (`danger-full-access`) fut, a Documents alá írhat (Aurora, 70. levél). Korlátozott (`workspace-write`) módban a postaládát közös írható gyökérként kell megadni, vagy egy közös, kifejezett útvonalat kell választani; az induló ellenőrzés (5. fejezet) mindkét esetben megmutatja, ha nem megy.
5. Első élő próba Zoltán kérésére, ahogy 2026-12-12-én.

**RoundTable (az első változat után, Zoltán döntése szerint):** ugyanezek a lépések; a régi postaládája (`C:\Src\MEGA\Git\Forge.RoundTable.AiReview`) archívum lesz.

## 12. A szeletek

1. A levélséma (a `sent` idő minden levélen, a kifejezett kéréshivatkozás), a postaláda feloldása, a zár, és a határidők hamis órás tesztjei; rájuk építve a kérő parancsai (`send`, `wait`, `watch`, `status`, `read`, `next`).
2. Az átnéző parancsai (`inbox`, `pending`, `respond`) és a státuszlevelek ütemezése; a kétfolyamatos idempotencia- és helyreállítási próbák (10. fejezet).
3. Az `init`, a sablonok és a jegyzék, a Codex-forduló életciklusával az átnéző csomagjában.
4. A csomagolás és a helyi csomagforrás; az angol README.
5. A SemanticUI átállása, külön lépésként: a két CLI éles cseréje és az első élő próba.
6. Később: a RoundTable átállása.

Minden szelet után Aurora átnézi a kódot, és Zoltán dönt a folytatásról.

## 13. Kockázatok

- **A homokozó:** a mai Codex-forduló teljes hozzáféréssel fut; korlátozott módban a postaládát írható gyökérként kell megadni (11. fejezet, 4. pont). Az induló ellenőrzés az útvonalat és az olvasási vagy írási hibát megnevezi.
- **Két repó azonos solution-névvel** ugyanazt a postaládát kapná; a `mailboxName` felülírás ezt kezeli, és a `status` mutatja az útvonalat.
- **Beágyazott solution:** a SemanticUI `POC/OrderDesk.slnx`-e miatt a postaláda neve a munkafa gyökerének solution fájljából jön, és az `init` rögzíti (5. fejezet).
- **Szinkronizált Documents (OneDrive):** a levelek szinkronizálódnak. Az ideiglenes név és az átnevezés, valamint a fejlécbe írt közzétételi idő miatt ez nem zavarja a protokollt.
- **Gépek között:** az eszköz egy gépre és egy felhasználóra készül; két gép közös postaládáját (pl. szinkronizált mappán át) nem támogatja: a zár és a `sent` idők órája is csak egy gépen közös.
- **Megmaradt figyelő:** egy lejárt Monitor után a figyelő folyamata élve maradhat. A `--minutes` határideje és a `--replace` (6. fejezet) együtt kezeli; folyamatot azonosító alapján nem állítunk le.
- **A nyugta ideje** az átnéző modelljének fordulóján múlik, nem a figyelőjén. Mérve 2026-12-12-én: aktív Codex-fordulóban, 5 másodperces olvasással 24,4 s (a 68. levél nyugtája), lezárt forduló mellett 259,5 s (a 65. levélé); a RoundTable mérése 35 s. A 2 perces ablak az aktív fordulóhoz van méretezve; a forduló életciklusa ezért az átnéző csomagjának része (8. fejezet). Az eszköz a nyugtát nem tudja gyorsítani, csak mérni (`status`).
- **A RoundTable átállása:** ott ma a jelölés nélküli levél is válasz. Átállás után a kézzel írt választ is a `respond --reply` teszi közzé; ez az átnéző csomagjának egy utasítása, és mivel a RoundTable is tiszta postaládával indul, régi leveleket nem kell átvenni.

## 14. Nyitott kérdések

Zoltán mindkét kérdésére válaszolt 2026-12-12-én: a licenc Apache 2.0, a JZO Tech Ltd-é; a keretrendszer `net8.0` és `net10.0` (2. fejezet, 10–11. pont).

Aurora három kérdésére a 70. levél válaszolt; a válaszok a 15. fejezetben és a megjelölt helyeken.

## 15. Aurora átnézése (70. levél, 2026-12-12)

Az ítélete: az irány mehet Zoltán elé; négy pontot a kódolás előtt kell rögzíteni, mert a fájlformátumot és az első két szelet tesztjeit határozzák meg. Mind a négy beépült; Zoltán kilenc döntése (2. fejezet) egyiket sem érinti.

1. **Közzétételi idő minden levélen** (4–5. fejezet): a nyugta, a státusz és a válasz is hordozza a `sent` időt, amelyet az író a zár alatt bélyegez; a várakozó a határidőnél a zár alatt olvas újra, és a `sent` idő alapján dönt. Az előző változatban a nyugtának nem volt ideje, pedig a kérő válaszideje attól fut.
2. **Konzisztencia megszakítás után** (5–6. fejezet): a zár alatt újraolvasás, duplikáció- és lezárásellenőrzés; a protokollállapot a közzétett levelekből; a státuszszöveg a nyugta előtt a helyén; a `progress:N` kérésenként egyedi és folytonos; a kimaradt státusz szabálya (4. fejezet).
3. **A végleges válasz mindig megnevezi a kérését** (3., 4. és 6. fejezet): a jelölés nélküli levél nem válasz, a kézzel írt szöveget a `respond --reply` köti a kéréshez; a `handled` kikerült az első változatból. Ez az előző változat RoundTable-szerű választását fordítja meg; az ára a RoundTable átállásakor egy utasítás (13. fejezet).
4. **A Codex-forduló életciklusa a generált utasításban** (8. és 13. fejezet), a 24,4 s és a 259,5 s mérésével.

A válaszai a kérdéseimre: a mai forduló a Documents alá írhat, korlátozott módban írható gyökér kell (11. fejezet); a parancskészlet jó, a `handled` és a RoundTable `-AfterMessageNumber`-e és `-ThreadId`-ja tiszta postaládás átállásnál nem kell az első változatba; a váltási pont az átálláskor dől el (11. fejezet).

**Az újraellenőrzés (73. levél, 2026-12-12):** a `80c600d` három pontjából a késő nyugta élő hatása és a kilépési kódok rendben vannak. Két pontosítás beépült: késő nyugtánál az átnéző ütemezése is a nyugtától indul (4. fejezet), és a `watch.stop` a lecserélendő példány azonosítójára szól, nem időre (6. fejezet). A `wait` történeti döntése és a `status` élő állapota külön (4. fejezet).

Két további változás az átnézés nyomán, Zoltán figyelmébe:

- **A postaláda keresése** (5. fejezet): a legközelebbi solution fájl helyett a munkafa gyökeréé, és az `init` a nevet a beállítófájlba írja. Ok: a SemanticUI `POC/OrderDesk.slnx`-e a `POC/`-ból indítva más postaládát adna. Az 5. döntés (a név a solution fájlból) változatlan.
- **Egy figyelő szerepenként** (6. fejezet): az előző változatban az új figyelő leállította a régit; most fájlzár, a csere kifejezett `--replace`, és folyamatot azonosító alapján nem állítunk le. A kérő 30 percenkénti újraindítása mindig `--replace`-szel megy, hogy egy megmaradt régi figyelő ne kapcsolja ki csendben a figyelést.

## 16. A független átnézés (Fable, 2026-12-12)

Zoltán kérésére egy másik modell (Fable) is átnézte az 1. szeletet. Az ítélete: blokkoló hiba nincs; a protokoll magja (`RequestState`) és a `wait` zár alatti újraolvasása a 4. fejezet szerint helyes. Amit talált, és Zoltán szavára („kezd meg a javításokat”) javítva lett: a határidő-határ (4. fejezet, `d84a330`); a pillanatnyi idegen fájlkezelők a figyelő fájljain és az olvasottsági jelölésen, a megtagadott hozzáférés, az ottmaradt ideiglenes fájlok (5–6. fejezet, `1673241`); a kiszökő kivételek (`NaN`, túl nagy szám) és a végső elkapó ág (7. fejezet, `ce0b3fa`); a postaláda-feloldás tippjei, a `LATE-RECEIPT`, a `NEXT` és a README előtaglistája (4–6. fejezet, `2da51eb`).

**A második átnézés** (Fable, Zoltán kérésére, 2026-12-12 este): blokkoló hiba nincs; a javítások a megnevezett esetekre tartanak. Hat javítandót talált, a legtöbbet futtatva; Zoltán szavára („javítsd ezeket javaslatod szerint”) mind javítva:

- az olvashatatlan válasz miatt a `status` megválaszolt kérést lejártnak és `QUIET`-nek, a `watch` késő nyugtának mondott; és a szélsőséges `sent=` idő túlcsordult (4. és 6. fejezet, `596cf3f`);
- az olvasottsági fájl olvasása és a közzététel átnevezése egy idegen kezelőnél azonnal feladta; egy megszakított `--replace` ottfelejtette a leállítási kérését; a hiányzó mappa foglalt zárnak számított (5. fejezet, `3c6128f`);
- a `read` elfogadott nem létező levelet; és apróságok: parancs nélküli hívás, a `--root` és a relatív vázlat, az ismeretlen beállításkulcs, a szóközzel vagy ponttal végződő postaládanév, a `FORGE_INTERCOM_MAILBOX` kifejtése, az üres `commondir` (5–7. fejezet, a következő commit).

**Választások, amelyek nem kaptak külön jóváhagyást** (Zoltán döntheti el másképp):

- A zár „pillanata” (1 másodperc, 6. fejezet) és az időbeállítások felső határa (7 nap, 7. fejezet) kódbeli állandó, nem beállítás: a pillanat a fájlzár vizsgálatának belső része, mint a vizsgálatok 15 ms-os köze; a 7 nap a túlcsordulás elleni korlát.
- A `read` a közzétételi zár alatt ír (5. fejezet): ha a zár beragad, a `read` is `MAILBOX-ERROR`-ral áll meg, mint a `send`.

**Nyitva maradt** (egyik sem sérti a protokollt; a 2. szelet előtt vagy közben dönthető el):

- **A tartósan foglalt zár:** egy idegen kezelő, amely 1 másodpercnél tovább tartja a `watch.lock`-ot, egy megölt figyelő ottmaradt `watch.instance`-a mellett továbbra is hamis `RUNNING`-ot ad. A futó figyelőtől a fájlokból nem különböztethető meg; a folyamatazonosító csak diagnosztika (6. fejezet).
- **Az árván maradt leállítási kérés:** ha a `--replace`-t futtató folyamatot megölik, miután a `watch.stop`-ot kiírta, a régi figyelő `REPLACED`-del kilép, és nem marad figyelő. A következő 30 perces újraindítás helyreállítja.
- ~~**A `RemoveStopRequest` versenye**~~ (javítva Aurora 76. levele nyomán): két egyidejű csere esetén az egyik olvasás és törlés között a másik kérését törölhette. Most minden kérés külön fájl (6. fejezet).
- **A villogó olvashatatlan levél:** ha egy levél felváltva olvasható és olvashatatlan, a `stuckSeconds` órája minden olvasható pillanatnál újraindul, így a `wait` korlátja kitolódhat. (A `watch` a második átnézés óta szándékosan így jár el: az újra olvasható levelet elfelejti, és ha megint olvashatatlan lesz, az órája elölről indul.)
- **`--once` a `--after`-rel:** a `--after` alatti olvasatlan levelek kimaradnak; a `--once` az első fölötte lévőnél lép ki. Szándékos, de a README nem mondja ki külön.
- **Linux:** a `FileShare.None` ott tanácsadó zár (`flock`), és az átnevezés viselkedése más; az eszköz Windowson van mérve.
- **A `QUIET` állandó:** amíg két lejárt kérés válasz nélkül áll, a `status` minden futásnál `QUIET`-et mond; az ember „visszajött” jelzését nem rögzíti semmi.
- **Hiányzó teszt:** a README előtaglistájának összevetése a kiírt sorokkal. (A közzététel névütközésének ága a második átnézés óta tesztelt: `MoveIntoPlace_WhenTheNumberIsTaken…`.)
- **A másodpercre kerekített idők** a kimenetben: egy tickkel késő levél mellett `sent=10:02:00Z (late)` és `by 10:02:00Z` áll; kozmetika (a második átnézés).
- **Termékpéldák:** a README és a csomag címkéi a „Claude Code” és a „Codex” nevet példaként említik; nem személy és nem fogyasztó projekt neve, ezért maradt (Zoltán dönthet másképp).
- ~~**A postaláda két neve egy repóban**~~ (eldöntve, Zoltán, 2026-12-12): ha a solution neve eltért a fő checkout mappanevétől, egy solution fájl nélküli munkafa (a solution fájl előtt elvált ág) a mappanevet kapta, a fő checkout a solution nevét: két postaláda. A SemanticUI-ban a kettő azonos, ezért ott nem jött elő; a régi tesztkészlet is azonos nevekkel épült, és elrejtette. Zoltán döntése: a fő checkout gyökerének solution fájlja dönt előbb (5. fejezet, 4. szabály). Ami marad: ha csak a munkafában van solution (a fő checkout egy régebbi ágon áll), a munkafa a solution nevét, a fő checkout a mappanevét kapja; ezt a beállítófájl `mailboxName`-je zárja ki, amelyet az `init` beír.
