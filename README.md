<p align="center">
  <img src="docs/icon.png" alt="Aether logo" width="96" />
</p>

<h1 align="center">Aether Prohlížeč</h1>

<p align="center">
  Moderní, lehký a futuristický webový prohlížeč pro Windows s nativní integrací Google služeb.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/verze-1.6-00e5ff?style=for-the-badge" alt="Verze 1.6" />
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078d4?style=for-the-badge&logo=windows" alt="Windows 10/11" />
  <img src="https://img.shields.io/badge/.NET-10.0%20WPF-512bd4?style=for-the-badge&logo=dotnet" alt=".NET 10 WPF" />
</p>

---

## Ukázka vzhledu

![Aether Prohlížeč — náhled](docs/preview.png)

---

## Hlavní funkce

- **Futuristický tmavý design** — bezrámečkové okno, čistá úvodní obrazovka s živými hodinami, jemnou mřížkou a barevnou září.
- **Vlastní přehrávač videí (styl YouTube)** — přímá videa (`.mp4`, `.webm`, `.mov`, `.mkv`), místní soubory (`Ctrl+O`) i běžné weby dostanou tmavý přehrávač s posuvníkem a náhledem času, nastavením rychlosti (`0.5×`–`2×`), opakováním, přepínačem titulků (`CC`), tlačítkem **Stáhnout** a **Obraz v obraze (PiP)**.
- **Přetahování karet & více oken** — karty v horní liště lze volně přetahovat a měnit jejich pořadí, nebo kartu vytáhnout ven a otevřít ji v novém okně (případně připojit zpět do jiného okna Aetheru).
- **Živý Google našeptávač** — při psaní do horního adresního řádku i do vyhledávání na nové kartě se okamžitě nabízejí výsledky z Googlu, záložky a historie. Vyberete je šipkami `↑` / `↓` a potvrdíte `Enterem`.
- **Menu aplikací Google (9 teček 3×3)** — rychlý přístup k **15 službám** s ostrými barevnými vektorovými ikonami (Vyhledávání, Gmail, YouTube, Disk, Mapy, Gemini, Kalendář, Fotky, Překladač, Dokumenty, Tabulky, Prezentace, Meet, Keep, Zprávy).
- **Izolované lokální profily & Google účet** — každý profil má vlastní cookies, cache a relaci; po přihlášení se automaticky načte jméno, e-mail i profilová fotka.
- **Nativní výkon (WebView2 / Chromium)** — využívá systémové jádro Windows, takže má nízkou spotřebu paměti a automatické bezpečnostní aktualizace.
- **Záložky, historie a stahování** — přehledný postranní panel, přepínatelná lišta záložek a sledování průběhu stahování.

---

## Stažení a instalace

1. Přejděte do sekce **[Releases (vydání)](https://github.com/Ultrahrac/Aether/releases/latest)**.
2. Stáhněte soubor **`AetherBrowser-Setup-1.6.exe`**.
3. Spusťte instalátor — **nevyžaduje práva správce** a nainstaluje prohlížeč čistě do vašeho uživatelského profilu (`%LOCALAPPDATA%\Programs\AetherBrowser`).
4. Po dokončení najdete zástupce na **Ploše** i v nabídce **Start**. Instalátor obsahuje celý .NET runtime, takže nic dalšího nemusíte doinstalovávat *(stačí Windows 10/11 s vestavěným WebView2)*.

> **Poznámka k Windows SmartScreen:** Protože instalátor není digitálně podepsaný komerčním certifikátem, může Windows při prvním spuštění zobrazit upozornění „Neznámý vydavatel“. Klikněte na **Další informace → Přesto spustit**.

---

## Přizpůsobení

V prohlížeči Aether si snadno upravíte vzhled i chování podle sebe:

- **Barevný akcent (4 motivy):** klikněte vpravo nahoře na menu **⋮** a v sekci **Barevný akcent** přepněte mezi:
  - **Cyber Cyan** (azurová)
  - **Neon Violet** (fialová)
  - **Solar Emerald** (smaragdová)
  - **Hyper Amber** (jantarová)
- **Lišta záložek:** zobrazíte nebo skryjete ji v menu **⋮** nebo zkratkou `Ctrl+Shift+B`.
- **Přidání a odebrání dlaždic na nové kartě:** klikněte na dlaždici **+ Přidat** (nebo na hvězdičku v adresním řádku). Pro odebrání otevřete menu **⋮ → Správce záložek** (nebo `Ctrl+H` → **Záložky**) a klikněte na **✕**.
- **Vlastní profily:** klikněte na svůj avatar vpravo nahoře → **+ Přidat nový profil**, zvolte název a barvu. Každý profil má oddělené přihlášení k Google účtu.
- **Připnutí na hlavní panel Windows:** klikněte pravým tlačítkem na ikonu Aetheru na ploše nebo na běžící okno na liště a zvolte **Připnout na hlavní panel**.

---

## Rychlý tutoriál & klávesové zkratky

| Zkratka | Akce |
| :--- | :--- |
| `Ctrl+T` | Otevřít nový panel |
| `Ctrl+N` | Otevřít nové okno |
| `Ctrl+O` | Otevřít místní video v Aether přehrávači |
| `Alt+P` | Obraz v obraze (PiP) na jakémkoli videu |
| `Ctrl+Shift+T` | Znovu otevřít poslední zavřený panel |
| `Ctrl+W` | Zavřít aktuální panel |
| `Ctrl+L` | Zaměřit adresní řádek (vyhledávání) |
| `↑` / `↓` + `Enter` | Výběr návrhu z Google našeptávače |
| `Ctrl+R` / `F5` | Obnovit stránku |
| `Ctrl+D` | Přidat / odebrat aktuální stránku ze záložek |
| `Ctrl+H` | Otevřít historii prohlížení |
| `Ctrl+J` | Otevřít stahování |
| `Ctrl+Shift+B` | Zobrazit / skrýt lištu záložek |
| `Ctrl+` `+` / `-` / `0` | Přiblížit / oddálit / obnovit 100 % |
| `Alt+←` / `Alt+→` | Zpět / vpřed |
| `Alt+Home` | Návrat na úvodní obrazovku |
| `F11` | Celá obrazovka |
| `F12` | Vývojářské nástroje (DevTools) |

---

## Soukromí a data

Veškerá osobní data uživatele (cookies, přihlášení ke Google účtu, záložky, historie a nastavení) se ukládají **výhradně lokálně** ve složce:

```text
%LOCALAPPDATA%\AetherBrowser
```

Instalační balíček neobsahuje žádná osobní data autora ani telemetrii.

---

## Sestavení ze zdrojového kódu (pro vývojáře)

Požadavky: **Windows 10/11**, **.NET 10 SDK**, volitelně **Inno Setup 6** pro tvorbu `.exe` instalátoru.

```powershell
# Sestavení Release verze
dotnet build AetherBrowser\AetherBrowser.csproj -c Release

# Vytvoření soběstačného balíčku (win-x64)
dotnet publish AetherBrowser\AetherBrowser.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=false -o publish\win-x64

# Sestavení instalátoru pomocí Inno Setup
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer.iss
```
