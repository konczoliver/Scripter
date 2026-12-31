namespace Scripter.Core;

/// <summary>Uses every line type and markup, so it also tries out the parser, the layout and the exports.</summary>
public static class SampleScript
{
    public const string HungarianText = """
    Title: Határidő
    Credit: írta
    Author: Minta Szerző
    Draft date: 2026. november

    # Első felvonás

    = Anna forgatókönyvet írna. Bence ehelyett forgatókönyvíró programot.

    /*
    Az eredeti nyitány: helikopteres felvétel a város fölött.
    Kihúzva, mert nincs rá pénz. És helikopter sincs.
    */

    KÜLSŐ. PANELHÁZ ERKÉLYE - HAJNAL

    Szürke hajnal. **ANNA** (34) egy bögre kihűlt kávé fölött mered a laptopjára. A képernyőn egyetlen szó: *Cím.*

    Bentről billentyűzetkopogás hallatszik. Gyors, lelkes, kitartó.

    ANNA
    (befelé kiabál)
    Bence! Hány óra van?

    BENCE (O.S.)
    Mindjárt kész vagyok!

    ANNA
    Nem azt kérdeztem.

    BELSŐ. NAPPALI - FOLYTATÓLAG

    **BENCE** (38) három monitor előtt ül, mindegyiken kód. Az asztalon pizzásdoboz, rajta egy cetli: _ANNA FORGATÓKÖNYVE – SEGÍTENI!!!_

    BENCE
    Nézd! Ha beírod, hogy BELSŐ, magától tudja, hogy jelenet.

    ANNA
    És azt is magától tudja, mi történik benne?

    BENCE
    (sértődötten)
    Az a te részed.

    Anna leül mellé. Nézi a képernyőt. Aztán Bencét. Aztán megint a képernyőt.

    ANNA
    Holnap reggel nyolcig le kell adnom. Megígérted, hogy segítesz.

    BENCE
    Segítek! Írok neked egy programot, amiben tíz perc alatt megírod.

    ANNA
    Tavaly is írtál egy programot. A bevásárlólistához.

    BENCE
    És működik.

    ANNA
    Kenyér helyett háromszáz csavart rendelt.

    BENCE
    Az egy *funkció* volt.

    [[Itt hosszabb csend. Ha kell, a jelenet ketté is vágható.]]

    ANNA
    Nem programot kérek! Egy embert, aki leül mellém, és velem gondolkodik!

    BENCE ^
    Nem kell gondolkodni! A program gondolkodik helyetted, neked csak gépelni kell!

    Csend. Mindketten hallották, mit mondott a másik.

    ANNA
    Ezt most nem mondtad.

    BENCE
    (halkan)
    De. Sajnos mondtam.

    > VÁGÁS:

    .EMLÉKKÉP - EGYETEMI KOLLÉGIUM - ÉJSZAKA

    A fiatal Anna és a fiatal Bence egy emeletes ágy alsó szintjén. Bence gitározik. Rosszul.

    ~Ha te megírod a filmet,
    ~én megírom hozzá a gépet,
    ~és ha egyszer kész leszünk,
    ~Cannes-ba is elmegyünk.

    ANNA
    Ez nem rímel.

    BENCE
    Majd a gép kijavítja.

    ÁTTŰNÉS:

    ===

    # Második felvonás

    = Éjfél után a program elkészül. A forgatókönyv nem.

    BELSŐ. NAPPALI - ÉJFÉL

    Anna egyedül gépel. Bence a kanapén alszik, az ölében billentyűzet.

    !CSEND.

    Anna beír egy jelenetcímet. A program magától nagybetűsít, magától behúz, magától a helyére tesz mindent.

    ANNA
    (suttogva)
    Jó. Ez tényleg ügyes.

    Rezeg a telefon. Anna kihangosítja.

    @Fesztiválos Kati (V.O.)
    Anna, drágám, csak emlékeztetlek: reggel nyolc. Nem nyolc óra öt. És PDF-ben, ne abban a furcsa formátumban, amit tavaly küldtél.

    Anna leteszi. Bence felül.

    BENCE
    PDF-be is exportál! Meg Final Draftba. Oldalszámot is tesz rá.

    ANNA
    Bence. Nincs mit exportálni. Egy oldalam van.

    BENCE
    Egy *szép* oldalad van.

    Anna lecsukja a laptopot. Nem dühösen, csak fáradtan. Az rosszabb.

    BELSŐ. NAPPALI - HAJNALI NÉGY

    Anna a kanapén alszik. Bence a laptop előtt ül. Nem kódol: *ír*. Lassan, sokat töröl.

    BENCE
    (magának)
    Belső. Nappali. Hajnali négy.

    Megáll. Ránéz Annára. Aztán gépel tovább.

    BELSŐ. NAPPALI - REGGEL 7:52

    Napfény. Anna felriad. A laptop nyitva, rajta egy kész forgatókönyv. A címlapon: **HATÁRIDŐ**, írta Anna és Bence.

    ANNA
    Te... megírtad?

    BENCE
    Ketten írtuk. Te egész éjjel kiabáltál, én leírtam.

    Anna görget. Jelenetek, párbeszédek, még egy dal is. Aztán az utolsó oldal.

    Megdermed.

    ANNA
    Bence. Mi ez az utolsó jelenet?

    BENCE
    Milyen utolsó jelenet? Én csak a hatodikig jutottam.

    Anna lassan felé fordítja a képernyőt. Az utolsó sor, amit egyikük sem írt:

    > ANNA MEGNYOMJA AZ EXPORTÁLÁST. <

    A kurzor villog. Aztán magától lép egy sort lejjebb, és gépelni kezd.

    Az óra: 7:59. Anna ujja a billentyű fölött.

    > FOLYTATÁSA KÖVETKEZIK <

    """;

    public const string EnglishText = """
    Title: Deadline
    Credit: written by
    Author: Sample Author
    Draft date: November 2026

    # Act One

    = Anna wants to write a screenplay. Ben writes a screenwriting app instead.

    /*
    The original opening: a helicopter shot over the city.
    Cut, because there is no money for it. Or a helicopter.
    */

    EXT. APARTMENT BALCONY - DAWN

    Grey dawn. **ANNA** (34) stares at her laptop over a mug of cold coffee. On the screen, a single word: *Title.*

    From inside, the sound of typing. Fast, eager, relentless.

    ANNA
    (calling inside)
    Ben! What time is it?

    BEN (O.S.)
    Almost done!

    ANNA
    That's not what I asked.

    INT. LIVING ROOM - CONTINUOUS

    **BEN** (38) sits in front of three monitors, code on every one. On the desk, a pizza box with a sticky note: _ANNA'S SCREENPLAY – HELP!!!_

    BEN
    Look! Type INT and it knows it's a scene.

    ANNA
    Does it also know what happens in it?

    BEN
    (offended)
    That's your part.

    Anna sits down beside him. Looks at the screen. Then at Ben. Then at the screen again.

    ANNA
    It's due tomorrow at eight. You promised you'd help.

    BEN
    I am helping! I'm writing you an app you can write it in, in ten minutes.

    ANNA
    You wrote me an app last year. For the shopping list.

    BEN
    And it works.

    ANNA
    It ordered three hundred screws instead of bread.

    BEN
    That was a *feature*.

    [[A longer silence here. The scene can be split if needed.]]

    ANNA
    I don't want an app! I want someone to sit next to me and think with me!

    BEN ^
    You don't need to think! The app thinks for you, all you have to do is type!

    Silence. They both heard what the other one said.

    ANNA
    You did not just say that.

    BEN
    (quietly)
    I did. Sorry.

    > CUT TO:

    .FLASHBACK - COLLEGE DORM - NIGHT

    Young Anna and young Ben on the bottom bunk. Ben plays the guitar. Badly.

    ~If you will write the movie,
    ~I'll build the thing to write it,
    ~and when we both are done,
    ~to Cannes we'll take a ride.

    ANNA
    That doesn't rhyme.

    BEN
    The app will fix it.

    DISSOLVE TO:

    ===

    # Act Two

    = After midnight the app is finished. The screenplay is not.

    INT. LIVING ROOM - MIDNIGHT

    Anna types alone. Ben sleeps on the couch, a keyboard in his lap.

    !SILENCE.

    Anna types a scene heading. The app capitalizes it, indents it, puts everything in its place by itself.

    ANNA
    (whispering)
    Okay. That is actually clever.

    The phone buzzes. Anna puts it on speaker.

    @Festival Kate (V.O.)
    Anna, darling, just a reminder: eight in the morning. Not five past. And as a PDF, not in that strange format you sent last year.

    Anna hangs up. Ben sits up.

    BEN
    It exports to PDF! And Final Draft. It even adds page numbers.

    ANNA
    Ben. There's nothing to export. I have one page.

    BEN
    One *beautiful* page.

    Anna closes the laptop. Not angrily, just tired. Which is worse.

    INT. LIVING ROOM - 4 A.M.

    Anna sleeps on the couch. Ben sits at the laptop. He is not coding: he is *writing*. Slowly, deleting a lot.

    BEN
    (to himself)
    Interior. Living room. Four a.m.

    He stops. Looks at Anna. Then keeps typing.

    INT. LIVING ROOM - MORNING, 7:52

    Sunlight. Anna wakes with a start. The laptop is open on a finished screenplay. On the title page: **DEADLINE**, written by Anna and Ben.

    ANNA
    You... wrote it?

    BEN
    We wrote it. You shouted all night, I wrote it down.

    Anna scrolls. Scenes, dialogue, even a song. Then the last page.

    She freezes.

    ANNA
    Ben. What is this last scene?

    BEN
    What last scene? I only got as far as the sixth.

    Anna slowly turns the screen toward him. The last line, which neither of them wrote:

    > ANNA PRESSES EXPORT. <

    The cursor blinks. Then it moves down a line by itself, and starts typing.

    The clock: 7:59. Anna's finger above the key.

    > TO BE CONTINUED <

    """;

    /// <summary>Hungarian for a Hungarian system, English for everyone else.</summary>
    public static string Text => (Strings.Language == "hu" ? HungarianText : EnglishText).ReplaceLineEndings("\n");
}
