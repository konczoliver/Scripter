# Scripter Windowsra

A macOS-es Scripter Windows 11-es portja, C#-ban, WinUI 3-mal: Mica háttér, natív címsor, menü, párbeszédablakok és
fájlválasztók, a világos vagy sötét mód és a felület nyelve a rendszert követi. Ugyanazokat a `.fountain` és `.txt` fájlokat
olvassa és írja, mint a Mac-es változat, a pillanatképekkel együtt, és a Final Draft `.fdx` fájljait is.

## Építés és telepítés

Kell hozzá a [.NET 10 SDK](https://dot.net/download); Visual Studio nem.

```bash
powershell -ExecutionPolicy Bypass -File build.ps1
```

Az eredmény a `dist\Scripter-Setup-<verzió>.exe`, egyetlen fájl, amely bármelyik Windows 11-es gépre telepíti a programot, és a
`dist\Scripter` mappa, ahonnan telepítés nélkül is elindul (`Scripter.exe`). ARM-os gépre: `build.ps1 -Platform ARM64`, a neve
`Scripter-Setup-ARM64-<verzió>.exe`. A verzió a `Directory.Build.props`-ból jön, és a frissítő a fájl nevéből olvassa ki: ne nevezd át.

A telepítő a saját felhasználónak telepít, rendszergazdai jog nélkül. Alapból a `%LOCALAPPDATA%\Programs\Scripter` mappába, a
„Módosítás…” gombbal máshová is: a választott mappában `Scripter` almappát készít. Olyan helyet nem fogad el, ahová nem írhat, sem
olyan `Scripter` mappát, amelyben már más van. Frissítéskor a meglévő helyet ajánlja fel; ha ekkor másikat választasz, a program átköltözik. A
telepített fájlokat a mappában lévő `Uninstall.files` sorolja fel: ami nincs rajta, ahhoz sem a frissítés, sem az eltávolítás nem nyúl. Start
menü-bejegyzést ad, kérésre parancsikont az asztalra, és bejegyzi a `.fountain` fájlokat; a `.txt` és az `.fdx` csak a „Társítás”
listába kerül, a Jegyzettömb és a Final Draft marad az alapértelmezett. Újra futtatva frissít. Ha a Scripter fut, megkér a bezárására,
ha csak egy MI-asszisztens használja, akkor az asszisztenséére.

Eltávolítani a Gépház » Alkalmazások listájából lehet, ez a programmal együtt települt `Uninstall.exe`-t indítja. A forgatókönyvek
mindig megmaradnak, a beállítások is, hacsak nem kéred a törlésüket.

| Kapcsoló | |
| --- | --- |
| `--quiet` | ablak nélkül, az alapbeállításokkal. Kilépési kód: 0 kész, 1 nem sikerült, 2 fut a Scripter |
| `--update azonosító` | így frissíti magát az app: megvárja a megadott folyamat végét, ablak nélkül telepít, majd újraindítja a Scriptert, sikertelen telepítésnél a régit. A fájltársítást csak akkor jegyzi be újra, ha megvolt |
| `--folder mappa` | a telepítés helye, `--quiet` mellett is; ha a mappa nem használható, a kilépési kód 1 |
| `--sandbox mappa` | próbához: csak a megadott mappába és a `HKCU\Software\Scripter-Setup-Sandbox` kulcsba ír |

A telepítő nincs digitálisan aláírva, ezért a letöltött példányra a Windows SmartScreen figyelmeztethet.

Tesztek: a magé `dotnet test tests\Scripter.Core.Tests`, a valódi szerkesztővezérlőé `Scripter.exe --selftest eredmeny.txt`.

## Fájlkompatibilitás

| | |
| --- | --- |
| Kódolás mentéskor | UTF-8, BOM nélkül, LF sorvégekkel, mint a Macen |
| Kódolás megnyitáskor | UTF-8, ha nem az, akkor CP1250; a CRLF és a BOM is elfogadott |
| Kiterjesztés | a fájl marad, ami volt; a pillanatképek a `.txt`-be is bekerülnek, mint a Macen |
| Final Draft | a tartalmáról ismeri fel; `.fdx` kiterjesztéssel mindig Final Draft formátumba ment, jegyzetek, szakaszok, összefoglalók és pillanatképek nélkül |
| Pillanatkép | `/* scripter:snapshot` blokk a szöveg után: base64 (76 oszlop), nyers DEFLATE, JSON |
| Pillanatkép dátuma | ISO 8601, egész másodperc, `Z`-vel: a Mac-es olvasó mást nem fogad el |

## Fülek és megjelenés

Egy ablakban több forgatókönyv lehet nyitva, mindegyik a saját fülén, saját szöveggel, visszavonással, kereséssel,
előnézettel és pillanatképekkel. A megnyitott fájl új fület kap az utoljára használt ablakban; az üres, érintetlen fület
lecseréli. Ha egy fájl már nyitva van, csak előre kerül. A fülek húzással átrendezhetők; a fülsoron kívül ejtve saját ablakot kapnak,
másik ablak fejlécére (fülsor vagy menüsor) ejtve oda kerülnek, a szövegükkel és a visszavonásukkal együtt. Az utolsó fülét elvesztő ablak bezárul.

A választott téma az egész ablakra hat: címsor, menük, oldalsáv, gombok, párbeszédablakok, állapotbuborékok. A világos vagy sötét
változatot itt is a rendszer dönti el. Az alapértelmezett Klasszikus fekete-fehér, végtelen fehér felülettel; a Fehér lap a sima
Windows-megjelenés, Mica háttérrel és a rendszer kiemelőszínével. Az üdvözlőablak mindig a Klasszikus színeit használja.

Az állapot két buborékban lebeg a lap alsó sarkaiban, mint a Macen: balra a sor típusa, jobbra az adatok. Az oldalsáv az ablak aljáig ér.
Szűk ablakban a kevésbé fontos adatok kimaradnak (`FitStatus`). A kurzor és a keresési találat sosem marad a buborékok alatt (`StatusRoom`).

## Beállítások

A Fájl » Beállítások… (Ctrl+,) ablak öt füle: Szerkesztő (megjelenés, betűméret, fókusz mód, a legutóbbi fájlok listája),
Oldalak (oldalméret, oldalszámok, dokumentumnév), MI-asszisztens, Nyelv és Frissítések. Az első kettő ugyanazokat a beállításokat mutatja, mint a
menük, és minden nyitott ablakra azonnal hat. Az ablak nem méretezhető át, fülváltáskor magától veszi fel a tartalom magasságát. Mindig
fekete-fehér, a témától és a rendszer kiemelőszínétől függetlenül.

## Frissítés

A Scripter a GitHub-tároló legújabb kiadását nézi (`releases/latest`), a Beállítások » Frissítések lapon választott gyakorisággal vagy csak
kézzel. A magja `Updates.cs` (`Scripter.Core`), az app oldalán `Updater.cs` és `UpdateWindow.cs`.

- A verziót a `Scripter-Setup-<verzió>.exe` nevéből olvassa, ezért a kiadásban ennek pontosnak kell lennie. ARM-on a
  `Scripter-Setup-ARM64-<verzió>.exe` fájlt keresi.
- Csak a tároló saját kiadásából tölt le, és csak akkor telepít, ha az SHA-256 összeg egyezik a GitHub által megadottal. Az összeget közvetlenül a
  telepítő indítása előtt újra ellenőrzi. A kérésben csak annyi áll, hogy `Scripter`.
- Kézi keresésnél (Súgó » Frissítések keresése… vagy Keresés most) magától települ és újraindul. A háttérben talált verziót letölti, és egy
  kis ablakban megkérdezi, telepítse-e; ez nem veszi el a billentyűzetet. A Később után a Frissítések lapon is ott a Telepítés gomb,
  kilépésig.
- Mentetlen forgatókönyvnél előbb a mentési kérdés jön; a Mégse a telepítést is leállítja. Újraindulás után a nyitott fájlok visszatérnek.
- Csak a telepítővel telepített példány frissíti magát; a `dist\Scripter` mappából indított csak szól. Ha egy MI-asszisztens a Scriptert
  használja (`--mcp`), a telepítés megvárja, hogy a felhasználó bezárja.
- A letöltés a beállítások mappájának `Update` almappájába kerül, és telepítés, hiba, megszakítás vagy kilépés után törlődik.

Kipróbálás kiadás nélkül, csak Debug buildben: a `SCRIPTER_UPDATE_FEED` és a `SCRIPTER_UPDATE_DOWNLOADS` egy saját próbakiszolgáló címe, a
`SCRIPTER_UPDATE_SANDBOX` a `--sandbox` mappája, ahová a próbaverziót telepítetted. Debug buildben az app csak ezekkel keres magától.

## MI-asszisztens (MCP)

A Beállítások » MI-asszisztens fülön engedélyezhető, alapból ki van kapcsolva. Bekapcsolva egy MCP-t (Model Context Protocol) ismerő
asszisztens, például a Claude, a nyitott forgatókönyvekkel dolgozhat. A fülön lévő, másolható részletet kell az asszisztens
beállításaiba tenni; Claude Code-ban ez egy parancs, a program valódi útvonalával:

```bash
claude mcp add scripter -- "<mappa>\Scripter.exe" --mcp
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
kéréseket egy nevesített csövön adja tovább a futó appnak. A cső csak bekapcsolt beállításnál létezik, és csak ugyanaz a felhasználó
nyithatja meg. Az asszisztens miatt a Scripter nem használ hálózatot (csak a frissítés kereséséhez), az asszisztens alkalmazása viszont a saját szolgáltatójának elküldheti, amit olvasott.
Minden szerkesztés külön visszavonható, Ctrl+Z-vel is. Az `undo_last_edit` a felhasználó módosításához nem nyúl: ha a szöveg az
asszisztens szerkesztése óta változott, nem von vissza semmit. Ha visszaállítás előtt a mostani szöveget nem lehet elmenteni, nem állít
vissza semmit; ugyanez érvényes a Változatok lapról indított visszaállításra is. Fájlt megnyitni, menteni vagy törölni, változatot
törölni vagy átnevezni az asszisztens nem tud.

## Nyelvek

A felület alapból a Windows megjelenítési nyelvét követi; a Beállítások » Nyelv fülön más is választható. Az Alkalmazás gomb
újraindítja a Scriptert, és ugyanott folytatja: ugyanazok az ablakok, fülek, kurzor és görgetés (`Restart.cs`). Mentetlen változásnál előbb kérdez. Nyelvek: magyar, angol, német, francia, spanyol, olasz,
brazil portugál, lengyel, orosz, japán, koreai és egyszerűsített kínai. Más rendszernyelven angol. A fordítások a `translations.txt`-ből és a
`windows-strings.txt`-ből jönnek (`src/Scripter.Core`).

## Írás

A viselkedés azonos a Mac-es változattal, a billentyűk Windows szerintiek:

| Művelet | Billentyű |
| --- | --- |
| Sortípus közvetlenül | Ctrl+1–6 |
| Félkövér / dőlt / aláhúzott | Ctrl+B / I / U |
| Jegyzet / kihagyott rész / középre zárás | Ctrl+Shift+M / K / C |
| Fókusz mód | Ctrl+Shift+F |
| Kettős párbeszéd ki-be | Ctrl+Shift+D |
| Beállítások | Ctrl+, |
| Súgó | F1 |
| Címlap / előnézet / PDF-export | Ctrl+Shift+T / R / E |
| Új fül / új ablak | Ctrl+N / Ctrl+Shift+N |
| Fül bezárása, lapozás a fülek között | Ctrl+W, Ctrl+Tab / Ctrl+Shift+Tab |
| Új pillanatkép | Ctrl+Shift+P |
| Keresés | Ctrl+F |
| Keresés és csere | Ctrl+H, vagy a keresőmező nagyítója |
| Következő / előző találat | F3 / Shift+F3, vagy Ctrl+G / Ctrl+Shift+G |
| Betűméret, előnézetben nagyítás | Ctrl és + / - / 0, vagy Ctrl+görgő |
| Oldalsáv | Ctrl+Shift+B, vagy a fülsor menügombja |
| Sortörés új bekezdés nélkül | Shift+Enter |
| Görgetés a görgő lenyomásával | lenyomva húzva, vagy rákattintva és az egeret mozgatva, a következő kattintásig |

A pillanatkép azért nem Ctrl+Alt+S, mert a magyar billentyűzeten a Ctrl+Alt az AltGr, amely karaktereket ír. Ugyanezért
egyetlen gyorsbillentyű sem használ Altot.

Ugyanaz a formázó parancs másodszorra leveszi a jelölést; a jobb gombos menüben is megvannak.

- **Helyesírás**: a Windows ellenőrzőjével, a telepített nyelvek közül azzal, amelyik a szöveghez illik. Csak aláhúz; a javaslatok a
  jobb gombos menü tetején vannak. A szereplők nevét és a címlap kulcsszavait nem jelöli.
- **Oldalsáv**: a jelenetek húzással átrendezhetők a szövegükkel együtt, a jegyzetek a jelenetük alatt látszanak. A szereplőknél a
  jelenetek, a replikák és a szavak száma áll.
- **Forgatókönyv menü**: oldalméret, oldalszámok, dokumentumnév (a fájl neve) a lapok tetején, jelenetszámok rögzítése és törlése.
- **Változások jelölése**: egy pillanatkép jobb gombos menüjében; a PDF és a nyomtatás csillagot tesz a változott sorok mellé.
- **Kettős párbeszéd**: a második szereplő neve után `^`; a lapon a két párbeszéd egymás mellé kerül. A második replikában állva a Forgatókönyv » Kettős párbeszéd menüpont, a Ctrl+Shift+D vagy a jobb gombos menü teszi fel és veszi le.
- **Megosztás gomb**: PDF, Final Draft, nyomtatás és a Windows megosztási ablaka.
- **Mintaforgatókönyv**: szerkeszthető, de a program indulásakor és a munkamenet folytatásakor visszaáll az eredetire.

## Eltérések a Mac-es változattól

- Nincs automatikus mentés: bezáráskor rákérdez, ahogy a Windows-os szerkesztők. A címsorban a `●` jelzi a mentetlen változást.
- A keresés és csere saját sávban van, Macen a rendszerében.
- A magyar felület nem törhető szóközei betöltéskor kerülnek a szövegekbe (`Strings.Load`), Macen az építéskor.
- A Quick Look-bővítménynek nincs megfelelője, az Intéző nem mutat előnézetet.
- Nincs trackpados dupla koppintás a szerkesztőben; az előnézetben van.
- Az eszköztár nem szabható testre; keskeny ablakban a gombok maguktól a `…` menübe kerülnek.
- A szöveg kijelölése a rendszer kiemelőszínét használja.
- A témák papírszínei a Mac-es értékekkel egyeznek, de itt az egész ablakot is színezik; a PDF mindig fekete-fehér.

## Felépítés

- `src/Scripter.Core`: platformfüggetlen mag, a Swift-kód párja: `Fountain`, `FountainEditing`, `ScriptTools`, `Pagination`,
  `Snapshots`, `FinalDraft`, `Spelling`, `Themes`, `PdfRenderer`, `HelpContent`, `SampleScript`, `UndoHistory`, `Updates`, és az asszisztensé:
  `McpProtocol`, `McpText`, `McpPipe`, `AssistantEdits`. A fordítások a `translations.txt`-ből jönnek, a Windows-specifikusakat a `windows-strings.txt` adja hozzá.
- `src/Scripter.App`: a felület. `ScriptEditorView`: a szerkesztő RichEditBox-szal (a fókusz mód és a
  helyesírás külön fájlban); `SpellChecker`: a Windows ellenőrzője; `HelpWindow`: a súgó; `SettingsWindow`: a Beállítások; `Restart`: újraindítás nyelvváltáskor és frissítéskor; `Updater`, `UpdateWindow`: a frissítő; `PlainLook`: a fekete-fehér ablakok színei; `McpServer`: az asszisztens eszközei; `PaperBackground`: a papírminták;
  `ScriptWindow`: az ablak, a fülek és a menük; `ScriptDocumentView`: egy nyitott dokumentum; `ThemeChrome`: a téma az ablakon;
  `SelfTest`: a futó vezérlő ellenőrzése.
- `src/Scripter.Setup`: a telepítő és az eltávolító, egy projektből. .NET-keretrendszer 4.8-ra épül, mert az a Windows 11 része, így
  a telepítőhöz semmit nem kell előre telepíteni. Saját szövegei: `setup-strings.txt`.
- `tests/Scripter.Core.Tests`: a Mac-es tesztek portja, plusz a Mac-es fájlformátum ellenőrzése.

## A Mac-es projekttől való függetlenség

A `windows` mappa semmit nem olvas a `mac` mappából, ezért az szabadon cserélhető vagy felülírható. A `translations.txt` a Mac-es
tábla másolata: ha a Macen új szöveg kerül a táblába, és itt is kell, innen kell átmásolni (`mac/Resources/translations.txt`).
A fájlformátum (a `.fountain`, `.txt` és a pillanatképek) mindkét oldalon külön van megvalósítva, ezért ha a Macen változik,
a Windows-os `Snapshots.cs`-t is követni kell vele.

## Licenc

A Scripter MIT-licencű, a szövege a [LICENSE](LICENSE) fájlban van. A kész programban lévő külső összetevőkre a saját licencük érvényes.

## Külső összetevők és licencek

A forráskódban nincs külső kód: minden összetevő a NuGetről jön építéskor. A kész program viszont magával viszi őket, ezért
a licencszövegek a `Licenses` mappában ott vannak mellette, a felsorolásuk pedig a névjegyben is. Az összesítés a
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt); a `Licenses` mappa többi fájlját a build a felhasznált csomagokból másolja.

| Összetevő | Licenc |
| --- | --- |
| PDFsharp 6.2.4, .NET, C#/WinRT | MIT |
| WebView2 (a WinUI része) | BSD jellegű |
| Windows App SDK (WinUI), Windows SDK, DiaSymReader | a Microsoft saját feltételei: nem nyílt forrású, de az alkalmazás részeként terjeszthető |

Ezekre figyelni kell:

- **A PDFsharp a 6.2.4-es verzión marad**: ez az utolsó MIT-licencű kiadás, a későbbiek AGPL vagy fizetős licenc alatt vannak.
- **A PDFsharp 6.2.4 lehagyja a tömörített részek végéről az ellenőrzőösszeget**, és a Windows saját PDF-rajzolója emiatt ritkán üresen
  jelenít meg egy oldalt (előnézet, nyomtatás, `preview_page`). A `PdfRepair` (`PdfRenderer.cs`) ezért mentés után pótolja.
- **A PDFsharp nem használt részei kimaradnak a programból** (`DropUnusedPdfSharp`): a `PdfSharp.WPFonts` Segoe WP betűkészleteinek
  nincs megadva a licence.
- **Csak a WinUI csomagja kell**, nem a teljes `Microsoft.WindowsAppSDK`: az mesterségesintelligencia-részeket is hozna, külön feltételekkel.
- Csomagfrissítéskor a `Scripter.App.csproj` `CopyLicenses` részében és a THIRD-PARTY-NOTICES.txt-ben is át kell írni a verziót.
