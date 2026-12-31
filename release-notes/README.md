# Kiadási leírások

Egy kiadás, egy fájl, angolul: a GitHub-kiadás (Releases) leírásába szó szerint bemásolható.

**Az ellenőrzőösszegeket a feltöltés előtt újra ki kell számolni**, mert minden új build más összeget ad. A táblázatba a
ténylegesen feltöltött fájlok összege kerüljön.

Windowson, a `Scripter` mappában:

```powershell
Get-FileHash windows\dist\Scripter-Setup.exe
```

Macen, a `Scripter` mappában:

```bash
shasum -a 256 mac/dist/Scripter-1.0.dmg
```

A `v1.0.md`-ben lévő összegek: `Scripter-Setup.exe` 2026. december 31., 12:04; `Scripter-1.0.dmg` 2026. december 31., 12:31.
