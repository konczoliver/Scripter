# Kiadási leírások

Egy kiadás, egy fájl, angolul: a GitHub-kiadás (Releases) leírásába szó szerint bemásolható.

## Verziószámok

- **Javítás:** az utolsó szám nő (1.0 → 1.0.1 → 1.0.2).
- **Új funkció:** a középső szám nő, az utolsó elmarad (1.0.2 → 1.1 → 1.2).
- **Nagy átalakítás**, vagy ha a régi fájlokkal már nem fér össze: az első szám nő (2.0).

A Mac-es és a Windowsos app verziószáma közös. Ha egy javítás csak az egyiket érinti, a másik számát nem kell átírni: a kiadáshoz a
változatlan telepítője kerül, és a leírás megmondja, hogy nem változott. A következő saját változásakor az akkori közös számot kapja.

- Mac: `mac/Resources/Info.plist` és `mac/Resources/QuickLook-Info.plist`, a `CFBundleShortVersionString`; a `CFBundleVersion`
  minden kiadással eggyel nő.
- Windows: `windows/Directory.Build.props`, a `Version`.

A következő számot az a Claude választja ki, amelyik az első változtatást teszi a legutóbbi közzétett kiadás óta, a fenti szabályok
szerint; a felhasználónak ezt nem kell külön megírnia. Ilyenkor létrehozza a `v<szám>.md` fájlt. Amíg a kiadás nincs közzétéve, a másik
oldal ugyanezt a számot használja, és ugyanabba a fájlba írja a saját változásait.

Közzétett kiadás fájljait nem cseréljük le: minden változás új verziószámot kap.

## Ellenőrzőösszegek

**Az ellenőrzőösszegeket a feltöltés előtt újra ki kell számolni**, mert minden új build más összeget ad. A táblázatba a
ténylegesen feltöltött fájlok összege kerüljön.

Windowson, a `Scripter` mappában:

```powershell
Get-FileHash windows\dist\Scripter-Setup-<verzió>.exe
```

Macen, a `Scripter` mappában:

```bash
shasum -a 256 mac/dist/Scripter-<verzió>.dmg
```

A `v1.0.md`-ben lévő összegek: `Scripter-Setup.exe` 2026. december 31., 12:04; `Scripter-1.0.dmg` 2026. december 31., 12:31.

A `v1.1.md`-ben lévő összegek: `Scripter-1.1.dmg` 2026. december 31.; `Scripter-Setup-1.1.exe` 2026. december 31., 16:55.
Az 1.1-től a Windowsos telepítő nevében is ott a verzió, mert a frissítő onnan olvassa ki: feltöltéskor ne nevezd át. A `windows/dist`
mappában a szám nélküli `Scripter-Setup.exe` az 1.0-é.

A `v1.1.1.md`-ben lévő összegek: `Scripter-Setup-1.1.1.exe` 2027. január 2., 10:59; `Scripter-1.1.1.dmg` 2027. január 2., 11:07.
Az 1.0.1 nem jelent meg külön, a javítása az 1.1-ben van.
