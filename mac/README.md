# Scripter

Natív macOS-es forgatókönyvíró Swiftben. A forgatókönyveket [Fountain](https://fountain.io) formátumban,
sima szövegként menti, így más programokkal is megnyithatók.

## Indítás

Dupla kattintás a `Scripter.app`-ra. Újraépítés (elég hozzá a Command Line Tools, Xcode nem kell):

```bash
./build_app.sh
```

Letölthető lemezkép a kiadásokhoz (`dist/Scripter-<verzió>.dmg`; ha nincs még `Scripter.app`, előbb azt is megépíti):

```bash
./make_dmg.sh
```

A lemezkép ablaka a Klasszikus stílusban mutatja az appot és az Alkalmazások mappát, köztük a nyíl helyett egy rövid jelenettel. A
lemez ikonja a rendszer külső meghajtója az app ikonjával. Az ablakot a Finder rendezi el, ezért futás közben ne legyen
csatolva másik „Scripter” nevű lemez. Első futáskor a macOS engedélyt kérhet, hogy a Terminál vezérelhesse a Findert.

Tesztek. Xcode nélkül a sima `swift test` időnként nem találja a tesztkeret makróit, ezért add meg az útvonalat:

```bash
swift test -Xswiftc -plugin-path -Xswiftc /Library/Developer/CommandLineTools/usr/lib/swift/host/plugins/testing
```

## Frissítés

A Scripter a GitHub-tároló legújabb kiadását nézi (`releases/latest`), a Beállítások Frissítések lapján választott gyakorisággal vagy
csak kézzel. Hálózatot másra nem használ. A kód: `Updater.swift`, `UpdateWindow.swift`.

- A verziót a `Scripter-<verzió>.dmg` fájl nevéből olvassa, ezért a kiadásban ennek a névnek pontosnak kell lennie.
- A letöltött lemezképet csak akkor telepíti, ha az SHA-256 összege egyezik a GitHub által megadottal, és az app azonosítója,
  verziója, aláírása és rendszerigénye is rendben van.
- Kézi keresésnél (menü vagy Keresés most) magától települ és újraindul. A háttérben talált verziót letölti, és egy kis ablakban
  megkérdezi, telepítse-e; a Később után a Frissítések lapon is ott a Telepítés gomb.
- Mentetlen forgatókönyvnél a rendszer mentési kérdése jön; a Mégsem a telepítést is leállítja. Újraindulás után a nyitott fájlok
  visszatérnek.

## Írás

| Művelet | Hatás |
| --- | --- |
| `BELSŐ. LAKÁS - NAPPAL` + Enter | Jelenetcím (`KÜLSŐ.`, `BEL.`, `KÜL.`, `INT.`, `EXT.` is jó) |
| `ANNA` + Enter | Szereplő, a következő sor a párbeszéd |
| Tab | Sortípus váltása: cselekmény, szereplő, jelenetcím, átmenet |
| Tab párbeszédben | Instrukció `( )` be és ki |
| Shift+Enter | Sortörés új bekezdés nélkül |
| ⌘1–⌘6 | Sortípus közvetlen kiválasztása |
| ⇧⌘T / ⇧⌘R / ⇧⌘E | Címlap / előnézet / PDF-export |
| ⌘, | Beállítások |
| ⇧⌘D | Kettős párbeszéd: a replika az előző mellé kerül, vagy vissza |
| ⌘F | Keresés a fejléc keresőmezőjében, Enter a következő találat |
| ⌘G / ⇧⌘G | Következő / előző találat (keresés és szereplő-kiemelés) |
| ⌥⌘F | Keresés és csere a rendszer keresősávjában (egyesével vagy mind, visszavonható) |
| ⌘B / ⌘I / ⌘U | Félkövér / dőlt / aláhúzott a kijelölésre, még egyszer leveszi (Szerkesztés » Formázás, másodlagos kattintással nyíló menü) |
| ⌥⌘N / ⌥⌘K / ⌥⌘C | Jegyzet / kihagyott rész / középre zárás |
| ⇧⌘F | Fókusz mód: csak az aktuális bekezdés éles, a gépelt sor középen marad |
| Esc | Kiemelés kikapcsolása |
| ⌘+ / ⌘- / ⌘0 | Betűméret, előnézetben nagyítás / illesztés |

A már szereplő neveket gépelés közben felajánlja; Enter vagy Tab elfogadja, további gépelés felülírja.

Formázás: `**félkövér**`, `*dőlt*`, `_aláhúzott_`. Jegyzet: `[[...]]`, kihagyott rész: `/* ... */`,
szakasz: `# Cím`, összefoglaló: `= szöveg`, oldaltörés: `===`, középre zárt: `> szöveg <`.
Ezek a jegyzetek, szakaszok és összefoglalók a PDF-ben nem jelennek meg.

A Jelenetek fülön a jelenetek húzással átrendezhetők a szövegükkel együtt, alattuk a jegyzeteik (`[[…]]`) látszanak,
kattintásra odaugranak. A Szereplők fülön minden név alatt ott van, hány jelenetben szólal meg, hány replikája és
hány szava van.

Gyártáshoz: a Forgatókönyv » Jelenetszámok rögzítése a jelenetcímek után írja a számokat (`#12#`), így új jelenet
beszúrásakor sem változnak, az újak betűt kapnak (12A, 12B); a Rögzített jelenetszámok törlése leveszi őket. Egy
pillanatkép másodlagos kattintással nyíló menüjében a „Változások jelölése ehhez képest” után a PDF csillaggal jelöli a jobb margón
az azóta változott sorokat (csak az adott munkamenetben, a fájlba nem kerül).

Kettős párbeszéd: a második szereplő neve után `^` (`BENCE ^`); a PDF-ben a két párbeszéd egymás mellé kerül. A jelet a
Forgatókönyv » Kettős párbeszéd (`⇧⌘D`) vagy a szövegen másodlagos kattintással nyíló menü teszi fel és veszi le, ha a kurzor a második replikában
áll; ha nincs közvetlenül előtte replika, a menüpont szürke.

A helyesírást gépelés közben ellenőrzi (javítani nem javít magától); a szereplők nevét és a címlap angol kulcsszavait nem
jelöli hibának. A szövegen másodlagos kattintással nyíló menüben, a Helyesírás és nyelvtan alatt kikapcsolható.

A Fájl » Exportálás Final Draft formátumba… menü `.fdx` fájlt készít a címlappal, a jelenetszámokkal, a kiemelésekkel,
az oldaltörésekkel és a kettős párbeszéddel; a szakaszok, összefoglalók és jegyzetek, mint a PDF-ben, kimaradnak.
A fejléc megosztás gombja egy menüben kínálja a PDF-exportot, a Final Draft-exportot, a nyomtatást, valamint a
rendszer megosztási lehetőségeit (Mail, Üzenetek, AirDrop stb.) a PDF-fel.

A Forgatókönyv menüben az Oldalszámok (nincs, a második oldaltól, ahogy a forgatókönyveknél szokás, vagy minden
oldalon) és a Dokumentumnév a lapok tetején állítható. Ez a fájl neve, még nem mentett dokumentumnál a címlap címe. Az előnézetre, a PDF-re és a nyomtatásra is érvényes.

Final Draft (`.fdx`) fájl is megnyitható: a program Fountainná alakítja (sortípusok, kiemelések, jelenetszámok,
oldaltörések, kettős párbeszéd, címlap). Közvetlenül `.fdx` formátumba is menthető, és a Mentés másként ablakban is
választható. A Final Draft formátum a jegyzeteket, a szakaszokat és a pillanatképeket nem őrzi meg; ezek csak
`.fountain` fájlban maradnak meg.

**Véglegesítéskor mindig exportálni kell** (PDF vagy Final Draft): a `.fountain` fájl végén ott maradnak a
pillanatképek, a régi változatok teljes szövegével.

A Súgó » Mintaforgatókönyv megnyitása kész példát nyit meg. Szabadon szerkeszthető és menthető, de az ablaka bezárása
után, legkésőbb a következő indításkor visszaáll az eredetire. Amit meg akarsz tartani belőle, mentsd másként.

A Súgó » Scripter súgó (`⌘?`) ablaka röviden leírja a használatot, az app minden nyelvén; a szövege a
`translations.txt`-ben van, a `HelpWindow.swift` jelölőivel (`` `…` `` billentyű, `**…**` kiemelés, `⟦…⟧` menüpont).

## Megjelenés

A Nézet » Megjelenés menüből vagy a fejléc palettagombjával választható papír: Klasszikus (az alap fehér-fekete),
Fehér lap, Krémpapír, Írógép, Sárga jegyzettömb, Tervrajz, Zsálya, Alkony és Noir. Mindegyiknek saját szövegszínei és külön
sötét módú változata van. A stílus csak a szerkesztőre hat, a PDF mindig fekete-fehér.

A palettagomb mellett áll a fókusz mód kapcsolója (bekapcsolva kitöltött kör, mint az előnézet gombja). A kettő külön
helyezhető át, egymás mellett közös buborékban állnak, ahogy a címlap, az előnézet és a megosztás gombja is. A három
nagyítógomb egyben mozog, saját buborékban.

A keresőmező nagyítója mellett kis nyíl jelzi a menüt: Keresés, illetve Keresés és csere. Szűk ablakban a keresőmező
kerek gombbá, a három nagyítógomb pedig egyetlen nagyítógombbá húzódik össze, amely buborékban nyitja meg őket.

A fejléc gombjai a Nézet » Eszközsor testreszabása… menüben rendezhetők át vagy vehetők ki.

## Beállítások

A Scripter » Beállítások… (`⌘,`) ablak négy füle: Szerkesztő (megjelenés, betűméret, fókusz mód, a legutóbbi fájlok listája),
Oldalak (oldalméret, oldalszámok, dokumentumnév), MI-asszisztens és Nyelv. Az első kettő ugyanazokat a beállításokat mutatja, mint a
menük. Az ablak nem méretezhető át, fülváltáskor magától veszi fel a tartalom magasságát. A nyelvet a rendszer adja, a fül a
Rendszerbeállítások megfelelő részét nyitja meg.

## MI-asszisztens (MCP)

A Beállítások » MI-asszisztens fülön engedélyezhető, alapból ki van kapcsolva. Bekapcsolva egy MCP-t (Model Context Protocol) ismerő
asszisztens, például a Claude, a nyitott forgatókönyvekkel dolgozhat. A fülön lévő, másolható részletet kell az asszisztens
beállításaiba tenni; Claude Code-ban ez egy parancs:

```bash
claude mcp add scripter -- /Applications/Scripter.app/Contents/MacOS/Scripter --mcp
```

| Eszköz | Mit csinál |
| --- | --- |
| `list_screenplays` | a nyitott forgatókönyvek |
| `get_outline` | jelenetek, szereplők, jegyzetek |
| `read_screenplay` | az egész szöveg vagy egy jelenet |
| `edit_screenplay` | egy pontosan egyszer előforduló rész cseréje |
| `insert_text` | új szöveg a végére vagy egy jelenet után |
| `undo_last_edit` | az asszisztens saját utolsó szerkesztésének visszavonása, többször hívva lépésenként |
| `create_snapshot` | pillanatkép |
| `list_snapshots` | a mentett változatok, a legújabb elöl |
| `restore_snapshot` | az egész szöveg cseréje egy mentett változatra; a mostani szöveg előtte új változatba kerül, ha még egyikben sincs meg |
| `preview_page` | egy nyomtatott oldal képe |

Az asszisztens a Scriptert `--mcp` kapcsolóval indítja el: ez a példány ablak nélkül, a szabványos be- és kimeneten beszél vele, és a
kéréseket egy helyi csatornán (Unix-socket a felhasználó saját, `/var/folders` alatti mappájában) adja tovább a futó appnak. A csatorna
csak bekapcsolt beállításnál létezik, és csak ugyanaz a felhasználó nyithatja meg. Az asszisztens miatt a Scripter nem
használ hálózatot, az asszisztens alkalmazása viszont a saját szolgáltatójának elküldheti, amit olvasott. Minden szerkesztés külön visszavonható.
A szerkesztések válasza megnevezi az érintett jeleneteket, és jelzi, ha más jelenetek száma is változott. Az `undo_last_edit` a
felhasználó módosításához nem nyúl: ha a szöveg az asszisztens szerkesztése óta változott, nem von vissza semmit.
A `restore_snapshot` is egyetlen, visszavonható lépés. Ha a mostani szöveget előtte nem lehet elmenteni, nem állít vissza semmit;
ugyanez a szabály érvényes a Változatok lapról indított visszaállításra is.
Változatot törölni vagy átnevezni az asszisztens nem tud.
Fájlt megnyitni, menteni vagy törölni az asszisztens nem tud.

## Pillanatképek

A Változatok fülön (⌥⌘S) a teljes szöveg elmenthető névvel. A pillanatképek ugyanabban a `.fountain` fájlban
tárolódnak, a forgatókönyv után, tömörített megjegyzésblokkokban, így más Fountain-programok nem látják őket.

Egy pillanatképre kattintva a szöveg csak olvasható nézetben nyílik meg. Innen részek másolhatók vagy a kurzorhoz
szúrhatók, vagy a teljes fájl visszaállítható. Visszaállítás előtt a mostani szöveg is pillanatképbe kerül,
és a művelet vissza is vonható.

Az oldalsáv a ⌃⌘S billentyűvel vagy a Nézet menüből rejthető el. A lapsor a ⌃⌘T billentyűvel vagy ugyanonnan kapcsolható be és ki.

## Nyelvek

A felület a macOS rendszernyelvét követi, kézi beállítás nincs: magyar, angol, német, francia, spanyol, olasz,
brazil portugál, lengyel, orosz, japán, koreai és egyszerűsített kínai. Más rendszernyelven angol. A fordítások a
`Resources/translations.txt` fájlban vannak, ebből készülnek építéskor a nyelvi csomagok. A magyar szövegekbe ekkor
kerülnek a nem törhető szóközök is (névelők és rövid kötőszavak után, az „is” elé, szám és mértékegység közé); a
`translations.txt`-be sima szóközt kell írni. A szabályok a `scripts/make_strings.swift` fájlban vannak.

## Quick Look

A `Scripter.app` tartalmaz egy Quick Look-bővítményt: a Finderben szóközzel a `.fountain` és a `.fdx` fájl tördelt, formázott
A4-es előnézete nyílik meg, a pillanatképek nélkül. A rendszer az app első megnyitásakor jegyzi be.

## Eltérések a Fountain szabványtól

- Kisbetűs jelenetelőtag csak ponttal számít (`int. ház`), hogy az „Int a kezével.” mondat ne legyen jelenetcím.
- A magyar előtagok és átmenetek (`BELSŐ.`, `ÁTTŰNÉS:` stb.) is fel vannak ismerve.
- A kettős párbeszéd (`^`) a szerkesztőben egymás utáni replikaként látszik, csak a PDF-ben kerül két hasábba.

## Felépítés

- `Sources/ScripterKit/Fountain.swift`: elemző, vázlat, kiemelések, címlap
- `FountainEditing.swift`: az Enter és a Tab viselkedése
- `Pagination.swift`, `PDFRenderer.swift`: tördelés és PDF (12 pontos Courier New, A4 vagy US Letter)
- `FinalDraftExporter.swift`: `.fdx` export
- `ScriptTools.swift`: formázás, jelenetek mozgatása, jelenetszámok, revíziós sorok, jegyzetek
- `HelpWindow.swift`, `FullScreenHeader.swift`: súgó, teljes képernyős fejléc
- `EditorController.swift`: szövegszerkesztő, élő formázás, névkiegészítés
- `ScripterApp.swift`: SwiftUI felület, menük
- `SelfTest.swift`: csak debug buildben, a futó appot ellenőrzi végig

## Képernyőképek

A `screenshots` mappában 49 kép van angol felülettel, a GitHub-oldalhoz. 43 fájlnév megegyezik a Windowsos sorozatéval
(`windows/screenshots`), hat kép csak ebben a sorozatban van meg: lapáttekintő, Gyorsnézet, az eszköztár testreszabása, szűk
ablak, teljes képernyő (26–30.) és a kettős párbeszéd a helyi menüben (35.). A képeken látható forgatókönyvek a
[`sample-screenplays`](../sample-screenplays) mappában vannak.

## Licenc

MIT, © 2027 Koncz Olivér. A szövege a projekt gyökerében lévő [LICENSE](../LICENSE) fájlban van, és az appba is bekerül.
Külső összetevőt a Mac-es változat nem használ.
