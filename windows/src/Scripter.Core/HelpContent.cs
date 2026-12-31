namespace Scripter.Core;

/// <summary>The text of the help window. It is in the translation tables like the rest of the interface, with a little
/// markup: `…` is a key or a piece of Fountain, shown as a key cap; **…** is emphasis; ⟦…⟧ is a menu item, shown as the menu
/// shows it, from the menu's own translation.</summary>
public static class HelpContent
{
    public const string Title = "Scripter súgó";
    public const string Developers = "Fejlesztők";
    public const string Introduction = "A Scripter forgatókönyvíró program a Fountain formátumra épül: sima szöveget írsz, a forgatókönyv szabványos formáját pedig a program adja meg. A kész művet nyomdakész PDF-be vagy Final Draft formátumba exportálhatod.";

    public static readonly (string Title, string[] Items)[] Sections =
    [
        ("Első lépések",
        [
            "Induláskor az üdvözlőablakban új forgatókönyvet kezdhetsz (`↩`), megnyithatsz egy meglévőt, vagy folytathatod az előző munkamenetet.",
            "Új forgatókönyv: `Ctrl+N`, megnyitás: `Ctrl+O`, mentés: `Ctrl+S`. A fájl `.fountain` kiterjesztésű sima szöveg. Bezáráskor a program rákérdez a nem mentett változásokra.",
            "A ⟦Mintaforgatókönyv megnyitása⟧ menüpont kész példát mutat a formátumra.",
            "Final Draft (`.fdx`) fájl is megnyitható és menthető. A Final Draft formátum a jegyzeteket, a szakaszokat és a pillanatképeket nem őrzi meg; ezekhez a ⟦Mentés másként…⟧ ablakban válaszd a Fountain formátumot.",
        ]),
        ("Írás",
        [
            "A sorok típusát a program a szövegből ismeri fel. A **jelenetcím** `BELSŐ.`, `KÜLSŐ.`, `INT.` vagy `EXT.` kezdetű sor, a **szereplő** csupa nagybetűs név egy üres sor után.",
            "`↩`: új sor a következő elemmel, a formázás magától jön; szereplő után párbeszéd következik. `⇧↩`: sortörés új bekezdés nélkül.",
            "`Tab`: üres sorban váltogat a cselekmény, a szereplő, a jelenetcím és az átmenet között; párbeszédben instrukciót kezd.",
            "`⌘1`–`⌘6`: a sortípus közvetlen kiválasztása. A fejléc első gombja is mutatja és váltja.",
            "A már szereplő neveket gépelés közben felajánlja; `↩` vagy `Tab` elfogadja, további gépelés felülírja.",
            "A helyesírást gépelés közben ellenőrzi, de nem javít magától. A szereplők nevét nem jelöli hibának.",
            "`⌘B`, `⌘I`, `⌘U`: félkövér, dőlt és aláhúzott a kijelölt szövegre, még egyszer leveszi. Jegyzet: `⌥⌘N`, kihagyott rész: `⌥⌘K`, középre zárás: `⌥⌘C`. A ⟦Formázás⟧ menüben és a jobb gombos menüben is megvan.",
        ]),
        ("Jelölések",
        [
            "Kiemelés: `**félkövér**`, `*dőlt*`, `_aláhúzott_`.",
            "Jegyzet: `[[…]]`, kihagyott rész: `/* … */`, szakasz: `# Cím`, összefoglaló: `= szöveg`. Ezek a PDF-ben nem jelennek meg.",
            "Oldaltörés: `===`, középre zárt szöveg: `> szöveg <`, kényszerített átmenet: `> ÁTTŰNÉS`.",
            "Kettős párbeszéd: a második replikában állva a ⟦Kettős párbeszéd⟧ menüpont (`⇧⌘D`) a szereplő neve után teszi a `^` jelet, például `BENCE ^`, újra kiválasztva leveszi. A PDF-ben a két párbeszéd egymás mellé kerül, a szerkesztőben egymás alatt marad.",
            "Címlap: a ⟦Címlap…⟧ menüpont (`⇧⌘T`) egy űrlapon szerkeszti; a fájl elején `Title:` és `Author:` sorokként áll.",
        ]),
        ("Az oldalsáv",
        [
            "**Jelenetek**: kattintásra a jelenethez ugrik.",
            "**Szereplők**: egy névre kattintva kiemeli az összes előfordulását; `⌘G` és `⇧⌘G` lép közöttük, `Esc` kikapcsolja.",
            "**Változatok**: pillanatképek a forgatókönyvről (`⌥⌘S`). Ugyanabban a fájlban tárolódnak; egészben visszaállíthatók, vagy részletek másolhatók ki belőlük.",
            "**Véglegesítéskor mindig exportálj** PDF-be vagy Final Draft formátumba: a `.fountain` fájl végén ott maradnak a pillanatképek, a régi változatok szövegével együtt.",
            "A jelenetek húzással átrendezhetők, a szövegükkel együtt. A jegyzetek a jelenetük alatt látszanak, kattintásra odaugranak.",
            "A szereplők mellett látszik, hány jelenetben szólalnak meg, hány replikájuk és hány szavuk van.",
            "Az oldalsáv `⌃⌘S`-sel rejthető el és hozható vissza.",
        ]),
        ("Keresés",
        [
            "`⌘F`: keresés a fejléc keresőmezőjében; `↩` a következő találatra ugrik.",
            "`⌥⌘F`: keresés és csere egyesével vagy mindenhol, visszavonhatóan.",
            "A keresőmező nagyítójára kattintva egy menüből a keresés és csere is elindítható.",
        ]),
        ("Előnézet és export",
        [
            "`⇧⌘R`: nyomdakész előnézet oldalakra tördelve. Az ⟦Oldalméret⟧ menüben A4 vagy US Letter választható.",
            "`⇧⌘E`: exportálás PDF-be, `⌘P`: nyomtatás.",
            "A ⟦Forgatókönyv⟧ menüben az ⟦Oldalszámok⟧ (nincs, a második oldaltól vagy minden oldalon) és a ⟦Dokumentumnév a lapok tetején⟧ állítható; az előnézetre, a PDF-re és a nyomtatásra is érvényes.",
            "A fejléc megosztás gombja egy menüben kínálja a PDF-et, a Final Draft formátumot, a nyomtatást és a rendszer megosztási lehetőségeit.",
            "Az ⟦Exportálás Final Draft formátumba…⟧ menüpont `.fdx` fájlt készít a címlappal, a jelenetszámokkal és a kettős párbeszéddel.",
            "A ⟦Jelenetszámok rögzítése⟧ a jelenetcímek után írja a számukat, így új jelenetnél sem változnak (`12A`, `12B`). Egy pillanatkép jobb gombos menüjében a ⟦Változások jelölése ehhez képest⟧ után a PDF csillaggal jelöli a változott sorokat.",
        ]),
        ("Megjelenés",
        [
            "A ⟦Megjelenés⟧ menüben és a fejléc palettagombjával papírstílus választható, mindegyik világos és sötét változattal. A PDF mindig fekete-fehér.",
            "`Ctrl++`, `Ctrl+-`, `Ctrl+0`: betűméret, előnézetben nagyítás. A `Ctrl` lenyomva tartása közben a görgő is nagyít.",
            "`⇧⌘F`: fókusz mód. Csak az épp írt bekezdés éles, a gépelt sor a nézet közepén marad.",
            "A palettagomb mellett a fókusz mód kapcsolója áll.",
            "`⌘,`: beállítások. Az **MI-asszisztens** fülön engedélyezheted, hogy egy MCP-n kapcsolódó asszisztens, például a Claude, olvassa és szerkessze a megnyitott forgatókönyveket.",
        ]),
    ];

    /// <summary>Every key, for the check that each has a translation.</summary>
    public static IEnumerable<string> AllKeys => [Title, Developers, Introduction, .. Sections.SelectMany(s => s.Items.Prepend(s.Title))];

    public enum PieceKind { Text, Strong, Key, MenuItem }

    public readonly record struct Piece(PieceKind Kind, string Text);

    /// <summary>A translated paragraph, cut at its markup. Key caps first, as they may hold asterisks of their own.</summary>
    public static List<Piece> Pieces(string paragraph)
    {
        var result = new List<Piece>();
        void Add(PieceKind kind, string text)
        {
            if (text.Length != 0) result.Add(new Piece(kind, text));
        }
        string[] parts = paragraph.Split('`');
        for (int i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 1)
            {
                Add(PieceKind.Key, parts[i]);
                continue;
            }
            string[] runs = parts[i].Split("**");
            for (int j = 0; j < runs.Length; j++)
            {
                if (j % 2 == 1)
                {
                    Add(PieceKind.Strong, runs[j]);
                    continue;
                }
                string rest = runs[j];
                while (rest.IndexOf('⟦') is >= 0 and var open && rest.IndexOf('⟧', open) is >= 0 and var close)
                {
                    Add(PieceKind.Text, rest[..open]);
                    Add(PieceKind.MenuItem, Strings.L(rest[(open + 1)..close]));
                    rest = rest[(close + 1)..];
                }
                Add(PieceKind.Text, rest);
            }
        }
        return result;
    }
}
