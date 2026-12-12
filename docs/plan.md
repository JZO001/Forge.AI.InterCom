# Forge.AI.InterCom – terv

*Állapot: terv, 2026-12-12. Kód még nincs. A sorrend: Aurora átnézi a tervet, utána Zoltán, és csak az ő jóváhagyása után kezdődik a kódolás.*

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
| Kézzel írt válasz (jelölés nélkül) | nem számít válasznak | válasznak számít | válasznak számít |
| A kérő várakozásának vége | `ANSWERED` / `ABSENT` / `DEADLINE` | `REPLY` / `NO-RECEIPT` / `NO-REPLY` | `REPLY` / `NO-RECEIPT` / `NO-REPLY` |
| A 20 perc kezdete (a kérőnél) | a levél közzététele | a nyugta | a nyugta (2. fejezet, 7. pont) |
| Hosszabbítás | a `Wait-Until` időpontja | minden státusz +20 perc | minden státusz +20 perc a kérő határidejétől |
| A közzététel ideje | a fájl módosítási ideje | a fájl módosítási ideje | a levél fejlécében (5. fejezet) |
| Állapot | a git közös mappájában (`aurora-review/`) | a postaládában (`.aurora-inbox/`) | a postaládában (`.intercom/`) |
| A kérő figyelője | Monitor alatt 30 percig, levelenként egy sor | levelenként kilép, újraindítás `-After`-rel | mindkettő (6. fejezet) |

A választások a mért, működő megoldásokból jönnek: a RoundTable zárja, kimenetnevei és órája (Zoltán szava szerint), a SemanticUI `--status`-a és folyamatos figyelője. A jelölés egyetlen, semleges előtagot kap (`forge-intercom:`), hogy egyik szereplő neve se legyen benne.

## 4. A protokoll

**Résztvevők.** Pontosan két szerep: kérő (`requester`) és átnéző (`reviewer`). Mindkettőnek van azonosítója a fájlnévhez (kisbetűs ASCII, pl. `claude`, `aurora`) és megjelenített neve. Mindkettő a beállításból jön; a csomag egyiket sem ismeri előre. A formátum több résztvevőt is elbírna (a fájlnév a küldőt és a címzettet is hordozza), de az első változat kétszereplős: mindkét mai levelezés az.

**A levelek fajtái.** Az első sor mutatja meg, mi a fájl:

- `<!-- forge-intercom: request sent=<UTC ISO 8601> -->`: a kérő levele. A `send` írja, a közzététel pillanatával.
- `<!-- forge-intercom: receipt <levél> -->`: az átvételi nyugta.
- `<!-- forge-intercom: progress:N <levél> -->`: az N-edik státuszlevél („még dolgozom, kérek még 20 percet”).
- `<!-- forge-intercom: reply <levél> -->`: a végleges válasz; lezárja a kérést.
- Jelölés nélküli levél az átnézőtől: kézzel írt válasz, a legkorábbi nyitott kérésre számít (ahogy a RoundTable-ben).

**Az idő.**

- **Nyugtaablak:** a kérés `sent` idejétől 2 perc. Ha addig sem nyugta, sem válasz nem érkezik: `NO-RECEIPT`, az átnéző nincs a vonalon. A kérő a saját ajánlásaival folytatja, és ezt megírja az embernek.
- **Válaszidő a kérőnél:** a nyugta idejétől 20 perc, és minden státuszlevél további 20 percet ad: határidő = nyugta + 20 perc × (1 + a státuszlevelek száma). Ha lejár: `NO-REPLY`.
- **Az átnéző órája:** a kérés `sent` idejétől számít. Egy perccel a saját határideje előtt (a 19., 39., 59. percben, és így tovább), ha a válasz még nincs kész, a figyelője kiküldi a státuszlevelet. Mivel a nyugta a levél után jön, a kérő határideje legfeljebb 2 perccel későbbi, így a státusz mindig időben ér oda.
- **Késve érkező levél:** a kérő a `NO-RECEIPT` vagy a `NO-REPLY` után érkező nyugtát és választ is feldolgozza; a figyelője jelzi őket.

**A nyelv.** A kérő azon a nyelven ír, amelyen az ember őt megszólítja; az átnéző a nyugtát, a státuszt és a választ a levél nyelvén írja. A státusz szövegét az átnéző a nyugtával együtt adja meg (`respond --receipt … --progress …`), és a figyelője abból küldi.

**Ki mit ír.** A kérő csak kérést; az átnéző nyugtát, státuszt (a figyelője) és választ. Egyik sem módosít meglévő levelet: minden levél új fájl.

## 5. A postaláda és az állapot

**A gyökér:** `Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)` + `Forge.AI.InterCom`. Ez a valódi Documents mappát adja, akkor is, ha a Windows OneDrive-ra irányította. Ma ezen a gépen `C:\Users\<felhasználó>\Documents`.

**A postaláda neve**, sorrendben:

1. A beállítás `mailboxName`-je vagy a `FORGE_INTERCOM_MAILBOX` környezeti változó (teljes útvonal), ha meg van adva.
2. A solution fájl: az aktuális mappától felfelé haladva az első mappa, amelyben `*.slnx` vagy `*.sln` van. Ha ott egy van, annak neve kiterjesztés nélkül. Ha több van, az, amelyiknek a neve a mappa nevével egyezik (munkafában a fő repó neve, tehát a `.git` közös mappájának szülője); ha így sem egyértelmű, hiba, azzal a javaslattal, hogy a beállításban legyen megadva.
3. A git fő repójának mappaneve (`git rev-parse --path-format=absolute --git-common-dir` szülője), munkafából is a fő checkouté.
4. Egyik sincs: hiba, a beállítás javaslatával. Csendes tipp nincs: két oldal más postaládát nem nézhet.

A `status` mindig kiírja a feloldott útvonalat, hogy a két oldal összevethesse.

**A számozás.** Közös zár a postaládában (`.intercom/publish.lock`, kizárólagos fájlkezelővel, mint a RoundTable-ben), amíg a következő sorszámot kiválasztja és a fájlt a helyére mozgatja. A közzététel ideiglenes névvel és felülírás nélküli átnevezéssel történik, így a másik oldal sosem lát félkész fájlt.

**A közzététel ideje a fejlécben.** A kérés `sent` idejét a `send` írja a fejlécbe, a többi levélét a fájlnév sorszáma és a fejléc köti a kéréshez. A fájl módosítási idejére nem épít: egy OneDrive- vagy MEGA-szinkron megváltoztathatja.

**Az állapot** a postaládában, a `.intercom/` alatt, résztvevőnként: az olvasottnak jelölt levelek, a futó figyelő folyamatazonosítója, és az átnézőnél a kérésenkénti státuszszöveg és ütemezés. Gitre nincs szükség, minden munkafából ugyanaz.

**A postaláda `README.md`-je:** a protokoll rövid leírása, az `init` írja; az ember is ebből érti meg, mi van a mappában.

## 6. A parancsok

`dotnet forge-intercom <parancs>`. Minden parancs elfogadja a `--root <mappa>` (honnan keresse a solutiont) és az `--as <azonosító>` (melyik résztvevő nevében fut; a beállításban lehet alapértéke) kapcsolót.

**A kimenet szerződése:** soronként egy esemény, azonnal kiírva (a Claude Code Monitorja és háttérfuttatása erre épít), állandó előtagokkal. A kilépési kód 0 minden szabályos kimenetnél, 1 rossz hívásnál, 2 ha a postaláda tartósan olvashatatlan (ahogy a RoundTable-ben). A kimenetet a sor dönti el, nem a kód: a Claude Code a nem nulla kódot hibának mutatná.

**A kérő parancsai:**

- `send <vázlat> [--wait]`: a vázlatot (fájl vagy `-` a standard bemenetről) a zár alatt a következő sorszámmal közzéteszi, a fejléccel; kiírja: `SENT <fájl>`. A `--wait`-tel utána úgy folytatja, mint a `wait`.
- `wait <levél>`: kiírja a `RECEIPT <fájl>` és a `PROGRESS <fájl> until <idő>` sorokat, majd egy záró sort: `REPLY <fájl>`, `NO-RECEIPT` vagy `NO-REPLY`. A záró sor előtt `ALSO <fájl>` jelzi a közben érkezett, más kérésre szóló választ.
- `watch [--minutes N] [--once] [--after N]`: az átnéző új leveleit jelzi (`NEW <fájl>`), a vezérlőleveleket (nyugta, státusz) nem. A `--minutes` folyamatos figyelés a Claude Code Monitorja alá, a végén `TIMEOUT` sorral; a `--once` az első levélnél kilép (a háttérfuttatás stílusa). Egyszerre egy figyelő fut: az új leállítja a régit.
- `status`: fut-e figyelő; az olvasatlan levelek; a válasz nélküli kérések az állapotukkal (nyugta nélkül, nyugtázva, hosszabbítva) és a határidejükkel; `QUIET`, ha két kérés határideje válasz nélkül lejárt.
- `read <levél>…`: olvasottnak jelöl. `next`: a következő szabad fájlnév.

**Az átnéző parancsai:**

- `inbox [--timeout S]`: a folyamatos figyelő. Az új kéréseket teljes útvonallal jelzi (`REQUEST <útvonal>`), újraindítás után a kezeletleneket is; és kiküldi az esedékes státuszleveleket a regisztrált szövegből. Az átnéző legfeljebb 5 másodpercenként olvassa a kimenetét (2. fejezet, 8. pont).
- `pending`: egyszer felsorolja a nyitott kéréseket, és kilép.
- `respond <levél> --receipt <szöveg> --progress <szöveg>`: közzéteszi a nyugtát, és regisztrálja a státusz szövegét.
- `respond <levél> --reply <fájl vagy ->`: közzéteszi a végleges választ, és lezárja a kérést.
- `handled <levél>`: egy kézzel írt, ellenőrzött választ rögzít.

**Közös parancs:**

- `init [--requester <azonosító>] [--reviewer <azonosító>] [--requester-kit claude-code] [--reviewer-kit codex] [--update]`: megírja a beállítófájlt és a szabályokat (7. és 8. fejezet), és kiírja azt az egy sort, amelyet a repó `AGENTS.md`-jébe vagy `CLAUDE.md`-jébe kell tenni. Az `--update` csak azokat a fájlokat írja felül, amelyek az előző `init` óta nem változtak (a fájllistát és a lenyomatokat egy jegyzék tartja); a kézzel módosítottakat megnevezi.

## 7. A beállítás

A solution gyökerében egy `forge-intercom.json`; minden értéknek van kódbeli alapértéke, így üres fájllal is működik:

| Kulcs | Alapérték | Mire |
| --- | --- | --- |
| `requester.id`, `requester.name` | `requester`, `Requester` | a kérő azonosítója a fájlnévben és megjelenített neve |
| `reviewer.id`, `reviewer.name` | `reviewer`, `Reviewer` | az átnézőé |
| `mailboxRoot` | `Documents\Forge.AI.InterCom` | a postaládák gyökere |
| `mailboxName` | a solution fájl neve (5. fejezet) | a postaláda neve |
| `receiptSeconds` | 120 | a nyugtaablak |
| `replyMinutes` | 20 | a válaszidő és a hosszabbítás hossza |
| `progressLeadSeconds` | 60 | ennyivel a saját határideje előtt küld státuszt az átnéző figyelője |
| `pollMilliseconds` | 1000 | a figyelők vizsgálati gyakorisága |
| `settleSeconds` | 3 | ennyi ideig nem változó fájl számít késznek |

Környezeti változók (`FORGE_INTERCOM_*`) mindegyiket felülírják; a tesztek és egy homokozóban futó oldal ezt használja.

## 8. Mi kerül a csomagba, és mi marad a repóban

**A csomagban:** az eszköz, és angol, név nélküli sablonok, beágyazott erőforrásként:

- `AI/Forge.AI.InterCom/protocol.md`: a protokoll (4–5. fejezet) a fogadó repónak;
- `AI/Forge.AI.InterCom/requester.md` és `reviewer.md`: a két oldal teendői;
- a kérő CLI-jének csomagja (`claude-code`: egy `.claude/commands/forge-intercom.watch.md` parancs) és az átnézőé (`codex`: utasítás a Codex számára, a Monitor helyett a figyelő kimenetének 5 másodperces olvasásával).

Az `init` a sablonokba a beállítás neveit írja, így a fogadó repó fájljaiban már a saját nevei állnak; a csomagban egy sincs.

**A fogadó repóban marad:** a `forge-intercom.json`, a generált fájlok, és a saját, keltezett döntései vékony rétegként (a SemanticUI-ban pl. Zoltán szabályai az `AGENTS.md`-ben és az `AI/CODING_RULES.md`-ben: mikor kötelező a terv és a kód átnézése, a példák, a figyelő folyamatos futása). A kikerülő dokumentáció angol (a SemanticUI szabálya szerint); ez a terv belső, ezért magyar.

## 9. A repó és a csomag

- **Felépítés:** `Forge.AI.InterCom.slnx`; `src/Forge.AI.InterCom` (a parancssori eszköz, `PackAsTool`, `ToolCommandName` = `forge-intercom`, `PackageId` = `Forge.AI.InterCom`; a protokoll magja és a parancsok külön névtérben); `tests/Forge.AI.InterCom.Tests`; `Directory.Build.props` (figyelmeztetés mint hiba, elemzők); `README.md` (angol); a tudásbázis (`AGENTS.md`, `CLAUDE.md`, `AI/`) a SemanticUI mintájára.
- **Keretrendszer:** egy cél (`net10.0`, LTS) és `RollForward=Major`, így újabb futtatókörnyezeten is fut. Egy eszköznek nincs szüksége több célra, mint egy könyvtárnak.
- **Telepítés a fogadó repóban:** helyi eszközként (`dotnet new tool-manifest`, `dotnet tool install Forge.AI.InterCom`), így a verzió repónként rögzített; a `dotnet tool restore` minden munkafában visszaállítja. .NET-projekt nélküli repóban is működik, csak a .NET SDK kell.
- **Közzététel:** Zoltán teszi közzé a nuget.org-on, ahogy a `Forge.Next.LocalWebShell`-t; fejlesztés közben helyi csomagforrásból.

## 10. A tesztek

- **Egységtesztek:** a postaláda nevének feloldása (egy, több és nulla solution fájl, munkafa, felülírás); a fejlécek olvasása és írása; a sorszámozás két egyidejű közzétevővel; a határidők számítása hamis órával (`TimeProvider`): a nyugtaablak, a nyugtától futó válaszidő, a státusz hosszabbítása, a késő válasz, a kézzel írt válasz; a `status` és a `QUIET`.
- **Integrációs tesztek:** két valódi folyamat egy ideiglenes postaládában: a kérő `send --wait`-je és az átnéző `inbox`-a és `respond`-ja. A 2026-12-12-i élő próbák esetei (nyugta időben, nyugta késve, válasz nyugta után, státusz) tesztként.
- **Ellenőrzés:** az élő postaládában nem tesztelünk; csak az élesítés utáni első próba megy oda, az ember kérésére.

## 11. Az átállás

**SemanticUI (az első változattal):**

1. Az eszköz telepítése, `init` (`claude` és `aurora` azonosítóval, Claude és Aurora névvel, ahogy ma).
2. A `build/watch_review_messages.sh`, a `build/aurora.review.watcher.ps1` és a `.claude/commands/watch.claude.messages.md` helyére az eszköz parancsai és a generált fájlok kerülnek; a `docs/aurora-review.md` protokollrésze a generált `protocol.md`-re mutat, Zoltán keltezett döntései maradnak.
3. A régi postaláda (`C:\Src\MEGA\Git\Forge.AI.SemanticUI.AiReview`, az 1–67. levél) archívumként marad; az új postaláda az 1-es sorszámmal indul.
4. Aurora oldalán: a Codex homokozójának írási joga a `Documents\Forge.AI.InterCom` alá (ma a régi postaládába ír, tehát a jogot a beállítása adja meg).
5. Első élő próba Zoltán kérésére, ahogy 2026-12-12-én.

**RoundTable (az első változat után, Zoltán döntése szerint):** ugyanezek a lépések; a régi postaládája (`C:\Src\MEGA\Git\Forge.RoundTable.AiReview`) archívum lesz.

## 12. A szeletek

1. A protokoll magja és a kérő parancsai (`send`, `wait`, `watch`, `status`, `read`, `next`), tesztekkel.
2. Az átnéző parancsai (`inbox`, `pending`, `respond`, `handled`) és a státuszlevelek ütemezése, tesztekkel; integrációs próba két folyamattal.
3. Az `init`, a sablonok és a jegyzék.
4. A csomagolás és a helyi csomagforrás; az angol README.
5. A SemanticUI átállása és az első élő próba.
6. Később: a RoundTable átállása.

Minden szelet után Aurora átnézi a kódot, és Zoltán dönt a folytatásról.

## 13. Kockázatok

- **A homokozó:** a Codex CLI a munkaterületén kívül csak engedéllyel ír; az átnéző oldalán a Documents alatti postaládához meg kell adni. Aurorától kérdezem meg az átnézéskor.
- **Két repó azonos solution-névvel** ugyanazt a postaládát kapná; a `mailboxName` felülírás ezt kezeli, és a `status` mutatja az útvonalat.
- **Szinkronizált Documents (OneDrive):** a levelek szinkronizálódnak. Az ideiglenes név és az átnevezés, valamint a fejlécbe írt közzétételi idő miatt ez nem zavarja a protokollt.
- **Gépek között:** az eszköz egy gépre és egy felhasználóra készül; két gép közös postaládáját (pl. szinkronizált mappán át) nem támogatja, a zár csak egy gépen érvényes.
- **A nyugta ideje** az átnéző modelljének fordulóján múlik. A RoundTable mérése szerint 5 másodperces olvasással 35 s; a 2 perces ablak ehhez van méretezve. Az eszköz ezt nem tudja gyorsítani, csak mérni (`status`).

## 14. Nyitott kérdések

Zoltánnak, a terv átnézése után:

1. A csomag licence és tulajdonosa (a `Forge.Next.LocalWebShell` Apache 2.0, a JZO Tech Ltd-é).
2. A célkeretrendszer: `net10.0` és `RollForward=Major` (9. fejezet), vagy több cél.

Aurorának, a terv átnézésekor:

1. Ír-e a Codex homokozója a `Documents\Forge.AI.InterCom` alá, és ha nem, mi kell hozzá.
2. Illik-e az átnéző parancskészlete (`inbox`, `pending`, `respond`, `handled`) a munkamenetéhez, és elég-e az 5 másodperces olvasás a 2 perces ablakhoz.
3. Lát-e olyan esetet a két mai megoldásban, amelyet a 3. fejezet táblázata nem fed le.
