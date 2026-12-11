# Overtray

[English: README.md](README.md)

A Windows tálca kiterjesztése egy régi Android telefonra: értesítések és hangkimenet-váltó
a telefon böngészőjében.

Az Overtray a Windows tálcán fut. Minden értesítés, ami megjelenik a Windows értesítési
központjában, nagy kártyaként jelenik meg egy töltőn tartott Android telefon böngészőjében,
és ugyanezen az oldalon lehet a PC hangkimenetét váltani hangszóró, fejhallgató és HDMI
között. Nincs Android-alkalmazás, nincs fiók, nincs felhő: a telefon a saját
Tailscale-hálózatodon keresztül beszél a PC-vel.

A program felülete (a telefonos oldal és a tálcamenü) angol nyelvű.

## Képernyőképek

<p>
  <img src="docs/screenshots/1-portrait.png" width="220" alt="Főképernyő">
  <img src="docs/screenshots/3-output-menu.png" width="220" alt="Hangkimenetek listája">
  <img src="docs/screenshots/4-muted.png" width="220" alt="Némítva">
  <img src="docs/screenshots/16-notification-detail.png" width="220" alt="Egy alkalmazás összes értesítése">
</p>
<p>
  <img src="docs/screenshots/2-landscape.png" width="450" alt="Fekvő nézet">
  <img src="docs/screenshots/3-output-menu-landscape.png" width="450" alt="Hangkimenetek listája, fekvő nézet">
</p>

Az összes állapot: [docs/screenshots](docs/screenshots).

## Hogyan működik

- A PC-n egy kis .NET 10-es tálcaalkalmazás fut. Másodpercenként lekérdezi a Windows
  értesítésfigyelőjét, és az eseményeket a memóriában tartja.
- Ugyanabban a folyamatban egy webkiszolgáló figyel, kizárólag a `127.0.0.1` címen.
- A `tailscale serve` teszi elérhetővé `https://<gépnév>.<tailnet>.ts.net` címen, érvényes
  tanúsítvánnyal, csak a tailnetről.
- A telefon egyetlen oldalt nyit meg, feliratkozik a Server-Sent Events csatornára, és
  magától újracsatlakozik, ha megszakad.

A telefonon a Tailscale-en és egy böngészőn kívül semmit nem kell telepíteni.

## Követelmények

- Windows 11 a PC-n.
- Tailscale a PC-n és a telefonon, ugyanabba a tailnetbe bejelentkezve.
- Android telefon Chrome-mal. Ugyanarról a tailnetről bármilyen modern böngésző működik, de
  a képernyő ébrentartása és a rezgés Chrome- és Android-specifikus.
- Be kell kapcsolni a HTTPS-tanúsítványokat a tailnethez (egy kapcsoló a Tailscale admin
  konzolján).

## Telepítés

1. Kapcsold be a **HTTPS Certificates** beállítást a Tailscale admin konzolján (DNS oldal).
2. A PC-n futtasd ezt: `tailscale serve --bg http://127.0.0.1:47800`, vagy
   `scripts/tailscale-serve.ps1`.
3. Importáld a kiadáshoz tartozó `overtray.cer` fájlt a **Local Machine → Trusted People**
   tárba (egyszer, rendszergazdaként).
4. Telepítsd a `.msix` csomagot a legutóbbi GitHub-kiadásból.
5. Jobb klikk a tálcaikonra → **Notification access** → engedélyezés.
6. Jobb klikk a tálcaikonra → **Pair phone**, olvasd be a QR-kódot a telefonnal.

A QR-kód két percig érvényes, és csak egyszer használható párosításra. A munkamenet egy
évig él, és a PC újraindítását is túléli; a tálcamenüből bármikor visszavonhatod.

A részletek, a telefon akkumulátor-beállításai és a hibaelhárítás:
[docs/SETUP.md](docs/SETUP.md). Fejlesztői környezet:
[docs/SETUP.md#developers](docs/SETUP.md#developers).

## Adatvédelem

- Az értesítések kizárólag a memóriában élnek. A PC az utolsó ötöt tartja, a telefon oldala
  megjeleníti őket és nem tárol semmit. Értesítésszöveg soha nem kerül lemezre vagy a
  naplóba.
- A webkiszolgáló csak a loopback interfészen figyel, bejutni kizárólag a Tailscale-en
  keresztül lehet. `tailscale funnel`-t soha nem használ, így az internetről semmi nem
  érhető el.
- A párosítás egyszer használatos QR-kóddal történik. A munkamenet visszavonható, HttpOnly
  cookie; a tálcamenüből lehet visszavonni.
- A ts.net tanúsítvány bekerül a nyilvános Certificate Transparency naplókba, a gépneveddel
  együtt. Használj semmitmondó gépnevet; lásd a [docs/SETUP.md](docs/SETUP.md) fájlt.

## Fordítás forrásból

.NET 10 SDK kell hozzá.

```bash
# Core logika és tesztek, bárhol: Linux, macOS, Windows
dotnet test tests/Overtray.Core.Tests -c Release

# A Windows-alkalmazás fordítási ellenőrzése Linuxon (az EnableWindowsTargeting a csprojban van)
dotnet build src/Overtray.App -c Release

# Windowson: fejlesztői csomag készítése, aláírása és a telepítő parancs kiírása
pwsh -File packaging/build-msix.ps1 -Dev
```

Az értesítésfigyelőnek csomagazonosító kell, ezért az alkalmazáshoz a `dotnet run` nem elég:
készíts fejlesztői MSIX-et, majd `Add-AppxPackage`-dzsel telepítsd. A fejlesztői tanúsítvány
és a Tailscale lépései a [docs/SETUP.md#developers](docs/SETUP.md#developers) szakaszban
vannak.

A tervezés a [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), a mögötte lévő mérések a
[docs/PROBES.md](docs/PROBES.md), a Core nyilvános API-ja a
[docs/CORE-API.md](docs/CORE-API.md) fájlban.

## Projekt

- [Közreműködés](CONTRIBUTING.md)
- [Biztonsági irányelvek](SECURITY.md)
- [Változásnapló](CHANGELOG.md)
- [Harmadik féltől származó kód](THIRD-PARTY-NOTICES.md)
- [English README](README.md)

## Licenc

MIT, lásd a [LICENSE](LICENSE) fájlt.
