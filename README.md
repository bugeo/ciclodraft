# CicloDraft

Programma desktop (Avalonia 12 / .NET 10, Windows e macOS) per disegnare piste ciclabili, marciapiedi e
carreggiate a partire da un GeoPackage, con segnaletica orizzontale, ingombri dei passi carrai e delle manovre,
sezioni, vista 3D ed esportazione DXF, 3D (glTF/GLB), CSV, PDF e fotoinserimento.

## Struttura del repository

| Cartella | Contenuto |
|---|---|
| `src/` | il programma: soluzione `CicloDraft.sln`, progetto `CicloDraft.csproj`, codice, temi, esempi (`src/samples`) e script per l'app Mac (`src/packaging`) |
| `docs/` | il sito web, pubblicato con GitHub Pages su <https://bugeo.github.io/ciclodraft/> |

La guida d'uso è nel [wiki](https://github.com/bugeo/ciclodraft/wiki) e in [src/LEGGIMI.md](src/LEGGIMI.md).

## Compilare

Serve il .NET 10 SDK. Con Visual Studio 2026 (Visual Studio 2022 non supporta .NET 10) apri `src/CicloDraft.sln` e premi F5;
da riga di comando:

```
cd src
dotnet run -c Release
```

Eseguibile Windows in un solo file (dalla cartella `src`):

```
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o pub
```

App per Mac (Apple Silicon `osx-arm64`, Intel `osx-x64`):

```
dotnet publish -c Release -r osx-arm64 --self-contained -o pub
python3 packaging/make_mac_app.py pub CicloDraft-mac.zip
```

I modelli per la rimozione delle auto nel fotoinserimento (circa 335 MB) non sono nel repository: stanno nella release
`modelli-v1` e il programma li scarica da solo la prima volta che servono.

## Compilazione automatica

Su GitHub la compilazione è automatica (`.github/workflows/compila.yml`):

- a ogni push che cambia `src/` GitHub esegue la prova automatica e compila `CicloDraft.exe` e le due app per Mac;
  i file si scaricano dalla scheda **Actions**, nella compilazione, sotto *Artifacts* (per 30 giorni);
- con un tag `v1.2.3` (script `pubblica_versione`) crea anche la release **CicloDraft 1.2.3** con i tre file, che
  diventa l'ultima versione: è quella del pulsante *Scarica* del sito.

## Server MCP

Con il programma aperto, un assistente AI (per esempio Claude Desktop, collegato dal menu *Assistente AI*) lavora sul
progetto aperto tramite [MCP](https://modelcontextprotocol.io): legge, disegna, modifica ed esporta. `CicloDraft --mcp` è
il ponte su stdin/stdout verso la finestra aperta, `CicloDraft --mcp-solo` il server a sé stante sui file `.ciclo`. Vedi [src/LEGGIMI.md](src/LEGGIMI.md#server-mcp-assistenti-ai).

## Licenza

CicloDraft è software libero, distribuito con la licenza **GNU General Public License v3.0 o successiva**
(GPL-3.0-or-later): vedi il file [LICENSE](LICENSE).

## Guida

Tutte le funzioni sono descritte nel [wiki](https://github.com/bugeo/ciclodraft/wiki) e in [src/LEGGIMI.md](src/LEGGIMI.md).
