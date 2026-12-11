# CicloCAD

Programma desktop (Avalonia 12 / .NET 10) per disegnare marciapiedi, piste ciclabili e carreggiate
partendo da un GeoPackage con i muri delle abitazioni, ed esportare il progetto in DXF (metri).

## Avvio

- **Windows**: apri `CicloCAD.exe` (non serve installare nulla).
- **Mac**: scarica `CicloCAD-mac-AppleSilicon.zip` (Mac con chip M1/M2/M3/M4) oppure
  `CicloCAD-mac-Intel.zip` (Mac con processore Intel; lo dice  → *Informazioni su questo Mac*),
  fai doppio clic sullo zip e sposta `CicloCAD.app` dove preferisci (es. *Applicazioni*).
  L'app non è firmata da uno sviluppatore registrato Apple, quindi **la prima volta** apri il
  Terminale e scrivi queste due righe (trascina `CicloCAD.app` nella finestra del Terminale al
  posto del percorso):
  ```
  xattr -cr /Applications/CicloCAD.app
  codesign --force --deep --sign - /Applications/CicloCAD.app
  ```
  Poi si apre con un normale doppio clic. I modelli per la rimozione delle auto si scaricano da soli la prima
  volta che si usa «Rimuovi auto».
- **Da sorgente** (Windows, macOS, Linux): installa .NET 10 SDK, poi nella cartella `src` del repository
  esegui `dotnet run -c Release`.
  Con **Visual Studio 2026** (Visual Studio 2022 non supporta .NET 10; carico di lavoro *Sviluppo di applicazioni desktop .NET*) apri
  `src/CicloCAD.sln` e premi F5; con Rider o VS Code basta aprire la stessa soluzione o la cartella.
- Per provare subito ci sono due GeoPackage in `samples`:
  - `esempio_via.gpkg`: via dritta di 200 m con edifici sui due lati (EPSG:3003);
  - `esempio_curve.gpkg`: via di circa 265 m con curve leggere, un restringimento graduale
    (da circa 16 a 11,6 m tra le facciate, intorno a 130 m), un edificio avanzato di 2,2 m sul lato
    destro (circa 200 m), piccole rientranze e sporgenze delle facciate e vicoli laterali (EPSG:6707).

## Flusso di lavoro

0. **Dati di partenza** – dalla schermata iniziale, **Apri dati…** (o trascinando file e cartelle sulla finestra):
   GeoPackage, shapefile, archivi `.zip` scaricati dalla Regione (anche uno dentro l'altro: si estraggono da soli in
   una cartella temporanea, pulita dopo una settimana), cartelle intere, GeoJSON, KML/KMZ, GML, DXF ASCII.
   - Se i dati pesano più di 25 MB il programma propone di **ritagliarne solo una parte** (*Ritaglia una parte*, consigliato)
     oppure di aprirli tutti (*Apri tutto*).
   - Un GeoPackage si apre così com'è. Gli altri formati si convertono da soli in un GeoPackage, salvato accanto ai file
     (per i dati estratti da uno zip, o dove non si può scrivere, in `Documenti\CicloCAD`), con tutti i livelli di linee e
     poligoni e gli alberi, e si apre. Se i file sono in sistemi di riferimento diversi si passa dal ritaglio, per tenerne uno.
   - Un progetto `.ciclo`/`.ciclozip` trascinato si apre come progetto.
   - GeoJSON e KML sono in gradi: si portano in metri in **WGS 84 / UTM** (fuso 32 o 33, secondo la longitudine).
   - GML: il sistema di riferimento si legge da `srsName` (es. EPSG:7791).
   - DXF: un livello per layer CAD e tipo di geometria (polilinee chiuse = poligoni; blocchi e cerchi = punti).
     Il sistema di riferimento si riconosce solo se è Gauss-Boaga (EPSG 3003/3004 dall'intervallo delle coordinate).
     I codici numerici delle CTRN (diversi per ogni Regione) non sono ancora tradotti.
   - Non si leggono: File Geodatabase `.gdb` (esportalo in GeoPackage da QGIS) e DWG (salvalo come DXF).
   - *File → Ritaglia dati…* apre direttamente il ritaglio, descritto qui sotto.

   **Ritaglia dati** (per file grandi, es. il DBGT comunale, e per tutti i formati diversi dal GeoPackage).
   - *Aggiungi file* (o trascinali sulla finestra): gli stessi formati di *Apri dati…*, zip e cartelle compresi.
   - **Livelli**: *Tieni* = il livello va nel file ritagliato e si vede sulla mappa (un solo segno).
     Il programma propone i livelli utili (per il DBGT: `EDIFC_CR_EDF_IS` edifici, `EDI_MIN_CR_EDF_IS`
     edifici minori, `AC_PED` marciapiedi, `AC_VEI` carreggiate, `AC_CIC` ciclabili, `EL_STR` assi,
     `AR_STR`, `SV_STR`, `EL_DIV` cancellate, recinzioni e muretti, `MU_DIV_MU_DIV_SUP` muri divisori, e per il 3D `UN_VOL` con le altezze degli edifici e `ALBERO`). *Cerca* filtra l'elenco per nome.
   - **Area**: *Rettangolo* (trascina), *Poligono* (clic sui vertici, doppio clic per chiudere),
     coordinate E/N scritte a mano, oppure *Usa l'estensione del livello selezionato* (es. lo
     shapefile della zona di progetto). *Margine* allarga l'area di qualche metro.
   - Accanto a ogni livello compare quanti elementi cadono nell'area.
   - **Salva**: in modo predefinito strade, marciapiedi e assi vengono tagliati sul bordo dell'area,
     mentre gli edifici restano interi (servono completi per ricalcare i muri). In alternativa si può
     tagliare tutto o tenere tutto intero.
   - *Salva e apri in CicloCAD* scrive il nuovo GeoPackage (con attributi, quote Z e sistema di
     riferimento) e lo apre per disegnare. Il file originale non viene mai modificato. I livelli
     vuoti nell'area non vengono salvati. Uno shapefile senza `.prj` viene salvato con il sistema di
     riferimento degli altri livelli (non viene riproiettato).
   - Esempio: il DBGT di Mantova (123 MB, 86 livelli) ritagliato sull'area dello shapefile AC_PED
     diventa un file di 2 MB con 8 livelli, in meno di un secondo.

In alto ci sono i menu: **File** (Apri progetto, Apri dati, Ritaglia dati, Salva, Salva con nome, Condividi progetto),
**Modifica** (Annulla, Ripeti),
**Esporta** (DXF, 3D, CSV, PDF) e **Visualizza** (*Etichette con i nomi degli elementi*
sulla mappa, attive o no; DXF con o senza contesto, con o senza etichette). Il riquadro con la **cornice verde** è quello su cui agire adesso (stessi colori e stessa
guida di SpeedVision). A sinistra ci sono le schede **Gruppi (n) · Foto ins. (n) · Sezioni (n) · Elementi (n)** e, in fondo alla colonna, i **Livelli di base** (tra
parentesi quante voci ci sono; si vede un riquadro alla volta). I riquadri per
aggiungere o modificare un elemento compaiono a destra, sopra la mappa, solo quando servono: la mappa
resta sempre a tutta larghezza. La scelta del tipo e della modalità di *Aggiungi elemento* si apre al centro; quando si
comincia a disegnare il riquadro torna a destra. In fondo alla colonna di sinistra c'è sempre lo **stato** della
finestra (*navigazione*, *aggiunta elemento*, *modifica elemento*, *edit sezione*, *edit fotoinserimento*, *modifica livelli*…): da
lì dipendono i pulsanti di contesto, e la finestra è in un solo stato alla volta (entrando in uno si esce dall'altro). Sotto la
mappa, centrate, le istruzioni del comando in corso; a destra le coordinate del puntatore. Nell'elenco
dei livelli i riquadri dei livelli con un ruolo attivo (muri, marciapiedi, edifici 3D) sono più chiari di quelli di sfondo. Sulla mappa: **+ Aggiungi** in alto al centro; in basso a sinistra i pulsanti per mostrare o nascondere **Gruppi**, **Etichette**, **Sezioni** e **Foto ins.** e **Filtra elementi** (con sopra la scala); in basso a destra **3D**, **Adatta vista**, la rotazione
e gli strumenti penna e testo.

1. **Avvio** – al centro della mappa due pulsanti: **Crea nuovo progetto** e **Apri progetto** (un `.ciclo`, oppure un
   pacchetto `.ciclozip`, che si estrae da solo in una cartella con il suo nome accanto al pacchetto e si apre). Sotto,
   **Progetti recenti**: gli ultimi 5 progetti `.ciclo` aperti (più quelli fissati con la **puntina**, che restano in alto;
   un secondo clic la toglie). Un file spostato o cancellato viene tolto dall'elenco.
   **Crea nuovo progetto** porta alla pagina *Nuovo progetto* (con *Indietro* per tornare): **Importa mappa di base**
   (gli stessi formati di *Apri dati…*, anche trascinandoli sulla finestra) e **Scarica la mappa del tuo comune** (apre la
   pagina del wiki *Dati-cartografici-regionali* con i siti delle Regioni e i loro formati); sotto, **Mappe aperte di
   recente**: le ultime 5 mappe di base aperte (non i progetti). Ctrl+O apre un progetto, Ctrl+S salva. Sotto il riquadro,
   **CicloCAD è open source** con *Offrimi un caffè*. Aprendo una mappa il primo passo sono i livelli; aprendo un
   progetto salvato i livelli sono già impostati e il loro riquadro resta chiuso (*Modifica* lo riapre).
2. **Livelli** – per ogni livello, sotto al nome, scegli il ruolo (*Muri abitazioni*, *Marciapiedi*,
   *Sfondo*, *Edifici 3D*, *Muretti e recinzioni* o *Nascosto*; il programma lo propone dal nome) e la casella **Visibile**
   per vederlo o no sulla mappa (un livello non visibile conserva il suo ruolo: i muri continuano a
   servire per l'aggancio). Premi **Conferma i livelli**: il riquadro si chiude in una riga di
   riepilogo (con *Modifica* per riaprirlo) e in alto sulla mappa compare **+ Aggiungi**.
   Ruoli e visibilità si salvano nel progetto.
   *Muretti e recinzioni* (proposto per i livelli DBGT MN_MAU e MU_SOS, e per i nomi con «recinz», «muret»,
   «sostegn»): nel 3D diventano muri alti quanto dice l'attributo dell'altezza, altrimenti 1,5 m; quelli disegnati come
   linee diventano muri spessi 25 cm. Sulla mappa si vedono come lo sfondo; la *Manovra mezzo* li considera ostacoli.
   Nei progetti già salvati il ruolo resta quello di prima: per averli in 3D si cambia con *Modifica*.

   **Nascondi oggetti** (sotto il riepilogo dei livelli): per togliere dalla scena singoli oggetti del GeoPackage, per
   esempio alcuni alberi del livello alberi o un edificio da demolire. Premuto il pulsante, il puntatore evidenzia l'oggetto
   sotto di sé (prima i punti, come gli alberi, poi il poligono più piccolo, poi le linee); un **clic lo nasconde**. Gli
   oggetti nascosti restano visibili in rosso (una crocetta per gli alberi, il contorno tratteggiato per i poligoni) finché
   il pulsante è premuto: un clic su uno di loro lo **rimette**. Un edificio presente sia nei muri sia negli edifici 3D si
   nasconde in tutti e due i livelli. *Fine* (o Esc) chiude; il pulsante mostra quanti oggetti sono nascosti e **Mostra
   tutti** li rimette tutti. Gli oggetti nascosti spariscono dalla mappa, dagli agganci, dalle sezioni, dalla vista 3D,
   dall'esportazione 3D, dai fotoinserimenti, dalla VR e dal DXF; si salvano nel progetto (per posizione, quindi valgono
   anche riaprendo lo stesso GeoPackage) e si annullano con Ctrl+Z.
3. **Aggiungi** – il pulsante in alto sulla mappa (o **+ Nuovo** nel riquadro *Elementi*, verde
   con il riquadro incorniciato finché non c'è ancora nessun elemento) apre al centro della mappa il riquadro con tutto ciò
   che si può aggiungere, in gruppi (in ordine alfabetico per colonna): **Stradale** (carreggiata, corsia, intersezione, sosta bus, rotatoria),
   **Mobilità debole** (pista ciclabile, ciclopedonale, corsia ciclabile, marciapiede), **Sosta** (parcheggio filare, a pettine,
   a lisca), **Verde** (aiuola, albero, filare di
   alberi), **Segnaletica** (striscia gialla, stop, frecce, strisce pedonali), **Ingombri** (passo carraio a senso unico o a
   doppio senso, manovra mezzo) e **Altro** (fotoinserimento, sezione). ✕ lo chiude; dopo «Salva» si chiude da solo.
   Scelto un elemento della strada o del verde, chiede come crearlo: **Disegna tracciato**,
   **Disegna poligono** o **Seleziona poligoni esistenti** (in cima al riquadro il pulsante **Aggiungi di nuovo:** con tipo
   e modalità, per esempio «Aggiungi di nuovo: Corsia · Tracciato › Un bordo», ripete l'ultimo elemento creato: stesso
   tipo, stessa modalità e sotto-modalità, e il disegno parte subito):
   - **Disegna poligono**: il contorno chiuso dell'elemento (un'aiuola, un'isola, una piazzola): clic su ogni vertice,
     doppio clic o Invio per chiuderlo. **Appena chiuso il poligono si salva** e resta selezionato. Di un poligono
     si misurano superficie e perimetro.
   - **Seleziona poligoni esistenti**: clic sui poligoni della mappa (aree libere, non gli edifici) o sugli elementi già
     disegnati da usare; un altro clic li toglie (non servono Ctrl o il doppio clic). Le parti che si toccano diventano un
     solo elemento. Dal primo poligono scelto si accende in alto, verde, **Conferma (n) poligoni selezionati**: premuto, ogni
     gruppo di parti diventa un elemento poligono del tipo scelto, come con *Crea elemento* dalla mappa. Se la scelta non va
     bene (per esempio le parti racchiudono un vuoto) il pulsante resta verde e al clic un avviso spiega il motivo. Esc o ✕ annullano.
   - **Disegna tracciato**: l'elemento si sviluppa lungo una linea. Compaiono tre pulsanti; un clic su uno di loro
     vale subito e il disegno parte:
     - **Disegno continuo**: con qualsiasi tracciato (bordo sinistro, bordo destro o interasse), appena metti il **secondo
       punto** l'elemento è già disegnato per intero, con l'interasse e le vertebre, e si prosegue dall'ultima vertebra. I suoi
       tre nodi (interasse, bordo sinistro, bordo destro) restano sempre attivi, cerchiati in arancione: quello da cui stai
       proseguendo è pieno. Ogni clic sulla mappa aggiunge un punto di quella linea; un clic su un altro dei tre nodi cambia
       la linea da cui prosegui (per esempio parti dal bordo destro e continui dal sinistro). Doppio clic (anche sul punto
       centrale dell'ultima vertebra), Invio o Esc per finire. Lo stato della finestra
       è *disegno tracciato* (senza pulsanti di contesto in alto); in *Modifica la linea* è *modifica linea*.
     - **Bordo sinistro** / **Bordo destro**: disegni uno dei due bordi dell'elemento (es. un marciapiede lungo i muri,
       una ciclabile lungo un marciapiede). Sinistro e destro sono nel verso in cui disegni: col bordo sinistro l'elemento
       sta alla destra della linea, col bordo destro alla sinistra. **Finito il disegno l'elemento diventa sempre un
       tracciato su interasse**: la linea passa a metà dell'elemento e il bordo disegnato resta il **bordo di
       riferimento**. Ogni vertebra è agganciata col nodo che sta sul bordo disegnato (rosso): se quel punto è sul
       contorno di un altro elemento lo segue, altrimenti resta fermo dov'è. Così cambiando la larghezza il bordo
       disegnato non si sposta. Il bordo di riferimento fa anche da «lato marciapiede» per gli stalli dei parcheggi, la
       sosta bus, la striscia delle corsie ciclabili e il cordolo. Anche *Aggiungi a sinistra / a destra* crea un tracciato su interasse, agganciato al
       contorno dell'elemento di partenza. Aprendo un progetto fatto prima, i suoi tracciati a un
       bordo diventano da soli tracciati su interasse (possono spostarsi di qualche centimetro; i vecchi cambi di lato
       si perdono).
     - **Due bordi** (`| ▢ |`): l'elemento sta tra due linee che disegni tu: prima la **linea di demarcazione a destra**, poi
       quella **a sinistra** (ciascuna con clic per ogni punto, doppio clic o Invio per finire; possono agganciarsi agli
       elementi già disegnati, con *Aggancia* e *Segui il contorno*, oppure essere libere). Finita la seconda linea
       l'elemento si salva. Le due linee possono avere lunghezze e versi diversi; se una è agganciata a un elemento, il
       nuovo elemento lo segue quando cambia. Le due linee si modificano **insieme**: doppio clic sull'elemento
       (o *Modifica le linee* nel suo riquadro) mostra i punti di tutte e due; si lavora sulla linea di cui tocchi un punto
       (quella attiva è continua, l'altra tratteggiata); un clic fuori dalle linee (o Invio, o ✕) chiude la modifica di entrambe. Esc durante il disegno annulla tutte e due.
     - **Interasse** (`▢|▢`): l'elemento sta metà per parte (es. carreggiata).
       In *Modifica la linea* ogni punto dell'interasse ha una **vertebra**: il punto stesso e **due nodi sui bordi**
       (rombi), uno per lato, collegati da un tratteggio. Si modella il tracciato trascinando i tre nodi:
       - il punto dell'interasse o un nodo di bordo, col tasto sinistro: la vertebra si sposta tutta e la sua **larghezza
         resta fissa**;
       - un nodo di bordo con **Ctrl** premuto (⌘ sul Mac): cambia la larghezza in quel punto; quel bordo si sposta, l'altro
         resta fermo e l'interasse va a metà (tra un punto e l'altro la larghezza varia gradualmente).
       Ogni vertebra ha **un solo nodo di aggancio**: all'inizio è il punto dell'interasse. Se un nodo di bordo, trascinato,
       si aggancia al contorno di un elemento o a una linea della mappa (muro, marciapiede esistente…), diventa lui il nodo di aggancio (il nodo agganciato è rosso dentro, gli altri
       bianchi): quando quell'elemento cambia, il
       bordo lo segue e la vertebra si sposta con la sua larghezza; se è agganciato alla mappa resta lì anche cambiando la
       larghezza. Le larghezze restano attaccate ai loro punti;
       *Larghezza* nella scheda *Disegna* allarga o restringe tutti i punti insieme. Il tasto destro sposta la mappa.
       Tra una vertebra e l'altra i bordi sono dritti e passano esattamente per i nodi.
       **Segui il bordo (calamita)**: quando due vertebre consecutive hanno i nodi dello stesso lato agganciati allo
       stesso bordo di un altro elemento, tra loro il bordo **segue quello dell'altro elemento** (spigoli e curve compresi)
       e lo segue anche se l'altro cambia forma o larghezza. A metà di quel tratto c'è l'icona della **calamita barrata**:
       un clic e il tratto si sgancia (diventa dritto tra le due vertebre, che restano agganciate); sul tratto sganciato
       compare la **calamita**, che lo fa seguire di nuovo. Vale anche per le **linee dello sfondo** (muri, marciapiedi,
       recinzioni e gli altri livelli della mappa): se i due nodi dello stesso lato sono fermi sulla stessa linea della
       mappa, tra loro il bordo ne segue il percorso (spigoli compresi), con la stessa calamita per sganciarlo. Le icone
       si vedono in *Modifica linea* e in *Disegno tracciato*. *Aggiungi a sinistra / a destra* crea un elemento con due sole vertebre, ai capi, che segue tutto il
       bordo dell'elemento di partenza.
       **Doppio clic**: sull'interasse aggiunge lì un punto, cioè una nuova vertebra. Dentro l'elemento, tra due vertebre
       ma non sulla linea né sui nodi, rende quel tratto una **curva dolce** che parte nella direzione del tratto prima e
       arriva in quella del tratto dopo: la giunzione non ha più spigoli, i tratti prima e dopo restano dritti. Un altro
       doppio clic dentro lo stesso tratto lo rifà dritto.

     **Trasforma in**: nel riquadro dell'elemento (scheda *Disegna*) un tracciato si trasforma da una modalità all'altra:
     da un bordo a due bordi e viceversa, da interasse a un bordo o a due bordi, e da un bordo o da due bordi a
     **Interasse** (la nuova linea passa a metà dell'elemento, che resta dov'è; se la larghezza non è costante ogni punto
     della linea, cioè ogni vertebra, prende la larghezza che l'elemento aveva lì; gli elementi agganciati ai lati restano
     agganciati). Con quattro pulsanti la riga va su due righe. L'elemento resta dov'è: passando a
     due bordi il bordo esterno diventa la seconda linea, da modificare a parte; passando a un bordo la larghezza
     diventa costante (la distanza media di prima), e il lato è quello in cui stava l'elemento. Il bordo interno
     resta quello di prima, così gli elementi agganciati non si spostano. Si annulla con Ctrl+Z.
     Da due bordi i pulsanti sono due: **1 bordo dx** tiene la linea di destra, **1 bordo sx** quella di sinistra
     (destra e sinistra nel verso della linea); l'altra linea si toglie.
     Nella stessa riga c'è **Poligono** (vedi più avanti). Le scritte dei pulsanti vanno a capo quando non ci stanno.
     I riempimenti fatti con le versioni precedenti si aprono e funzionano come prima, e si trasformano anche loro.

   Il poligono si comincia a disegnare subito; per il tracciato il disegno parte con il clic su Un bordo,
   Due bordi o Interasse. Il titolo del riquadro mostra il percorso delle scelte, per esempio
   «Aggiungi › Pista ciclabile › Tracciato › Un bordo»: clic su una voce per tornare a quella scelta. Se annulli il
   disegno (Esc) torni alla scelta della modalità, con lo stesso tipo. Mentre disegni compaiono
   *Aggancia* e *Segui il contorno*. Durante il disegno: clic per ogni punto,
   doppio clic o Invio per finire, Backspace per togliere l'ultimo, Esc per annullare.
   Finito il disegno premi **Salva** (o doppio clic, o Invio): l'elemento si salva subito, con la larghezza
   predefinita del tipo e dal lato proposto, e si apre *Elemento selezionato*, dove cambi larghezza, lato
   (*Inverti lato*), linea e tutto il resto. L'elemento a due bordi si salva appena finita la seconda
   linea. In tutte le modalità:
   - *Aggancia*: il punto si attacca a vertici e lati dei muri, dei marciapiedi esistenti, delle recinzioni e degli
     altri livelli dello sfondo, e degli **elementi già disegnati** (quadrato = vertice, X = lato).
   - *Segui il contorno*: con due clic sullo stesso edificio o elemento, la linea ne segue il profilo
     (rientranze, sporgenze, spigoli) invece di andare dritta tra i due punti. Per un elemento tutto attorno a un edificio: clic sui vertici e
     di nuovo sul primo.
   - I punti cliccati sul contorno di un elemento restano **agganciati**: se poi quell'elemento si
     allarga, si restringe o si spezza, la linea (o il lato del poligono) lo segue.

   Elementi disponibili (nell'elenco sono in ordine alfabetico):
   - *Aiuola / verde*, *Carreggiata*, *Corsia*, *Marciapiede*;
   - Accanto a *Larghezza* c'è la **larghezza minima suggerita** (es. «minima 2,50 m»): un clic e l'elemento prende
     quella larghezza. Valori: pista ciclabile bidirezionale 2,50, monodirezionale 1,50, corsia ciclabile 1,50,
     ciclopedonale 2,50, marciapiede 1,50, corsia 2,75, carreggiata 5,50, parcheggio filare 2,00, a pettine 5,00, a lisca
     4,80, sosta bus 3,00 m;
   - *Pista ciclabile bidirezionale* (predefinita 2,50 m, la larghezza minima per i due sensi) e *Pista ciclabile
     monodirezionale* (predefinita 1,50 m): in sede propria, in resina rossa, rialzabili nel 3D. Sulla mappa piccole
     frecce gialle indicano il verso di marcia: nella bidirezionale una per corsia, in versi opposti (si tiene la destra),
     con la striscia di mezzeria sempre presente (non si toglie dalle *Opzioni*); nella monodirezionale una al centro,
     dall'inizio alla fine della linea (per invertirla: *Inverti inizio e fine*);
   - *Corsia ciclabile* (predefinita 1,50 m): ciclabile ricavata sulla carreggiata, a quota strada,
     in rosso con striscia bianca continua verso il traffico e simboli della bici;
   - *Striscia gialla* (predefinita 0,50 m): fascia gialla di separazione, per esempio tra corsia
     ciclabile e carreggiata o tra due corsie;
   - *Ciclopedonale* (predefinita 3,00 m): percorso per bici e pedoni, **misto** oppure **separato** (striscia
     continua a metà: da una parte le bici, dall'altra i pedoni), da scegliere nella scheda *Opzioni*;
   - **Parcheggi**, tre tipi: *Parcheggio filare* (stalli lungo la strada, uno dietro l'altro; profondo 2,00 m, stalli
     lunghi 5 m), *Parcheggio a pettine* (stalli perpendicolari alla strada; profondo 5,00 m, stalli larghi 2,50 m) e
     *Parcheggio a lisca* (stalli inclinati, 45° se non lo cambi; profondo 5,30 m, stalli larghi 2,50 m misurati di
     traverso all'auto). Nel pettine e nella lisca ogni stallo ha la sua linea d'inizio e di fine e c'è la linea di fondo verso
     il marciapiede; nella lisca le linee sono inclinate nel verso della linea del parcheggio (*Inverti inizio e fine* le
     gira). Sulla mappa l'etichetta porta il numero dei posti (es. «P42»), nel 3D le auto in sosta stanno di muso verso il
     marciapiede; nel DXF i layer `CD_PARCHEGGIO`, `CD_PARCHEGGIO_PETTINE`, `CD_PARCHEGGIO_LISCA`. Sulla mappa sono blu solo gli **stalli interi**: lo spezzone finale, troppo corto per un posto auto,
     resta trasparente (si vede solo il contorno);
   - *Sosta bus* (predefinita 3,00 m): fermata dell'autobus ricavata sulla carreggiata, con la segnaletica gialla: striscia
     continua verso la carreggiata e sulle due testate, **zig-zag** lungo il lato verso la carreggiata (fascia di 1 m, un dente
     ogni metro) e la scritta **BUS** a metà, letta da chi arriva dall'inizio della linea (*Inverti inizio e fine* la gira).
     Disegnata dal bordo di una carreggiata va all'interno, come i parcheggi. In sezione c'è un autobus visto di fronte
     (2,55 × 3,20 m), nella vista 3D con *Persone e veicoli* un autobus fermo a metà della sosta; nel DXF il layer
     `CD_SOSTA_BUS` e la segnaletica gialla su `CD_SEGNALETICA_GIALLA`. Le manovre dei mezzi possono attraversarla.

   - *Albero*: scelto il tipo, **un clic sulla mappa per ogni albero** (Esc per finire). Nel riquadro dell'albero:
     **diametro della chioma** (6 m se non lo cambi) e, in *Opzioni*, l'**altezza** (8 m). Sulla mappa la chioma è un
     cerchio verde; selezionato, si sposta trascinando il centro e si allarga trascinando il cerchio;
   - *Arbusto* (in *Verde*): una pianta bassa, **alta al massimo 1,2 m**. Si mette come l'albero, con un clic per ogni
     arbusto; **diametro** 1,5 m e, in *Opzioni*, l'**altezza** (1 m, da 0,2 a 1,2). Sulla mappa è un cespuglio verde chiaro
     a lobi; in 3D una chioma bassa appoggiata a terra, senza tronco; nel DXF sta nel livello CD_ARBUSTI. A differenza
     degli alberi, la *Manovra mezzo* lo considera un ostacolo;
   - *Filare di alberi*: scelto il tipo, si disegna subito la **linea del filare** (una serie di segmenti, come un tracciato
     all'interasse: clic per ogni punto, doppio clic o Invio per finire). Gli alberi stanno lungo la linea a distanze uguali,
     estremi compresi; in *Opzioni* la **distanza tra gli alberi** (8 m) e l'**altezza**; il diametro della chioma è la
     «larghezza». La linea si modifica come quella di ogni tracciato (*Modifica la linea*);
   - *Rotatoria*: scelto il tipo, **clic sul centro**, poi si muove il puntatore (si vede il raggio) e **clic sul raggio
     esterno** (Invio conferma il raggio sotto il puntatore). Selezionata: il **raggio esterno** nella scheda *Disegna* (o
     trascinando il cerchio esterno sulla mappa), il **raggio interno** dell'isola centrale in *Opzioni* (o trascinando il
     cerchio dell'isola), e trascinando il centro la si sposta. L'isola è rialzata con il cordolo e l'erba, l'anello ha la
     striscia bianca sul bordo esterno; superficie = anello, estensione = circonferenza esterna.

   - *Intersezione* (gruppo *Stradale*): l'area di carreggiata che **unisce più corsie** in un incrocio. Disegnate prima le
     corsie (o carreggiate, piste…) che arrivano all'incrocio, scelto il tipo si fa **clic sulla testata di ogni corsia da
     unire**, cioè sul bordo dove finisce. Si scelgono **solo le testate**, mai i lati lunghi: per una corsia a tracciato
     sono i suoi due capi, per un poligono i lati corti (lunghi al più circa quanto è larga la striscia). Portando il
     puntatore su una testata **si illumina** (alone giallo) prima del clic; quella scelta resta arancione e un altro clic
     la toglie. Se più testate sono vicine vale quella più vicina al puntatore.
     Mentre si scelgono si vede l'area in anteprima: le testate, prese in giro attorno all'incrocio, sono collegate da
     **raccordi curvi tangenti ai bordi delle corsie** (tratteggio verde). **Invio**, doppio clic o **Crea intersezione** la
     creano (servono almeno due testate). L'intersezione **segue le corsie**: se una si allunga, si accorcia o si sposta,
     l'area si ricalcola; con *Inverti inizio e fine* di una corsia collegata l'intersezione resta agganciata alla stessa
     testata, e tagliando la corsia (cutter) la testata passa al pezzo su cui sta. Selezionata, **Cambia le testate** riapre la scelta. È asfalto come la carreggiata (sulla mappa,
     nel 3D, nei fotoinserimenti), sta sotto agli altri elementi e nel DXF va sul layer `CD_INTERSEZIONE`; se una corsia
     collegata viene eliminata l'intersezione lo segnala.
   Alberi e filari non sono fasce della strada: non compaiono nelle sezioni e non contano per scegliere il lato quando
   si disegna. Nel 3D, nei fotoinserimenti e nella vista VR sono alberi con la chioma e l'altezza scelte, alla quota della
   superficie su cui stanno; nel DXF un cerchio (la chioma) e una crocetta (il tronco) per albero sul layer `CD_ALBERI`.
   La rotatoria va sul layer `CD_ROTATORIA` (con il cerchio dell'isola).

   La *Corsia doppia* non c'è più: per due corsie usa una *Carreggiata* con una striscia di mezzeria. I progetti che
   la usavano si aprono con una carreggiata al suo posto (stessa forma, mezzeria tratteggiata).

   I progetti fatti con le versioni precedenti (con i bordi strada) si aprono e si modificano come
   prima: i loro bordi restano sulla mappa e si possono usare come contorni da cui riempire.

## Modificare un elemento

Clicca l'elemento sulla mappa o nell'elenco a sinistra. Si apre il riquadro dell'elemento: il titolo dice come è
disegnato (*Poligono*, oppure *Tracciato › Bordo*, *› Interasse*, *› Riempimento*); sotto al nome c'è la tendina del
**tipo** (con il colore di ogni tipo), poi quattro schede: **Disegna** (larghezza, linea, elementi affiancati, elimina), **Opzioni** (le
caratteristiche proprie del tipo: strisce di mezzeria per carreggiate e corsie, linee degli stalli per i
parcheggi, altezza per marciapiedi e aiuole), **Variatori (n)** (i variatori di sezione, con il loro
numero) e **Info** (estensione, superficie e larghezze).

- **Tipo**: la tendina subito sotto al nome cambia il tipo dell'elemento (es. da marciapiede a pista
  ciclabile): forma e larghezza restano, cambiano colore, layer DXF, materiali 3D e segnaletica. Se il
  nome era quello automatico («Marciapiede 2») diventa quello del nuovo tipo.
- **Opzioni → Strisce di mezzeria** (carreggiata, corsia, pista e corsia ciclabile): numero di
  strisce e tipo (*tratteggiate*, *continue*, *doppie continue*). Le strisce dividono l'elemento in
  parti uguali (es. 3 strisce su 12 m = 4 corsie da 3 m) e seguono le variazioni di larghezza.
  *Automatico* torna alla regola predefinita (una mezzeria sulla carreggiata da 5,5 m in su, sulla
  pista ciclabile bidirezionale da 2,5 m). Compaiono sulla mappa, nel 3D, nel
  fotoinserimento e nel DXF (layer `CD_SEGNALETICA`).
- Sulla mappa l'etichetta di un parcheggio porta anche il numero dei **posti auto**, per esempio «Parcheggio 3 (P17)».
- **Opzioni → Parcheggio** (filare, pettine e lisca; per il pettine e la lisca al posto della lunghezza c'è la **larghezza
  degli stalli**, e per la lisca anche l'**angolo degli stalli**, da 20° a 90°): la casella *Linee degli stalli di sosta* (attiva in modo predefinito) mostra o
  nasconde le linee degli stalli e le due linee continue lungo i lati lunghi; **Colore** sceglie il colore delle linee:
  **Blu** (sosta a pagamento, predefinito, anche per i progetti fatti prima), **Bianco** (sosta libera) o **Giallo** (sosta riservata); *Lunghezza degli stalli* (5,00 m
  in modo predefinito) cambia la distanza tra le linee. Valgono sulla mappa, nel 3D, nel fotoinserimento
  e nel DXF (layer `CD_SEGNALETICA`) e si salvano nel progetto.
- **Opzioni → Senso unico** (carreggiata e corsia tracciate): la strada si percorre dall'inizio alla fine della linea.
  Le **corsie sono a senso unico di norma** (anche quelle dei progetti fatti prima); la casella lo toglie. Sulla mappa,
  al centro dell'elemento, compare una freccia piena nel verso di marcia ogni 15 m circa (almeno una); nella vista 3D tutti i veicoli vanno in quel verso e la segnaletica
  si orienta da sola. Per cambiare verso: *Inverti inizio e fine*. Senza senso unico vale il doppio senso con la guida a
  destra (le corsie a destra della linea vanno avanti, quelle a sinistra indietro).
- **Opzioni → Mista / Separata** (ciclopedonale): percorso misto, oppure separato da una striscia bianca
  continua a metà (sulla mappa, nel 3D, nel fotoinserimento e nel DXF).
- **Opzioni → Tieni gli alberi dei livelli di base** (aiuola; attiva se non la cambi): gli alberi del GeoPackage che cadono
  dentro l'aiuola restano, sulla mappa, nel 3D (alla quota dell'aiuola), nei fotoinserimenti e nella VR. Spenta, l'aiuola li
  toglie come fanno gli altri elementi del progetto (che sostituiscono ciò che c'è sotto).
- **Opzioni → Altezza** (marciapiede, aiuola e ciclopedonale): quota del piano sopra la strada, 0,15 m se non indicata.
  Vale nel modello 3D, nel fotoinserimento e nel disegno delle sezioni.
- **Larghezza**: pulsanti −0,5 / −0,1 / +0,1 / +0,5, il campo numerico, oppure i tasti + e −.
- **Variatori di sezione** (elementi tracciati: carreggiata, ciclabile, corsia, marciapiede…): per far
  cambiare la larghezza in un tratto. *Aggiungi variatore di sezione*, poi clic sull'elemento dove inizia
  il cambio e dove finisce: tra i due punti la larghezza varia gradualmente e oltre la fine resta quella
  nuova. Nell'elenco ogni variatore mostra la larghezza prima e dopo (es. «V1 6,00 → 7,00 m»): **+** e **−**
  allargano o restringono il tratto in uscita di 10 cm alla volta (non sotto 10 cm), il cestino lo
  elimina. Negli elementi con le strisce (carreggiata, corsie…) sotto c'è **Linee di mezzeria da qui** con **−** e
  **+**: da quel variatore in avanti ci sono una linea in più o in meno. Nel tratto del variatore le linee che restano si
  spostano per gradi; quelle in più cominciano alla fine del tratto, quelle in meno finiscono al suo inizio.
  Per spostare l'inizio o la fine, trascina sulla mappa i pallini sul variatore (bianco = inizio,
  arancione = fine). Più variatori si sommano: per esempio un allargamento a metà via e poi un restringimento più
  avanti. Sulla mappa il tratto di passaggio è evidenziato in arancione. La fine può stare anche prima
  dell'inizio: in quel caso il cambio vale verso l'inizio della linea.
- **Spezzare il bordo esterno**: doppio clic sul bordo esterno (linea blu) in un punto. Compare un
  quadratino: trascinalo per cambiare la larghezza in quel punto (la larghezza varia linearmente tra
  i punti). Ctrl+clic su un quadratino per toglierlo.
- **Ignora irregolarità (m)**: i gradini delle facciate più piccoli di questo valore
  non vengono riportati sul bordo esterno, che resta regolare (predefinito 0: il bordo segue esattamente la
  linea; si alza a mano, per esempio a 1,00 m lungo facciate molto frastagliate). Il lato verso il muro segue sempre la facciata reale.
- **Modifica la linea**: mostra i punti chiave della linea (quelli cliccati durante il disegno;
  i vertici aggiunti da *Segui il contorno* lungo i muri non sono punti chiave e si ricalcolano). Nel riquadro, in alto,
  le caselle *Aggancia* e *Segui il contorno*; sotto la spiegazione dei comandi e, in fondo, il numero dei punti chiave
  e la lunghezza:
  - **trascina** un punto per spostarlo (si aggancia a muri ed elementi);
  - **clic** su un punto e **Canc** per toglierlo;
  - **doppio clic** sulla linea per inserire un nuovo punto in quel tratto;
  - **Frecce ai capi**: in *Modifica linea* ai due capi della linea c'è una freccia bianca in un pallino verde
    («Clicca per proseguire» passandoci sopra; al posto delle etichette «inizio» e «fine», che qui non ci sono). Un clic
    sulla freccia nasconde tutti gli altri nodi e lascia solo i tre della vertebra di quel capo (interasse, bordo
    sinistro, bordo destro), cerchiati in arancione, con la scritta «Clicca uno di questi 3 nodi per proseguire.» e il
    puntatore a mano: un clic su uno di loro e si prosegue da lì; un clic altrove torna alla modifica della linea. Per
    una linea non a interasse si prosegue subito da quel capo.
  - dopo il clic sul nodo da cui proseguire, ogni clic sulla mappa aggiunge un punto: partendo dall'interasse si
    disegna l'interasse; partendo da un nodo di bordo si disegna quel bordo (l'interasse si mette a metà larghezza e
    ogni nuova vertebra è agganciata col nodo di quel bordo, all'elemento sotto o fermo sulla mappa). Doppio clic
    (sull'ultimo punto) o Esc smettono di aggiungere;
  - un **clic fuori** dalla linea e dall'elemento (senza trascinare), Invio o ✕ chiudono la modifica e si torna
    all'elemento (non c'è più il pulsante *Salva*: le modifiche valgono subito). I punti verdi sono agganciati a un altro elemento.
  Si usa dall'elemento selezionato e anche in «Aggiungi elemento», dopo aver disegnato la linea e prima
  di premere «Prosegui».
- **Aggiungi a sinistra / Aggiungi a destra** (in fondo al riquadro, per gli elementi tracciati):
  crea subito un nuovo elemento accanto a quello selezionato, lungo quanto lui, appoggiato al suo
  contorno da quel lato (dello stesso tipo, con la larghezza predefinita). Destra e sinistra sono
  riferite al verso della linea: con l'elemento selezionato la mappa mostra le frecce, «inizio» e
  «fine» e le scritte «sinistra» e «destra». Il nuovo elemento viene selezionato: cambiane tipo,
  larghezza, strisce o linea come per qualsiasi elemento. Resta agganciato: se l'elemento di partenza
  si allarga o cambia linea, lo segue. Se da quel lato c'era già un altro elemento, un avviso lo dice.
- **Tratto**: *Da/A* sulla linea di aggancio (solo per gli elementi riempiti tra due elementi e per
  i progetti precedenti).
- *Inverti lato* (solo per gli elementi disegnati dal bordo).
- **Inverti inizio e fine** (tutti gli elementi tracciati: bordo, interasse e riempimento): scambia l'inizio e la fine
  della linea. L'elemento resta dov'è; cambiano il verso (le etichette «inizio» e «fine», destra e sinistra per
  *Aggiungi a sinistra / a destra*) e quello del senso unico. Larghezze, variatori di sezione ed elementi agganciati
  seguono. Se la linea è stata disegnata per l'elemento si inverte la linea stessa; se è condivisa con altri elementi
  (o l'elemento è riempito tra due bordi), l'elemento la percorre al contrario.
- **Poligono** (in *Trasforma in*, in fondo alla scheda *Disegna*; elementi tracciati): l'elemento diventa un poligono con il contorno che ha in
  quel momento. Prima di convertire compare un avviso: **non si può tornare indietro**. Larghezza,
  variatori di sezione, strisce di mezzeria e lato non saranno più modificabili; restano tipo, nome e
  superficie, e con *Modifica la linea* si spostano i vertici del contorno. Gli elementi agganciati al suo
  contorno restano dove sono ma non lo seguono più; se un elemento è riempito tra questo e un altro, la
  conversione non è possibile finché non lo elimini.
- **Doppio clic su un elemento** già disegnato: lo seleziona ed entra subito in *Modifica la linea* (per un
  tracciato) o *Modifica poligono* (per un poligono).
- **Poligono**: il contorno è chiuso, quindi non ha inizio né fine (niente etichette «inizio»/«fine» né
  pulsanti *Prosegui*).
- **Punti curvi** (tracciati e poligoni): in modifica, **doppio clic su un punto** lo rende **curvo** (curva di Bézier): compaiono due
  maniglie da trascinare per cambiare la curva (sono simmetriche); i punti curvi sono tondi, gli spigoli
  quadrati. I lati del punto curvo non seguono più muri o elementi; gli altri lati restano come sono.
  Un altro doppio clic sul punto lo riporta spigolo. Le curve restano quando sposti gli altri punti, si salvano nel progetto e valgono
  per superficie, DXF, 3D e sezioni.
- **Crea elementi da aree ed elementi**: **doppio clic** su una parte vuota della mappa per sceglierla: un'area
  dove non c'è nessun elemento (il più piccolo poligono dei livelli visibili, esclusi gli edifici; altrimenti
  lo spazio libero tra edifici ed elementi disegnati). Poi **Ctrl+clic** o Maiusc+clic su altre **aree della mappa**
  (⌘+clic sul Mac); Maiusc/Ctrl+clic su un elemento disegnato invece lo sceglie per i *gruppi* per aggiungere altre parti, **anche lontane**; un altro
  Ctrl+clic la toglie. Le aree scelte sono in verde, gli elementi scelti in blu, i contorni uniti in verde
  scuro. In alto compare il pulsante verde **Crea elemento**: si sceglie solo il **tipo** dall'elenco. Le
  parti che si toccano (fessure fino a 5 cm comprese) si uniscono e **ogni gruppo diventa un elemento
  poligono** di quel tipo; gli elementi disegnati che facevano parte della scelta vengono sostituiti dai nuovi.
  Un gruppo che racchiude un vuoto non si può creare (il pulsante resta spento e la barra in basso dice
  perché). Un clic semplice o Esc annullano la scelta; Ctrl+Z annulla la creazione.
- **Taglia** (cutter): con un elemento selezionato compare in alto sulla mappa, accanto a *+ Aggiungi*, il pulsante con
  l'icona del cutter. Premuto (lo stato diventa *taglio elemento*), si fa clic su due punti, da una parte all'altra
  dell'elemento; si vede la linea di taglio rossa. Al secondo clic l'elemento è **diviso in due**: il pezzo dove comincia
  la sua linea tiene il nome, l'altro diventa un elemento nuovo dello stesso tipo, gruppo e opzioni, e resta selezionato (si può tagliare di nuovo
  subito). Un **tracciato resta un
  tracciato**: i due pezzi usano i due tratti della linea, con larghezze e variatori al loro posto. Gli elementi disegnati
  lungo il suo bordo (per esempio una pista lungo il marciapiede) passano al pezzo su cui stanno, o seguono tutti e due se
  li attraversano. Un **poligono** diventa due poligoni. Un riempimento diventa prima un poligono, poi si taglia. Se la
  linea non attraversa l'elemento, la barra in basso lo dice e si rifanno i due punti. Esc, o di nuovo il pulsante,
  annulla; Ctrl+Z annulla il taglio. Alberi, rotatorie e intersezioni non si tagliano.
- *Elimina elemento* (o tasto Canc): con l'elemento se ne va anche la sua linea. Un elemento usato
  per riempire tra due elementi non si elimina finché non elimini prima quello; le linee che lo
  seguivano restano dov'erano.

Per ogni elemento il programma calcola **estensione** (lunghezza della linea disegnata),
**superficie**, **larghezza minima, massima e media** (misurate tra il bordo interno reale e il
bordo esterno, ogni 10 cm circa). I totali per tipo si leggono nell'esportazione CSV.

## Segnaletica orizzontale

Nel riquadro **＋ Aggiungi**, gruppo *Segnaletica*:

- **Stop**: linea di arresto (50 cm) larga quanto la corsia e, prima, la scritta STOP (lettere alte 1,6 m);
- **Freccia dritto**, **Freccia a destra**, **Freccia dritto e a destra** (frecce lunghe 4,5 m).
- **Strisce pedonali**: strisce bianche da 50 cm ogni metro, parallele alla strada e profonde 2,5 m, per tutta la larghezza
  dell'elemento su cui clicchi (carreggiata, corsia o pista); nel riquadro *Segnaletica* si cambiano la **larghezza
  dell'attraversamento** (lunghezza delle strisce, da 1 a 10 m) e, per quello dritto, la lunghezza da bordo a bordo.
  Le strisce si disegnano **come un tracciato**: clic sui punti della linea dell'attraversamento, da un lato all'altro
  della strada (anche di sbieco o con una piega), doppio clic o Invio per finire, Backspace toglie l'ultimo punto; le
  strisce seguono la linea. Un solo clic e Invio fanno invece un attraversamento dritto per tutta la larghezza della strada.

Scelto il segnale, **clic sulla corsia** dove va dipinto: il programma lo mette al centro della corsia (secondo le strisce
di mezzeria) e nel **verso di marcia**: quello del senso unico, oppure, con il doppio senso, quello della corsia di destra.
Mentre muovi il puntatore se ne vede l'anteprima. Esc annulla.

Il segnale posato resta selezionato e a destra si apre il riquadro **Segnaletica**:
- la tendina cambia il tipo (lo stesso punto);
- per lo stop, la lunghezza della linea di arresto; per le strisce pedonali, la **larghezza dell'attraversamento**
  (lunghezza delle strisce) e, se è dritto, la lunghezza da bordo a bordo;
- **⟲ 15°**, **⇅ 180°**, **⟳ 15°** lo girano; **Allinea alla corsia** lo rimette al centro della corsia, nel verso di marcia;
- **trascinalo** sulla mappa per spostarlo; **Canc** (o *Elimina segnale*) lo toglie; un clic su un segnale lo seleziona.
- strisce pedonali: sulla mappa compare il loro tracciato con i punti; **trascina un punto** per spostarlo, **doppio clic**
  sulla linea per aggiungerne uno, **Ctrl+clic** su un punto per toglierlo (anche l'attraversamento dritto si modifica così).
- mentre un segnale è selezionato i pulsanti in alto sulla mappa (*Aggiungi elemento*, *Segnaletica*, *Gruppi*) non ci sono:
  si chiude il riquadro (✕ o Esc) per tornare.

La segnaletica si salva nel progetto, si annulla con Ctrl+Z e compare nella vista 3D, nell'esportazione 3D e DXF
(layer `CD_SEGNALETICA`, contorni chiusi), nel PDF e nei fotoinserimenti. Le misure sono quelle d'uso in città e sono
indicative.

## Ingombri: passi carrai e manovre dei mezzi

Nel riquadro **＋ Aggiungi**, gruppo *Ingombri*, ci sono **Passo carraio** (a senso unico o a doppio senso) e **Manovra mezzo**.

### Passo carraio

*＋ Aggiungi → Passo carraio* serve a capire dove una sosta impedirebbe di entrare o uscire da un
ingresso carrabile, per esempio in una strada stretta. Si sceglie **Su strada a senso unico** o **Su strada a doppio senso**.

Il passo carraio si disegna come una **T**:
- **senso unico**: clic sul **cancello** (dove il veicolo entra nella proprietà), poi sulla **corsia**, nel punto davanti
  al cancello. Il gambo della T va dal cancello alla corsia; sulla corsia compare un segmento con la **freccia** del verso
  di marcia;
- **doppio senso**: clic sul cancello, sulla **corsia vicina** e sulla **corsia dell'altro senso**: il gambo prosegue
  fino alla seconda corsia, che ha la sua freccia nel verso opposto.

Il verso proposto è quello del senso unico della strada sotto, altrimenti si tiene la destra; la direzione delle
corsie segue la strada (con una carreggiata disegnata come poligono, il suo lato). Backspace toglie l'ultimo clic, Esc annulla.

Poi si adatta tutto trascinando i **pallini**: il cancello (il gambo può essere storto, non serve che sia perpendicolare
alla corsia), l'**incrocio** con ogni corsia (sposta la corsia: la distanza tra le corsie è libera), la **coda** e la
**punta** della freccia (girano la corsia e ne cambiano la lunghezza). Trascinando una linea si sposta tutta la T.

Il programma calcola l'**area di manovra**: in **entrata** il veicolo arriva lungo la corsia dalla coda della freccia,
gira con il **raggio di sterzata minimo** e percorre il gambo fino a 5,5 m oltre il cancello; in **uscita** fa il
contrario e se ne va verso la punta della freccia. Con il doppio senso valgono le due corsie (dalla corsia lontana il
veicolo attraversa quella vicina). L'area è l'insieme delle sagome del veicolo lungo queste traiettorie (modello a
bicicletta: l'asse posteriore segue la traiettoria, la carrozzeria sporge davanti e dietro).
Misure usate: **Auto** 4,50 × 1,80 m, passo 2,70 m, raggio 3,3 m all'asse posteriore (circa 11 m di diametro di sterzata);
**Furgone** 5,50 × 2,00 m, passo 3,40 m, raggio 3,6 m. Sono valori tipici e indicativi.

Sulla mappa l'area è **arancione**; in **rosso** le parti dei **parcheggi** che il veicolo deve attraversare (lì la sosta
va tolta o spostata). Nel riquadro **Passo carraio**: veicolo di riferimento, **Entrata** e **Uscita** (si possono
considerare separatamente), **Senso unico / Doppio senso** (aggiunge o toglie la seconda corsia), **Inverti il senso di
marcia**, la superficie dell'area e l'elenco dei parcheggi toccati con i m². Canc elimina il passo. L'area si ricalcola
da sola quando cambi la T o i parcheggi. I passi carrai si salvano nel progetto, si annullano con Ctrl+Z, vanno nel PDF e
nel DXF (layer `CD_PASSI_CARRAI` per la T, `CD_MANOVRE` per l'area).

### Manovra mezzo

*＋ Aggiungi → Manovra mezzo* mostra lo spazio che occupa un mezzo lungo un percorso qualsiasi (una svolta in un incrocio,
l'ingresso in un cortile, un'inversione). Clic sui punti del percorso, doppio clic o Invio per finire, Backspace toglie
l'ultimo punto, Esc annulla. La linea è il percorso del **centro dell'asse anteriore** (dove il conducente porta il mezzo): i punti cliccati
fanno da guida e in ogni angolo il percorso diventa una **curva** con il raggio di sterzata minimo del mezzo (la spezzata
di guida resta tratteggiata quando la manovra è selezionata);
il mezzo parte allineato al primo tratto e le ruote posteriori lo inseguono, quindi in curva tagliano all'interno
(modello a bicicletta). L'**ingombro** (viola) è l'insieme delle sagome della carrozzeria lungo tutto il percorso; sono
disegnate anche la sagoma di partenza e quella di arrivo.

In **rosso** le parti che finiscono fuori dalla strada: marciapiedi, piste ciclabili, parcheggi, aiuole e gli **edifici**
(livelli con ruolo *Muri abitazioni*). Alberi e filari non contano: le chiome stanno sopra il mezzo. Un **cerchio rosso con il punto esclamativo** segna gli angoli dove i tratti vicini sono
troppo corti per la curva (raggio minimo 3,3 m per l'auto, 3,6 m per il furgone all'asse posteriore): lì serve allontanare
i punti o una manovra in più tempi. Nel riquadro **Manovra mezzo**: il mezzo (**Auto** o **Furgone**, le stesse misure del passo carraio),
**Inverti il verso del percorso**, lunghezza, superficie dell'ingombro e l'elenco di ciò che attraversa con i m².
Trascina i punti per modificare il percorso, doppio clic sulla linea per aggiungerne uno, Ctrl+clic su un punto per
toglierlo, trascina la linea per spostarla; Canc elimina la manovra. Si salva nel progetto, si annulla con Ctrl+Z e va nel
PDF e nel DXF (layer `CD_MANOVRE_TRACCIATI` per il percorso, `CD_MANOVRE` per l'ingombro).

## Gruppi

Il riquadro **Gruppi** (a sinistra, sopra *Elementi*) serve a raggruppare elementi, per esempio un tratto di
strada, e a tenerne **più versioni** nello stesso progetto, da accendere e spegnere.

- **Maiusc+clic** (o Ctrl+clic) sugli **elementi disegnati** per sceglierne uno o più (un altro Maiusc+clic lo
  toglie dalla scelta). In alto, al posto di *Aggiungi elemento* e *Crea elemento*, compaiono:
  - **Crea gruppo**: un nuovo gruppo con gli elementi scelti (il nome si può scrivere subito);
  - **Aggiungi a gruppo ▾**: l'elenco dei gruppi, ciascuno con il suo colore; gli elementi scelti vanno in quello.
  Un clic semplice o Esc annullano la scelta.
- Ogni scheda della colonna di sinistra (Gruppi, Foto ins., Sezioni, Elementi) ha un riquadro **Cerca…**
  a sinistra di *+ Nuovo*: filtra l'elenco per nome (per gli elementi anche per tipo).
- **+ Nuovo** crea un gruppo vuoto con un nome predefinito (*Gruppo 1*, *Gruppo 2*…); l'elemento selezionato, se
  c'è, ci entra subito, e il nome è subito pronto da scrivere. Per cambiarlo dopo c'è la **matita** (oppure doppio clic sul nome)
  (Invio conferma, Esc annulla).
- **Gruppi** (in basso a sinistra sulla mappa, con l'occhio aperto o chiuso): mostra o nasconde i
  bordi colorati degli elementi dei gruppi; con l'occhio chiuso la mappa appare come se i gruppi non ci fossero. Se è selezionato un singolo gruppo, il pulsante annulla anche la selezione.
- Ogni gruppo occupa due righe, separate da una linea sottile dal gruppo successivo: nella prima occhio, colore e nome;
  nella seconda **E** con il numero di elementi (es. *E3*), poi i comandi (matita, +, nuova versione, cestino).
- Accanto al numero di elementi, **P** con il numero dei **posti auto** dei parcheggi del gruppo (es. *P1* = 1 posto,
  *P10* = 10 posti). Per un parcheggio disegnato come tracciato sono gli stalli interi lungo la linea (lunghezza dello
  stallo, 5 m se non indicata); per uno disegnato come poligono, la superficie divisa per quella di uno stallo (2 m × la
  lunghezza). Se il gruppo non ha parcheggi la colonna resta vuota.
- Ogni gruppo riceve in automatico un **colore** diverso dagli altri (il pallino nella riga). Gli elementi del
  gruppo hanno sulla mappa il **bordo di quel colore**.
- **(+)** nella riga attiva la **modifica del gruppo**: clicca sulla mappa gli elementi da mettere nel gruppo (un
  altro clic su un elemento lo toglie); i bordi del gruppo diventano più spessi. In alto, al posto di *Aggiungi
  elemento*, c'è solo **Salva gruppo «nome»**: premilo (o Esc) per finire. Un elemento sta in un solo gruppo.
- I pulsanti in alto sulla mappa cambiano con la modalità: normale → *Aggiungi elemento*; modifica di un gruppo →
  *Salva gruppo*; elementi scelti con Maiusc/Ctrl+clic → *Crea gruppo* e *Aggiungi a gruppo*; aree della mappa
  scelte → *Crea elemento*.
- **Clic sul gruppo** (sul nome o sulla riga): la mappa lo **inquadra per intero** e mostra **solo i bordi dei suoi
  elementi**, più spessi; se era nascosto torna visibile. Diventa anche il gruppo corrente (riga evidenziata): i nuovi
  elementi disegnati entrano lì. Un secondo clic lo toglie e tornano i bordi di tutti i gruppi.
- **Occhio**: mostra o nasconde il gruppo. Gli elementi di un gruppo nascosto non si vedono sulla mappa, non
  compaiono nell'elenco degli elementi, non si selezionano, non contano nei totali e nelle sezioni e non
  vanno nelle esportazioni (DXF, CSV, 3D, fotoinserimento). Restano però nel progetto e si salvano: gli
  elementi agganciati a loro continuano a funzionare.
- **Nuova versione** (icona delle due pagine): copia tutti gli elementi del gruppo, con le loro linee, in un
  nuovo gruppo (*Nome – versione 2*, con un altro colore), che diventa visibile e corrente; l'originale viene
  nascosto. Nella copia gli agganci tra elementi dello stesso gruppo passano alle copie (es. la striscia gialla
  segue la nuova carreggiata); quelli verso elementi fuori dal gruppo restano. Per confrontare le versioni
  accendi l'occhio dell'una e spegni quello dell'altra.
- **Ordine dei gruppi**: trascina una riga in su o in giù (la maniglia ⠿ a destra del nome indica che si può spostare);
  una linea verde mostra dove andrà. L'ordine si salva nel progetto, vale anche per l'esportazione PDF e si annulla con Ctrl+Z.
- **Cestino**: elimina il gruppo; i suoi elementi restano, senza gruppo.
- Nel riquadro dell'elemento (scheda *Disegna*) la tendina **Gruppo** sposta l'elemento in un altro gruppo o lo
  toglie da tutti (*Nessuno*).
- Gruppi, nomi, colori e visibilità si salvano nel progetto e si possono annullare con Ctrl+Z.

## Sezioni stradali

Il riquadro **Sezioni** (a sinistra) raccoglie le sezioni del progetto.

- **+ Nuova**: clic sulla mappa sul punto **A**, da un lato della strada, poi sul punto **B**, dall'altro
  lato (i punti si agganciano a muri ed elementi). Il programma disegna la strada in sezione lungo la linea A–B.
- **Sulla mappa** la sezione è una linea nera; ai due capi una freccia indica il verso in cui la si guarda.
  Clic sulla linea per aprirla; con la sezione aperta i capi A e B si trascinano per spostarla.
- **Disegno in sezione** (in basso, sopra la mappa): gli elementi tagliati dalla linea come fasce colorate
  (marciapiedi e aiuole rialzati di 15 cm, quote in altezza esagerate per leggerle), gli edifici tagliati ai
  lati, il numero di ogni elemento e le quote: la larghezza di ciascun elemento, il **totale degli elementi** e,
  se la linea arriva agli edifici, la distanza **tra gli edifici**. A destra l'elenco con numero, nome, tipo
  e larghezza di ogni elemento e la larghezza complessiva.
- **Elementi uno dentro l'altro** (es. parcheggi disegnati dentro la carreggiata): nella sezione l'elemento
  interno sta sopra e divide quello che lo contiene (carreggiata – parcheggio – carreggiata), nell'elenco è
  indicato «dentro Carreggiata 1» e la larghezza complessiva non conta due volte la stessa striscia. Per le
  sovrapposizioni parziali vale l'elemento disegnato dopo, tranne la **carreggiata**, che sta sempre sotto a tutti gli altri
  elementi (sulla mappa, in sezione, nel 3D e nei fotoinserimenti) anche se l'hai disegnata per ultima. Anche sulla mappa gli elementi più piccoli stanno
  sopra a quelli più grandi e un clic seleziona quello più piccolo.
- **Inverti verso**: guarda la sezione dall'altro lato della linea (le frecce sulla mappa si girano e nel
  disegno destra e sinistra si scambiano).
- **Figure**: sopra ogni elemento il disegno mostra chi lo usa, visto di fronte e in scala: un **pedone** sul
  marciapiede, un **ciclista** sulla pista e sulla corsia ciclabile, un'**auto** larga 1,80 m e alta 1,60 m sulle corsie e nei parcheggi (vista **di fronte** se viene verso chi guarda la sezione, **da dietro**, con i fanali rossi, se si allontana: conta il verso di marcia, cioè il senso unico, o la destra con il doppio senso; *Inverti verso* della sezione le gira), e sulla carreggiata solo se la sezione non taglia corsie disegnate (le figure sono nella stessa scala della strada, in larghezza e in altezza: il ciclista in sella è alto 1,90 m, il pedone 1,70 m; se il riquadro è basso, il disegno si rimpicciolisce e mostra un tratto più lungo della linea), un **pedone e un ciclista** affiancati sul ciclopedonale. Sulle **aiuole** il verde dipende dalla larghezza:
  fino a 40 cm una tappezzante, fino a 1,40 m un arbusto, oltre un albero.
  Se l'elemento è diviso in corsie dalle strisce di mezzeria, c'è una figura per corsia (es. due ciclisti su una
  ciclabile bidirezionale).
- **Salva PNG**: salva la sezione come immagine su fondo bianco, con il nome, il disegno (figure e quote) e la
  legenda con numero, nome, tipo e larghezza di ogni elemento, il totale e la distanza tra gli edifici.
- Il riquadro della sezione si apre sopra i pulsanti in basso a destra (vista, penna, testo).
- Il nome si cambia nella casella in alto; il cestino elimina la sezione; ✕ (o Esc) la chiude.
- Le sezioni si salvano nel progetto.

## Esportazione

- **Esporta DXF…**: DXF ASCII R12 (apribile da AutoCAD, BricsCAD, DraftSight, LibreCAD, QGIS),
  unità **metri** (`$INSUNITS = 6`), coordinate nel sistema di riferimento del GeoPackage.
  Layer: `CD_INTERASSI` (le linee d'asse degli elementi disegnati dall'interasse), `CD_SEGNALETICA` (strisce di mezzeria), `CD_BORDI_STRADA` (progetti precedenti), `CD_MARCIAPIEDE`, `CD_PISTA_CICLABILE`, `CD_CARREGGIATA`, `CD_CORSIA`,
  `CD_PARCHEGGIO`, `CD_AIUOLA`, `CD_CORSIA_CICLABILE`, `CD_SEPARATORE_GIALLO`, `CD_SOSTA_BUS`, `CD_SEGNALETICA_GIALLA` (zig-zag e scritta BUS della sosta bus, stalli gialli), `CD_SEGNALETICA_BLU` (stalli blu), `CD_TESTI` (nome, lunghezza, superficie, larghezze) e, se richiesto,
  il contesto `CTX_MURI`, `CTX_MARCIAPIEDI`, `CTX_<livello>`. Ogni elemento è una polilinea chiusa.
- **Esporta 3D…**: vedi sotto. I fotoinserimenti si fanno dal riquadro *Fotoinserimenti* a sinistra.
- **Esporta PDF…**: si apre una finestra con l'elenco dei **gruppi** (tutti, nessuno o solo alcuni, con il numero
  di elementi; gli elementi che non stanno in nessun gruppo sono la voce *Senza gruppo*; senza gruppi c'è *Tutto il progetto*), le pagine da aggiungere e il formato (**A3** o **A4**, sempre
  orizzontale). Planimetrie e sezioni sono disegnate a vettori: si ingrandiscono senza perdere definizione.
  Per ogni gruppo scelto:
  - una pagina con la **planimetria del solo gruppo** (sopra la cartografia di sfondo, con la rotazione della vista),
    in una scala d'uso (1:200, 1:250, 1:500…), con scala grafica, nord e legenda dei tipi con le superfici;
  - una pagina per ogni **sezione** che attraversa il gruppo, disegnata con i soli elementi del gruppo;
  - una pagina per ogni **fotoinserimento** in cui il gruppo si vede davvero (non troppo lontano né nascosto dagli edifici);
    sulla foto ci sono gli elementi del gruppo insieme a quelli senza gruppo, la base comune del progetto (foto senza auto
    e deformazione comprese, se ci sono).
- **Esporta CSV…**: misure di tutti gli elementi, apribile in Excel.
- **Salva progetto…** (`.ciclo`): bordi, elementi e ruoli dei livelli; si riapre con *Apri progetto…*
  (il GeoPackage viene cercato nel percorso originale o nella cartella del progetto).

## Esportazione 3D (glTF / GLB)

*Esporta 3D…* crea un file `.glb` (glTF 2.0, texture incluse nel file) che si apre in Blender,
Twinmotion, Unreal, Unity, SketchUp, 3ds Max e nei visualizzatori web.

**Aspetto** (materiali realistici, attivi in modo predefinito)
- Texture generate dal programma e incorporate: asfalto, marciapiede in lastre di pietra, cordolo
  in granito, ciclabile in resina rossa, vernice della segnaletica, erba, coppi.
- **Facciate**: 24 varianti, assegnate a ogni edificio, che combinano dodici colori (ocra, rosa antico, rosso mattone,
  avorio, arancio, grigio caldo, giallo Napoli, verde salvia, cipria, sabbia, terra di Siena e il mattone a vista) con
  quattro stili dei piani (finestre con persiane aperte, a volte socchiuse; finestre ad arco con cornice in pietra;
  portefinestre con balconcino in ferro; persiane chiuse con lesene e timpano) e quattro del piano terra (vetrine con
  tende di colori diversi e portoni; bugnato con portone e finestra con inferriata; portico ad archi; serrande). La
  larghezza delle finestre cambia da una variante all'altra; il numero di piani e di campate si adatta a ogni muro.
  Cornice di gronda in cima e **tetto a falde** in coppi (sei tinte, da un edificio all'altro: coppi nuovi, aranciati,
  scuri, sbiaditi, invecchiati, rossi): tutte le falde hanno la stessa pendenza (circa il 32 %), anche su
  sagome irregolari e con cortili; colmi e compluvi seguono l'asse della sagoma e il colmo non sale oltre 3,5 m. Le stesse facciate si vedono nella vista 3D e nei fotoinserimenti.
- **Alberi** dai punti del livello alberi (DBGT: `ALBERO`, tra i livelli consigliati del ritaglio),
  con dimensioni e forme variabili; quelli che cadono sul progetto vengono tolti.
- **Simboli bici** dipinti ogni 25 m sulla pista (due, in versi opposti, se è bidirezionale).
- **Sole** (luce direzionale da sud-ovest) già impostato.
- Senza *Materiali realistici* la scena usa colori uniformi (file più leggero).

**Progetto**: corsia ciclabile in resina rossa con striscia bianca continua e simboli bici;
striscia gialla di separazione in vernice gialla;
marciapiedi e aiuole rialzati (predefinito 15 cm) con cordolo sul bordo esterno; pista
ciclabile a quota strada (o rialzata) con striscia continua verso la carreggiata e mezzeria
tratteggiata se larga almeno 2,5 m; carreggiata con mezzeria discontinua 4,5 / 7,5 m se larga almeno
5,5 m; corsie con le sole strisce scelte nella scheda *Opzioni* (come sulla mappa); parcheggi con linea continua su entrambi i lati e stalli in linea (lunghezza scelta per ogni parcheggio, 5 m se non indicata; si possono nascondere).

**Edifici**: estrusi con l'altezza reale se nei dati c'è una colonna di altezza (DBGT: livello
`UN_VOL`, colonna `UN_VOL_AV`, ruolo **Edifici 3D**), altrimenti con l'altezza scelta nella finestra.
I volumi larghi meno di 80 cm (schegge dei dati) vengono saltati.

**Contesto**: marciapiedi esistenti (ruolo *Marciapiedi*) rialzati fuori dal progetto, piano stradale
sotto tutta l'area.

**Materiali con nome** (es. «Facciata 3 (piani)», «Cordolo (granito)», «Ciclabile (resina rossa)»):
nel programma di rendering si possono sostituire con materiali fotorealistici. Ogni elemento del
progetto è un oggetto con il suo nome.

**Viste**: *Vista ciclista* (1,6 m sulla pista) e *Vista dall'alto*.

**Coordinate**: metri; asse Y = quota, X = Est, −Z = Nord. L'origine della scena è l'origine locale
del progetto: le coordinate reali e il sistema di riferimento sono scritti nel file (asset → extras).
Le quote sono relative al piano stradale (terreno piano); le coperture sono piane.

Esempio pronto: `samples/mantova_progetto_prova.ciclo` (si apre con *Apri progetto…*) e
`samples/mantova_progetto_prova.glb` (circa 30 MB, 530.000 triangoli): una via di 155 m del centro di
Mantova con due marciapiedi, pista ciclabile bidirezionale, parcheggio in linea e carreggiata, tra
4.854 volumi di edifici con le altezze del DBGT e 1.752 alberi.

## Fotoinserimento

Il fotoinserimento disegna il progetto in prospettiva su una foto reale della via.

**Riquadro Fotoinserimenti** (a sinistra, sotto *Elementi*):
- **+ Nuovo**: scegli la foto; subito una finestra chiede da che altezza è stata scattata (*a piedi* 1,7 m, *da Street
  View* 2,5 m, *da una finestra* 6 m: un clic e si prosegue; si cambia poi in *Foto scattata*). Il fotoinserimento si apre al posto della mappa centrale (la colonna di sinistra
  resta) e la foto entra nell'elenco del progetto. **✕ Chiudi**, in alto a sinistra accanto al nome della foto, riporta alla mappa.
- Ogni riga mostra il nome della foto e lo stato (*da iniziare*, *N punti · fotocamera da calcolare*,
  *fotocamera calcolata*). Clic sulla riga per riaprirlo e continuare a modificarlo; il cestino lo toglie
  dall'elenco (la foto e i suoi file restano dove sono).
- Sulla mappa ogni fotoinserimento con la fotocamera calcolata ha un'**icona con l'occhio** nel punto di
  ripresa, con il cono verde nella direzione in cui guarda la fotocamera: clic sull'icona per aprirlo.
  *Foto ins.* (in basso a sinistra sulla mappa) o *Visualizza → Icone dei fotoinserimenti* le
  mostra o le nasconde.
- L'elenco si salva nel progetto (`.ciclo`, con il percorso della foto anche relativo alla cartella del
  progetto). Punti, fotocamera, maschera e foto senza auto si salvano da soli accanto alla foto.

Nel fotoinserimento (prende tutta la finestra sotto i menu: la colonna di sinistra e la barra di stato in basso si
nascondono e tornano alla chiusura) i
tre passi sono **schede** in alto: *1 · Inserimento punti*, *2 · Verifica allineamenti*, *3 · Fotoinserimento*.
Sotto le schede c'è la fascia dei comandi del passo: a sinistra quelli della foto, a destra quelli della mappa, al
centro quelli che valgono per tutto.
- **Inserimento punti**: a sinistra la foto (16:9), a destra la mappa del progetto, alta come la foto e larga quanto lo
  spazio che resta. In basso a sinistra, dentro il riquadro della foto, *Foto scattata* (a piedi, da Street View,
  da una finestra); in basso a destra, dentro la mappa, la rotazione e la casella *Progetto*; all'inizio i due riquadri non sono evidenziati. In basso, al centro, dopo i riquadri
  dei punti, il pulsante verde «Per calibrare l'immagine sono necessari almeno 3 punti. Procedi inserendo il primo punto»
  (poi, più piccolo, «Aggiungi punto (1/3)», «(2/3)»…): premuto, si illumina la foto con il titolo «Clicca su un punto della
  foto», dopo il clic la mappa con «Clicca sul punto corrispondente nel progetto». Dal terzo punto, a destra del
  pulsante compare **Procedi ›** (passa alla verifica). *Reset* sta all'inizio della riga dei punti. Sotto, un riquadro per ogni punto (P1, P2…) con l'errore in pixel, la
  descrizione, la **quota** (si scrive lì, o con la casetta si prende l'altezza dell'edificio più vicino) e il cestino per
  eliminarlo; clic sul riquadro per evidenziare il punto. I riquadri sono al centro; sotto, su una riga, i dati della
  fotocamera. Il riquadro della foto è 16:9 (una foto con altre proporzioni ci sta dentro, centrata).
- **Verifica allineamenti**: la foto grande, con cornice verde e il titolo «Correggi i punti che ritieni necessari spostandoli…», con le linee della mappa; a destra la legenda dei colori e la fotocamera. Si trascinano i punti da correggere, poi sotto la foto **Punti corretti, procedi ›** porta al fotoinserimento.
- **Fotoinserimento**: la foto grande; a destra le impostazioni (resa del progetto, maschere), senza la mappa e senza
  l'elenco dei punti. La colonna di destra ha la cornice verde e il titolo «Effettua le regolazioni ed esporta
  l'immagine»; mentre si disegna una maschera il verde passa sulla foto («Disegna un poligono nei punti da nascondere»)
  e torna sulla colonna appena la maschera è chiusa. In cima alla colonna *Deforma* e *Annulla deformazione*, sotto *Rimuovi auto*; in fondo
  *Esporta immagine…*. **Maschere di cancellazione**: sono sempre visibili sulla foto (azzurre, con il nome M1, M2…).
  *+ Aggiungi maschera cancellazione* ne disegna una nuova (clic sui vertici, doppio clic, Invio o clic sul primo vertice
  per chiuderla). Nell'elenco ogni maschera ha una riga con il cestino; un clic sulla maschera, sulla foto o nell'elenco,
  la sceglie e illumina la sua riga; trascinando un vertice o l'interno la si corregge, Canc la elimina. *Nascondi
  maschere* (spento in modo predefinito) le toglie dalla vista, ma continuano a valere.

Nel fotoinserimento:

1. **La foto** – si sceglie con *+ Nuovo* nel riquadro Fotoinserimenti e si apre alla massima larghezza:
   una foto scattata ad altezza d'uomo (o uno screenshot di Street View solo per
   studio: per pubblicarlo valgono le condizioni d'uso di Google). Indica a destra se è stata scattata
   a piedi (1,7 m), da Street View (2,5 m) o da una finestra.
2. **Punti** – clic su un punto riconoscibile della foto, poi sullo stesso punto della mappa a destra
   (si aggancia ai vertici). Sopra la mappa: ⟲/⟳ ruotano la vista di 15° (anche Ctrl+rotella),
   *Nord in alto*, *Come la foto* (la direzione di ripresa verso l'alto) e la casella *Progetto*
   per nascondere le corsie disegnate e vedere solo la cartografia di base. Con **Maiusc+clic** sulla mappa si sceglie invece una **linea** (cordolo,
   striscia dei parcheggi, filo di facciata): sulla foto basta un suo punto qualsiasi. Servono almeno
   4 punti, meglio 6–8, distribuiti a destra e a sinistra, vicini e lontani; almeno uno deve essere
   un punto vero (non una linea), meglio due. Per uno spigolo alto (gronda) scrivi la quota, o premi
   *Quota = altezza edificio* se i dati hanno le altezze (DBGT: UN_VOL).
   Il programma calcola posizione, direzione, inclinazione e obiettivo della fotocamera e mostra
   l'errore di ogni punto (verde sotto 6 px). Un punto rosso è quasi sempre abbinato male.
   **Per correggere un punto** lo si trascina: sulla foto (la croce o il numero) o sulla mappa (il pallino col numero,
   che si aggancia di nuovo ai vertici; per una linea, alla linea più vicina). Un clic su un punto lo sceglie, come
   nell'elenco. La fotocamera si ricalcola subito.
   **Reset** (in alto, prima dei passi) elimina, dopo conferma, tutti i punti, la fotocamera calcolata e la
   deformazione e riparte dal passo 1; la maschera e la foto senza auto restano.
3. **Verifica** – sulla foto compaiono gli edifici a terra (rosso), le gronde (giallo, se ci sono le
   altezze), i marciapiedi esistenti (azzurro) e il progetto (blu): devono combaciare.
4. **Fotoinserimento** – il progetto con texture, cordoli e segnaletica (dei parcheggi si disegnano solo gli stalli
   interi: lo spezzone finale più corto di uno stallo non compare, e l'ultimo stallo ha la sua linea di chiusura); gli edifici lo coprono dove
   serve e le ombre della foto vengono riportate sul progetto. Regola luminosità, ombre e opacità: con
   opacità 1 il progetto è pienamente coprente (dalla foto prende solo le ombre ampie, non la trama della
   pavimentazione).
   **Deforma**: se il progetto non combacia perfettamente con la foto, premi *Deforma*: il pulsante
   resta verde finché la modalità è attiva. Clicca quattro vertici sulla foto (per esempio i quattro angoli
   di un tratto di marciapiede o di corsia disegnato): si crea un poligono. Trascinando i suoi vertici il
   progetto si deforma in prospettiva, in modo che quei punti finiscano dove li porti; trascinando dentro il
   poligono lo sposti tutto; cliccando fuori dal poligono ne inizi uno nuovo (la deformazione fatta resta).
   La deformazione vale per tutto il progetto: scegli un poligono ampio, attorno alla parte che ti
   interessa. Premi di nuovo *Deforma* (o Esc) per uscire: il poligono sparisce e la deformazione resta
   applicata. Le auto e le persone davanti restano sopra al progetto. La deformazione si salva con il
   fotoinserimento e vale anche per l'immagine esportata; **Annulla deformazione** riporta il progetto
   com'era.
5. **Rimuovi auto** (casella) – la prima volta che la spunti il programma riconosce auto, furgoni, moto
   e persone nella foto, ne ritaglia la sagoma e, con la fotocamera calcolata, la appoggia a terra: le auto
   che toccano i tracciati disegnati (compresa la carrozzeria oltre le ruote visibili) vengono cancellate e
   la foto viene ricostruita al loro posto, ombra compresa. Le altre auto e le persone restano e passano
   davanti al progetto. Il calcolo richiede circa un minuto e si salva accanto alla foto
   (`foto.senza_auto.png`); dopo, la casella passa subito dalla foto ripulita a quella originale.
   Servono quattro modelli (circa 335 MB: YOLOX-s per riconoscere gli oggetti, Segment Anything per le sagome,
   LaMa per la ricostruzione; tutti con licenza Apache 2.0). **La prima volta** che spunti «Rimuovi auto» il
   programma chiede se scaricarli: con *Scarica* li prende da GitHub (release `modelli-v1`) mostrando
   l'avanzamento, controlla che ogni file sia integro e li mette nella cartella `modelli` accanto al programma
   (sul Mac accanto a `CicloCAD.app`); se lì non si può scrivere, nella cartella dei dati dell'utente
   (`%LOCALAPPDATA%\CicloCAD\modelli` su Windows). Un download interrotto riprende dal file a cui era
   arrivato. Dopo, «Rimuovi auto» funziona senza internet. Chi ha già la cartella `modelli` può anche copiarla
   a mano accanto al programma.
   Al passo 3 la colonna di destra mostra, sotto la mappa, i riquadri **Resa del progetto** e **Maschere** (ai passi 1 e 2
   ci sono i punti di controllo).
   **Maschere**: al passo 3 il pulsante **Maschere** permette di disegnare sulla foto dei poligoni dove il progetto non
   si vede e resta la foto (un palo, un albero, un'auto o una persona davanti alla strada): clic sui vertici, doppio clic,
   Invio o clic sul primo vertice per chiudere. Con il pulsante premuto le maschere si vedono in azzurro: trascinando un
   vertice lo si sposta, trascinando dentro una maschera la si sposta tutta, Canc (o *Elimina maschera* nel riquadro
   *Maschere*) elimina quella scelta, *Elimina tutte* le toglie. Valgono anche con la deformazione e nell'immagine
   esportata, e si salvano nel file del fotoinserimento.
   **Alberi del progetto** (casella nel riquadro *Resa del progetto*, accesa se non la spegni): gli alberi e i filari
   disegnati nel progetto, con chioma e altezza scelte; quelli dei livelli di base sono già nella foto e non si ridisegnano.
   **Persone e veicoli** (casella nel riquadro *Resa del progetto*): mette sulla foto gli utenti della strada del progetto,
   come nella vista 3D (auto, moto e camion sulle corsie, ciclisti sulle piste, pedoni sui marciapiedi, auto in sosta),
   in prospettiva e coperti dagli edifici e dalle maschere.
6. **Esporta immagine…** – salva l'immagine finita e, accanto, `…_livello.png` con il solo progetto
   su fondo trasparente, per il fotoritocco.

Punti, fotocamera, maschera e foto senza auto si salvano da soli accanto alla foto (`foto.fotoinserimento.json`,
`foto.maschera.png`, `foto.senza_auto.png`) e si ritrovano riaprendo la foto.

Esempio: `samples/pamedeo` – progetto di via Pier Amedeo a Mantova, foto, 8 punti di controllo
(errore medio 3,4 px), maschera sulle auto e risultato `via_pamedeo_1_progetto.png`.

Le basi cartografiche con tutte le classi in un solo livello (es. *base DBT per la pianificazione*,
colonna `codice_classe`) vengono divise in un livello per classe (`EDIFC · …`, `AC_PED · …`), così
gli edifici fanno da muri e da maschera.

## Visore VR (Meta Quest)

Il progetto si può percorrere a grandezza naturale con un visore **Meta Quest** (Quest 2, 3, 3S, Pro), da solo, via
Wi-Fi: niente cavo e niente app da installare, basta il browser del visore.

1. In CicloCAD: pulsante **VR** in basso a destra sulla mappa (accanto a *3D*) oppure *Visualizza → Visore VR (Meta Quest)…*.
   Si apre una finestra che prepara la scena (edifici con le facciate, alberi, progetto con la segnaletica e,
   se vuoi, persone e veicoli) e mostra un indirizzo come `https://192.168.1.23:47830`.
2. Visore e PC devono essere sulla **stessa rete Wi-Fi**. La prima volta Windows chiede se permettere a CicloCAD le
   connessioni in arrivo: consenti le **reti private**.
3. Nel visore apri il **Browser** e scrivi l'indirizzo. Il browser avvisa che la connessione non è privata: il
   certificato https è creato da CicloCAD (la VR nel browser funziona solo in https). Premi *Avanzate → Continua*; si fa
   una volta sola.
4. Quando la scena è caricata premi **Entra in VR**.

Si parte dal **centro della mappa**, guardando verso l'alto dello schermo (se lì non c'è un elemento, dal punto più vicino
del progetto, di preferenza su un marciapiede). Comandi:
- **levetta sinistra**: cammina nella direzione in cui guardi (tieni il **grip sinistro** per correre); si segue il terreno
  (si sale e si scende dai marciapiedi);
- **levetta destra**: a destra e a sinistra gira di 30°, avanti e indietro sali e scendi in quota;
- **grilletto destro**: tieni premuto, punta (compare un arco verde) e rilascia per il **teletrasporto**, anche sui tetti;
- **A**: torna al punto di partenza; **B**: passa alla vista dall'alto (40 m) e torna a terra.

Fuori dalla VR la pagina mostra la stessa scena: si trascina per guardarsi intorno e si cammina con W A S D (anche da
un browser del PC, all'indirizzo `https://localhost:47830`).

Nella finestra *Visore VR*: le caselle **Edifici**, **Facciate**, **Persone e veicoli**, **Alberi** e il **raggio** entro cui
tenere edifici e alberi (250 m dal progetto se non lo cambi; 0 = tutti): il visore ha meno potenza del PC, con molti edifici
conviene un raggio basso. **Invia le modifiche al visore** rifà la scena con il progetto di quel momento e con il nuovo
punto di partenza: il visore la ricarica da solo in pochi secondi, restando dove sei. **Chiudi e ferma** spegne il server.

**Da un sito, senza il PC acceso.** *Salva per un sito…* scrive la scena in una cartella `CicloCAD-VR` (`index.html`,
`scena.json`, `scena.bin`, `versione` e la cartella `t` con le texture; circa 20 MB). Caricala così com'è su un sito **https**:
per esempio trascinandola su app.netlify.com/drop (dà subito un indirizzo) o in una cartella del sito GitHub Pages
(es. `docs/vr/` → `https://<utente>.github.io/<repository>/vr/`). Nel visore si apre l'indirizzo della cartella: niente
avviso sul certificato, niente firewall, e il visore può essere su qualsiasi rete. Chi conosce l'indirizzo vede il progetto.
Per aggiornare si salva di nuovo e si sostituiscono i file sul sito.

Il server serve solo la pagina e la scena, in sola lettura, sulla porta 47830 (o la prima libera dopo) e solo finché
la finestra è aperta. Il certificato è salvato nella cartella delle impostazioni (`visore-certificato.pfx`). Se l'indirizzo
non si apre: controlla che il visore non sia su una rete «ospiti» (spesso isola i dispositivi), prova gli altri indirizzi
indicati nella finestra, oppure controlla il firewall di Windows per CicloCAD.

## Disegni e note sulla mappa

In basso a destra sulla mappa ci sono due strumenti:

- **Penna** (matita): trascina sulla mappa per disegnare a mano libera, per esempio la linea lungo cui vuoi
  una strada o una ciclabile.
- **Testo** (T): clic sulla mappa per scrivere una nota (Invio per confermare, Maiusc+Invio per andare a capo,
  Esc per annullare). Clic su una nota esistente per modificarla; svuotata, la nota sparisce.

Con uno dei due attivo compare sopra un piccolo menu: **colore** (otto colori), **dimensione** (spessore del
tratto o grandezza del testo) e la **gomma**: clic su un disegno o su un testo per cancellarlo. Esc o un nuovo
clic sullo strumento lo spegne. Tratti e testi restano della stessa grandezza sullo schermo quando ingrandisci,
si salvano nel progetto, si annullano con Ctrl+Z e si nascondono da *Visualizza → Disegni e note*. Non vanno
nelle esportazioni.

I disegni servono anche a parlare con un assistente AI: vedi *Server MCP* (strumenti `elenco_note` e
`disegna_lungo_nota`).

## Comandi vista

Rotella = zoom · trascina con tasto destro o centrale = sposta · anche il trascinamento col tasto
sinistro sposta la vista (pure con un elemento selezionato: un clic senza trascinare sceglie ciò che c'è sotto) · Esc = annulla · *Adatta vista* = tutta la piantina (livelli visibili, elementi visibili e sezioni) al massimo
ingrandimento possibile, anche con il disegno ruotato, senza finire sotto i pulsanti e i riquadri aperti sopra la mappa.

**Street View**: **doppio clic con il tasto destro** su un punto della mappa apre Google Street View nel browser, in quel
punto, guardando verso l'alto dello schermo (con la mappa ruotata, nella direzione in cui guardi la mappa). Se lì non ci
sono foto, Google apre la più vicina. Il programma converte le coordinate in latitudine e longitudine per i sistemi di
riferimento in uso in Italia (UTM WGS84, ETRS89 e RDN2008, Gauss-Boaga, ED50, Web Mercator, coordinate geografiche) e per le
altre proiezioni di Gauss descritte nel GeoPackage; per gli altri la barra in basso avvisa che non è possibile.

**Mostra e nascondi** (i pulsanti in basso a sinistra sulla mappa, sotto la scala): accendono e spengono al volo che cosa
si vede; l'occhio aperto o chiuso dice se è acceso: **Gruppi** (i bordi colorati degli elementi dei gruppi; spegnendolo si annulla anche la scelta di un singolo
gruppo), **Etichette** (i nomi degli elementi e dei fotoinserimenti), **Sezioni** (le linee delle sezioni: quella aperta
resta visibile; spente, non si selezionano dalla mappa ma dall'elenco) e **Foto ins.** (le icone dei fotoinserimenti).
**Sconfinamenti**: quando un elemento entra dentro un altro, sulla mappa la parte sovrapposta è rossa e l'elemento che
sconfina (il più piccolo dei due) ha il bordo rosso. Non contano la carreggiata, la rotatoria e l'intersezione (contengono
corsie e parcheggi) e gli alberi; i bordi che si toccano o si sovrappongono di pochi centimetri (meno di 20 cm) non sono
segnalati. Il rosso non compare nelle stampe e nelle esportazioni.
**Filtra elementi** (icona del filtro) apre l'elenco dei tipi di elemento usati nel progetto, tutti accesi: si spegne
ogni tipo con il suo flag, oppure *Nascondi tutti* e poi si riaccendono solo quelli voluti (*Mostra tutti* li rimette).
Il filtro vale finché il progetto resta aperto; con qualche tipo spento il pulsante diventa verde e dice quanti sono
nascosti. Come per i gruppi nascosti, gli elementi filtrati non entrano nemmeno nelle esportazioni.
Etichette e fotoinserimenti si accendono anche dal menu *Visualizza*. Quando si apre una sezione i pulsanti salgono sopra
il suo riquadro.

**Rotazione**: in basso a destra sulla mappa, accanto ad *Adatta vista*, i pulsanti **⟲ +5°** (antiorario) e **⟳ −5°** (orario) ruotano
il disegno sullo schermo, per esempio per avere la via in orizzontale. Quando il disegno è ruotato compare
un terzo pulsante con l'angolo (es. «+30° · N ↑»): premilo per tornare con il nord in alto. La rotazione
cambia solo la vista (coordinate, DXF, 3D ed esportazioni non cambiano) e si salva nel progetto.

**Vista 3D**: il pulsante **3D** in basso a destra, accanto ad *Adatta vista*, mostra la mappa in tre dimensioni: edifici
con le altezze dei dati e le facciate (finestre, persiane, vetrine e portoni, le stesse dell'esportazione 3D), elementi del progetto
rialzati con i cordoli, segnaletica e alberi. Si guarda e basta: per disegnare e modificare si torna al 2D (pulsante **2D**, oppure *Aggiungi elemento*).
- **trascina** con il tasto sinistro per ruotare attorno al centro e inclinare la vista;
- **trascina** con il tasto destro o centrale per spostarti; **rotella** per avvicinarti o allontanarti;
- *Adatta vista* inquadra il progetto, **⟲ +5°** e **⟳ −5°** ruotano la vista.

**Immagine fotorealistica**: in alto, con la vista 3D aperta, il pulsante **Immagine fotorealistica** calcola un'immagine
dell'inquadratura di quel momento (stessi edifici nascosti, facciate e persone e veicoli come sono accesi) con un motore a
raggi: luce del sole con ombre morbide, luce del cielo, un rimbalzo della luce tra le superfici, texture dei materiali
(asfalto, lastre, resina, erba, facciate), foschia in lontananza, anti-aliasing. Si apre una finestra in cui l'immagine si
affina passata dopo passata; si scelgono la **larghezza** (1920, 2560 o 3840 px; l'altezza segue le proporzioni della vista)
e la **qualità** (*Anteprima*, 1 passata; *Buona*, 8; *Alta*, 32). Già la prima passata dà luci, ombre e colori
definitivi; le passate in più rendono lisci i bordi degli oggetti (niente scalettature), le texture in lontananza e i bordi
delle ombre: la differenza si vede ingrandendo l'immagine, poco a schermo intero. *Ferma qui* la tiene com'è, *Salva immagine…* la salva in PNG o JPEG, **Copia** la mette negli appunti (si incolla con Ctrl+V in Word, PowerPoint, nelle email…). Il calcolo
usa tutti i processori del PC: una 1920 px di qualità *Buona* richiede in genere meno di un minuto.

**Esporta per Blender**: in alto nella vista 3D. Si sceglie una cartella; CicloCAD ci crea `CicloCAD-Blender` con la
scena (`scena.glb`, con tutte le texture e senza gli edifici che la vista sta nascondendo), persone e veicoli
(`persone_veicoli.ply`, se sono accesi), l'inquadratura (`scena.json`) e lo script `scena.py`. Se Blender (3.6 o successivo)
è installato, CicloCAD lo apre subito con la scena pronta: stessa inquadratura della vista 3D (1920 px di larghezza,
proporzioni della vista), sole da sud-ovest con ombre morbide, cielo fisico, motore **Cycles** con 256 campioni e filtro del
rumore, resa AgX, scheda video se c'è. Basta premere **F12**. Lo script salva anche `scena.blend` nella cartella: le volte
dopo si apre direttamente quello. Nella cartella ci sono anche **Apri in Blender.bat** (apre Blender con la scena) e
**Renderizza.bat** (fa il render senza aprire Blender e salva `render.png`). Su Mac, o se Blender non si trova: aprire
Blender, scheda *Scripting*, aprire ed eseguire `scena.py`.
Lo script crea per prima la camera e prepara ogni parte (scena, persone e veicoli, sole, cielo, Cycles, scheda video) in modo
indipendente: se una non riesce le altre vanno avanti e la console di Blender scrive `CicloCAD: … NON riuscito`. Non
tocca le preferenze di Blender. Ogni esportazione cancella la `scena.blend` precedente della cartella.

**Render con Blender**: in alto nella vista 3D. Usa il Blender installato sul computer senza aprirlo: CicloCAD prepara la
scena dell'inquadratura in una cartella di lavoro (`%LOCALAPPDATA%\CicloCAD\render-blender`), Blender la renderizza
in background con Cycles e l'immagine compare nella finestra, con l'avanzamento (campioni e tempo che manca). Larghezza
1920, 2560 o 3840 px; qualità *Bozza* (32 campioni), *Buona* (128) o *Alta* (512), tutte con il filtro del rumore. Cambiate
dimensione o qualità, **Renderizza** rifà solo il render (la scena è già pronta). **Ferma** interrompe Blender, **Apri in
Blender** apre la scena per ritoccarla, **Salva immagine…** la salva in PNG o JPEG, **Copia** la mette negli appunti. Se qualcosa non riesce, la finestra
mostra le ultime righe della console di Blender. Se Blender non si trova: **Scarica Blender** apre il sito, **Indica
blender.exe…** lo sceglie a mano (resta nelle impostazioni). La prima volta con la scheda video Blender può impiegare
qualche minuto a prepararla.

Il pulsante in alto **Nascondi automaticamente edifici** (spento in modo predefinito: si vedono tutti gli edifici), acceso,
nasconde mentre ti sposti e ruoti **gli edifici che coprono gli elementi disegnati**: al loro posto resta l'impronta grigia a
terra, e ricompaiono appena non coprono più il progetto.
Il pulsante **Facciate** (acceso in modo predefinito) mostra o toglie le facciate disegnate: spento, gli edifici hanno colori
uniformi e la vista è più leggera. Il pulsante **Persone e veicoli** mette nella scena gli utenti della strada, fermi: auto, moto, camion e corriere sulle
corsie e sulle carreggiate che non hanno corsie disegnate sopra (le corsie e le carreggiate a senso unico nel verso della loro linea, dall'inizio alla fine; le carreggiate a doppio senso tenendo la destra), ciclisti sulle piste e sulle corsie ciclabili, pedoni sui
marciapiedi, pedoni e ciclisti sui ciclopedonali, auto in sosta in circa due stalli su tre dei parcheggi, rivolte nel verso della linea del parcheggio. Sono modelli
a poche facce ma riconoscibili: auto (berline, utilitarie e SUV) con vetri inclinati, ruote, fari e luci posteriori; camion e
corriere con finestrini; pedoni in cammino con braccia, gambe e capelli; biciclette con le ruote vuote e moto con il pilota.
Per lo stesso progetto stanno sempre negli stessi posti; si aggiornano quando cambi il progetto. La scena si aggiorna da sola quando il progetto cambia.

Durante lo zoom e lo spostamento lo sfondo (edifici, marciapiedi esistenti, livelli di sfondo, alberi)
viene ingrandito come un'immagine già pronta, così la mappa resta fluida anche con molti edifici;
appena ti fermi (circa un decimo di secondo) lo sfondo viene ridisegnato nitido. Gli elementi
disegnati sono sempre nitidi.

## Note

- Usa un GeoPackage in coordinate proiettate in metri (es. EPSG:6707, 7791, 32632, 3003).
  Se il file è in gradi (EPSG:4326) viene proiettato in metri locali e il DXF non è georiferito.
- Ritaglio da riga di comando (prova): `CicloCAD --clip-test uscita.gpkg dbgt.gpkg zona.shp`
  (usa l'estensione dello shapefile come area).
- Prova automatica senza interfaccia:
  `CicloCAD --selftest samples/esempio_via.gpkg cartella_output` (crea un DXF, un CSV e un progetto).
- Versione per Mac da sorgente: `dotnet publish -c Release -r osx-arm64 --self-contained true -o pub`
  (oppure `osx-x64`), poi `python3 packaging/make_mac_app.py pub CicloCAD-mac.zip` crea l'app.
- `samples/make_sample_gpkg.py` e `samples/make_sample_curve.py` rigenerano i GeoPackage di esempio
  (Python 3, solo libreria standard). Puoi cambiare curve, larghezze ed edifici modificando i valori
  in testa allo script.

## Server MCP (assistenti AI)

CicloCAD include un server [MCP](https://modelcontextprotocol.io) (Model Context Protocol): un assistente
AI come Claude lavora **sul progetto aperto nella finestra del programma**, come in Fusion 360. Legge elementi
e misure, li modifica, ne disegna di nuovi ed esporta DXF, CSV e 3D; ogni modifica compare subito sulla mappa
e si annulla con Ctrl+Z come le altre.

**Collegare Claude Desktop (un clic).** Menu **Assistente AI → Collega a Claude Desktop…**, poi chiudi del tutto
Claude Desktop (anche dall'icona vicino all'orologio) e riaprilo. Se sposti o rinomini CicloCAD, ripeti il
passaggio. Il programma deve essere aperto mentre usi l'assistente; se è chiuso, l'assistente riceve un
messaggio che chiede di aprirlo.

**Menu Assistente AI**

| Voce | Cosa fa |
|---|---|
| Server MCP attivo | acceso di default; spento, nessun assistente può toccare il progetto |
| Collega a Claude Desktop… | aggiunge CicloCAD a `claude_desktop_config.json` (la versione precedente resta in `.bak`) |
| Copia indirizzo del server | copia `http://127.0.0.1:47821/mcp`, per gli assistenti che si collegano via HTTP |
| Come collegare altri assistenti… | apre questa pagina |

**Altri assistenti.** Quelli che supportano il trasporto *Streamable HTTP* (Claude Code, Cursor, VS Code…)
si collegano direttamente all'indirizzo copiato, per esempio:

```
claude mcp add --transport http ciclocad http://127.0.0.1:47821/mcp
```

Quelli che avviano un programma (stdio) usano `CicloCAD.exe --mcp` (su Mac
`CicloCAD.app/Contents/MacOS/CicloCAD --mcp`): è un ponte che inoltra tutto alla finestra aperta.

**Come funziona.** Quando il programma è aperto ascolta su `127.0.0.1` (porta 47821, o la prima libera dopo)
e scrive porta e numero di processo in `mcp.json`, nella cartella delle impostazioni (`%APPDATA%\CicloCAD`).
Accetta solo connessioni dal computer stesso e rifiuta le richieste di pagine web di altri siti. Ogni richiesta
viene eseguita sulla finestra: Annulla e l'avviso delle modifiche non salvate funzionano come sempre.
L'assistente non apre un altro file se ci sono modifiche non salvate.

**Senza finestra.** `CicloCAD.exe --mcp-solo` è il vecchio server a sé stante: non apre finestre e lavora
sui file `.ciclo` (si salvano con `salva_progetto`; se il progetto è aperto nel programma, questo lo ricarica).

**Strumenti**

| Strumento | Cosa fa |
|---|---|
| `apri_progetto` | apre un `.ciclo` (con il suo GeoPackage) e ne restituisce il riepilogo |
| `apri_geopackage` | inizia un progetto vuoto su un GeoPackage |
| `elenco_livelli` | livelli con geometria, numero di elementi, ruolo e visibilità |
| `elenco_elementi` | elementi con tipo, gruppo, modalità, larghezza, estensione, superficie e larghezze |
| `dettaglio_elemento` | tutto di un elemento: linea, misure, variatori, strisce, stalli |
| `totali` | superfici e lunghezze per tipo |
| `disegna_elemento` | nuovo elemento da punti [E, N]: dal bordo, dall'interasse o come poligono |
| `modifica_elemento` | nome, tipo, larghezza, lato, inizio e fine, senso unico, strisce di mezzeria, stalli del parcheggio |
| `aggiungi_variatore` / `elimina_variatore` | variatori di sezione (progressive in metri lungo la linea) |
| `affianca_elemento` | nuovo elemento a destra o a sinistra, lungo come quello indicato |
| `elimina_elemento` | elimina un elemento |
| `aggiungi_segnaletica` / `elenco_segnaletica` / `elimina_segnaletica` | stop, frecce e strisce pedonali sulla strada sotto un punto (stop e frecce nel verso di marcia) |
| `elenco_gruppi` | i gruppi con colore, visibilità, gruppo corrente, elementi, posti auto e superfici per tipo; gli elementi senza gruppo |
| `crea_gruppo` | nuovo gruppo (con nome ed elementi, facoltativi), che diventa il gruppo corrente |
| `modifica_gruppo` | rinomina, sposta nell'elenco, mostra o nasconde, rende corrente o mostra solo quel gruppo |
| `assegna_gruppo` | sposta elementi in un gruppo (0 = nessun gruppo) |
| `nuova_versione_gruppo` | copia il gruppo in «Nome – versione N» e nasconde l'originale |
| `elimina_gruppo` | elimina il gruppo; gli elementi restano, senza gruppo |
| `salva_progetto` | salva il `.ciclo` (stesso file o un altro) |
| `condividi_progetto` / `apri_cicloz` | crea un pacchetto `.ciclozip` (progetto, GeoPackage, fotoinserimenti) o ne estrae e apre uno |
| `progetti_recenti` | i progetti aperti di recente nel programma (per trovare quello su cui lavori) |
| `elenco_note` | i tratti disegnati con la penna e le note di testo: colore, punti, lunghezza, testo, elementi vicini |
| `disegna_lungo_nota` | nuovo elemento usando un tratto come linea (bordo, interasse o poligono) |
| `aggiungi_nota` / `elimina_nota` | scrive o toglie una nota sulla mappa |
| `esporta_dxf` / `esporta_csv` / `esporta_3d` | esportazioni, come dal menu Esporta |

Le coordinate sono in metri nel sistema di riferimento del GeoPackage. Le modifiche si vedono subito nel
programma; il file si salva con Ctrl+S o con `salva_progetto`.

**Disegnare e chiedere all'assistente.** Il modo più comodo di lavorare insieme a un assistente:

1. nel programma disegna con la **penna** la linea lungo cui vuoi l'intervento (es. in rosso lungo la via) e,
   se vuoi, scrivi una nota con il **testo**;
2. nella chat scrivi cosa vuoi, per esempio: «nel mio progetto CicloCAD, lungo la linea rossa voglio una
   ciclabile bidirezionale da 2,50 m con un'aiuola da 1 m verso la carreggiata»;
3. l'assistente legge i disegni (`elenco_note`) e crea gli elementi
   (`disegna_lungo_nota`, `affianca_elemento`, `modifica_elemento`…);
4. gli elementi nuovi compaiono subito sulla mappa e si modificano (o si annullano) come gli altri.

## Annulla e ripeti

**Annulla** (Ctrl+Z, ⌘Z sul Mac) torna indietro di un'operazione: un elemento disegnato, eliminato o
modificato (larghezza, tipo, linea, variatori, strisce, stalli…), una sezione, un fotoinserimento aggiunto o
tolto, la rotazione della vista. Si possono annullare fino a 100 operazioni. **Ripeti** (Ctrl+Y o
Ctrl+Maiusc+Z) rifà quello che è stato annullato. Mentre si sta disegnando, Annulla interrompe il disegno in
corso. Si trovano anche nel menu *Modifica*. Aprendo un altro progetto la cronologia riparte; i punti del
fotoinserimento hanno il loro *Reset*.

## Salvataggio e chiusura

*Salva* (Ctrl+S) scrive nel file `.ciclo` aperto o salvato per ultimo; la prima volta chiede dove salvarlo.
*Salva con nome…* lo salva in un altro file. Se chiudi la finestra con modifiche non salvate, il programma
lo segnala e propone **Salva**, **Non salvare** o **Annulla** (resta nel programma).

## Dati e file: come funziona

### Perché si parte da un GeoPackage

- **È il formato standard dei dati geografici vettoriali** (standard OGC). QGIS, ArcGIS, GDAL, AutoCAD Map
  e i portali cartografici delle regioni lo leggono e lo scrivono. Molti comuni e regioni distribuiscono già il
  DBGT in GeoPackage, oppure in shapefile, che *Ritaglia dati* converte.
- **Un solo file** contiene tutti i livelli (edifici, marciapiedi, assi stradali, alberi…) con i loro attributi
  e il sistema di riferimento. Non ci sono file accessori da tenere insieme, come per lo shapefile
  (`.shp`, `.dbf`, `.shx`, `.prj`).
- **Coordinate reali**: si disegna nella stessa posizione della cartografia ufficiale. Il DXF esportato si
  sovrappone senza spostamenti alla carta tecnica, alle ortofoto e agli altri progetti.
- **Si legge senza programmi esterni**: è un database SQLite, che CicloCAD apre direttamente e in sola lettura.

### Che cosa contiene un file `.gpkg`

Un GeoPackage è un database **SQLite** con alcune tabelle fissate dallo standard:

| Tabella | Contenuto |
|---|---|
| `gpkg_spatial_ref_sys` | i sistemi di riferimento usati: codice EPSG (es. 3003, 6707, 32632) e definizione WKT |
| `gpkg_contents` | l'elenco dei livelli, con l'estensione di ciascuno |
| `gpkg_geometry_columns` | per ogni livello: la colonna con la geometria, il tipo (punti, linee, poligoni) e il sistema di riferimento |
| una tabella per livello | una riga per oggetto: la geometria e gli attributi (codici, nomi, altezze…) |
| `rtree_<livello>_<colonna>` | l'indice spaziale, per trovare in fretta gli oggetti di una zona |

La **geometria** di ogni oggetto è un blob binario. Comincia con un'intestazione di 8 byte (`GP`, versione,
indicatori, codice del sistema di riferimento), seguita a volte dal rettangolo che lo contiene, poi dalla
geometria vera e propria in formato **WKB** (*Well-Known Binary*): punti, linee o poligoni con i buchi, con coordinate
X, Y ed eventualmente Z.

Che cosa ne fa CicloCAD:
- legge i livelli di **linee e poligoni**; dei livelli di **punti** tiene solo gli **alberi**, che servono per il 3D;
- cerca una colonna con l'**altezza** degli edifici (DBGT: `UN_VOL_AV`; altrimenti `ALTEZZA`, `HEIGHT`,
  `ALT_GRONDA`…) per il 3D e per il fotoinserimento;
- se un livello contiene **più classi in una sola tabella** (colonna `codice_classe`, `classe`, `categoria`…), lo
  divide in un livello per classe, così edifici e marciapiedi possono avere ruoli diversi;
- **non modifica mai** il GeoPackage: lo apre in sola lettura. Il progetto si salva a parte, nel file `.ciclo`.

### Coordinate e conversione in metri

CicloCAD misura tutto in **metri**: larghezze, superfici, quote e tolleranze di aggancio.

- **Sistema proiettato** (il caso normale: Gauss-Boaga EPSG:3003/3004, UTM ETRS89 EPSG:25832/25833, RDN2008
  EPSG:6707/7791, WGS84/UTM 32632/32633…). Le coordinate sono già in metri e si usano così come sono.
  Nessuna conversione, nessuna perdita di precisione.
- **Coordinate geografiche** in gradi (EPSG:4326, longitudine e latitudine). Il programma le proietta in metri con
  una **proiezione locale equirettangolare**, centrata sul centro dei dati:

  `Est = N(φ₀) · cos φ₀ · Δλ`  `Nord = M(φ₀) · Δφ`

  dove Δλ e Δφ sono le differenze in radianti dal centro e N e M sono i raggi di curvatura dell'ellissoide
  WGS84 alla latitudine centrale φ₀ (primo verticale e meridiano). Su un'area di un paio di chilometri l'errore
  di scala resta sotto il due per diecimila, cioè meno di 20 cm per chilometro. In questo caso però il DXF non è
  georiferito, perché resta in metri locali. Per lavorare in coordinate ufficiali conviene riproiettare prima il
  file in QGIS (*Esporta → Salva elementi con nome*, scegliendo per esempio EPSG:6707).
- **Origine locale**: le coordinate proiettate sono numeri grandi (per esempio 1.514.100 / 5.034.000). Per
  disegnare e calcolare, il programma sottrae a tutte un'**origine**, cioè il centro dei dati arrotondato a 100 m.
  All'interno lavora quindi con numeri piccoli, che le schede grafiche gestiscono senza perdere i centimetri.
  L'origine si salva nel progetto. Nel `.ciclo`, nel DXF e nel CSV le coordinate tornano **assolute**, nel
  sistema del GeoPackage.
- Se i livelli usano **sistemi di riferimento diversi**, vale quello del primo e il programma lo segnala.
  Un sistema in **piedi** (es. *State Plane* americani) non viene convertito.

### Il file `.ciclo`

È un file di testo **JSON**, leggibile e confrontabile anche con git. **Non contiene la cartografia**: fa
riferimento al GeoPackage e salva soltanto il progetto. Per questo è leggero (di solito da pochi KB a qualche
centinaio di KB).

| Voce | Contenuto |
|---|---|
| `GpkgPath` | percorso del GeoPackage usato |
| `Origin` | origine locale (Est, Nord) |
| `LayerRoles`, `HiddenLayers` | ruolo di ogni livello (per nome) e livelli nascosti |
| `Edges` | le linee disegnate (bordi, interassi, contorni dei poligoni), in coordinate assolute; per ogni punto anche l'aggancio a un altro elemento (`El`, `S`) e l'eventuale curva di Bézier (`Curve`, `Hx`, `Hy`) |
| `Elements` | gli elementi: nome, tipo, modalità (`Offset` = tracciato, `Fill` = riempimento, `Polygon` = poligono), linea di riferimento, tratto (`Start`/`End`), lato, larghezza, profilo delle larghezze, variatori di sezione, strisce, stalli, altezza, gruppo |
| `Groups` | gruppi: nome, colore, visibilità |
| `Sections` | sezioni stradali: punti A e B, verso |
| `Photos` | fotoinserimenti: percorso della foto, anche relativo alla cartella del progetto |
| `Notes` | tratti a penna e note di testo sulla mappa |
| `ViewRotation`, `NextId`, `Version` | rotazione della vista, contatore degli identificativi, versione del formato |

Gli elementi sono **parametrici**: nel file non c'è il poligono finale, ma la ricetta per costruirlo (*questa linea,
questo lato, questa larghezza, questi variatori*). Alla riapertura il programma ricalcola i contorni. Per questo,
se cambia un elemento, quelli agganciati lo seguono.

**Accanto a ogni foto** del fotoinserimento ci sono altri file con lo stesso nome della foto:
`foto.fotoinserimento.json` (punti di controllo, fotocamera calcolata, deformazione), `foto.maschera.png` (ciò che
sta davanti al progetto) e `foto.senza_auto.png` (la foto ripulita dalle auto). Non stanno dentro il `.ciclo`: vanno
tenuti con la foto.

### Spostare, condividere, riaprire un progetto

Per riaprire un progetto su un altro computer servono **sia il `.ciclo` sia il `.gpkg`**. Il `.ciclo` contiene il
disegno, il GeoPackage la cartografia su cui è disegnato. Senza il GeoPackage mancherebbero gli edifici, i ruoli
dei livelli e l'origine delle coordinate. Se ci sono fotoinserimenti servono anche le foto con i loro file.

Il modo più semplice è un **pacchetto `.ciclozip`**, un unico file con tutto il progetto (i pacchetti creati con le versioni precedenti, con l'estensione `.cicloz`, si aprono ancora):

1. *File → Condividi progetto (.ciclozip)…*: la finestra mostra che cosa entra nel pacchetto e quanto pesa. Il
   progetto e il GeoPackage ci sono sempre, intero e senza ritagli. Si possono togliere i **fotoinserimenti** o
   solo le **foto senza auto**, che sono le più pesanti e si possono ricalcolare con «Rimuovi auto».
2. Il file `.ciclozip` si manda come un qualsiasi allegato: per email, con un servizio di trasferimento file, su una
   chiavetta.
3. Chi lo riceve lo apre con *File → Apri progetto…* oppure con un **doppio clic** sul file. Il programma crea
   accanto al pacchetto una cartella con il nome del progetto, ci estrae tutto e apre il progetto (se lì non si può
   scrivere, la cartella va in `Documenti\CicloCAD`). Se la cartella esiste già ne crea una nuova (*nome (2)*), senza sovrascrivere niente. Da quel momento è un progetto
   normale e si salva nella sua cartella. Per rimandarlo indietro si crea un nuovo `.ciclozip`.

Dentro, il `.ciclozip` è un normale archivio **zip**:

```
via_roma.ciclo            il progetto, con i percorsi relativi al pacchetto
via_roma.gpkg             il GeoPackage, intero
foto/                     le foto dei fotoinserimenti con i loro file
  via_1.png  via_1.fotoinserimento.json  via_1.maschera.png  via_1.senza_auto.png
info.json                 l'etichetta del pacchetto
```

`info.json` dice che il file è un pacchetto CicloCAD e di quale versione del formato. Contiene anche il nome del
progetto, la data, il sistema di riferimento, il numero di elementi e di fotoinserimenti e l'elenco dei file. Se un
giorno il formato cambierà, una versione vecchia del programma potrà avvisare che serve aggiornarlo.
Le foto con lo stesso nome che vengono da cartelle diverse vengono rinominate (*foto (2)*), con i loro file.

Altre cose da sapere:

- Il doppio clic su `.ciclozip` e `.ciclo` funziona dopo aver avviato CicloCAD almeno una volta. Su Windows
  l'associazione punta all'ultimo eseguibile avviato. Sul Mac la dichiara l'app stessa.
- Senza pacchetto si può anche copiare a mano il `.ciclo` e il `.gpkg` **nella stessa cartella**. Il GeoPackage si
  cerca prima nel percorso salvato, poi nella cartella del progetto con lo stesso nome; se non lo trova, il programma
  chiede dov'è. Le foto si cercano allo stesso modo. Si può passare da Windows a Mac e viceversa.
- Le **esportazioni** (DXF, CSV, GLB, PDF) servono per altri programmi e non si riaprono in CicloCAD.
- Si può indicare un **GeoPackage diverso**, per esempio un ritaglio più ampio o una versione aggiornata della
  cartografia, purché sia **nello stesso sistema di riferimento**. I ruoli si ritrovano dai nomi dei livelli.
- Il GeoPackage non viene mai modificato: più progetti possono usare lo stesso file.
- I modelli per la rimozione delle auto non fanno parte del progetto né del pacchetto: il programma li scarica una
  volta sola e li tiene accanto a sé.

## Licenza

CicloCAD è software libero: puoi ridistribuirlo e modificarlo secondo i termini della GNU General
Public License, versione 3 o (a tua scelta) successiva. Il testo completo è nel file `LICENSE`.

## Struttura del codice

Nel repository il codice sta nella cartella `src` e il sito web nella cartella `docs`; i percorsi qui sotto sono dentro `src`.

| Cartella | Contenuto |
|---|---|
| `Geometry/Geo.cs` | polilinee: progressive, tratti, proiezione, offset a larghezza variabile, pulizia cappi |
| `Model/Project.cs` | bordi, elementi parametrici, rigenerazione, misure |
| `Model/Editor.cs` | logica di interazione (tracciamento, aggancio, scelta tratto, modifica) |
| `Controls/MapCanvas.cs` | vista planimetrica e mouse |
| `Controls/View3D.cs` | vista 3D della mappa (edifici che si nascondono davanti al progetto) |
| `Controls/View3DUsers.cs` | persone e veicoli nella vista 3D |
| `Model/CrossSection.cs`, `Controls/SectionView.cs` | sezioni stradali: calcolo e disegno (figure in scala) |
| `Model/EditorAreas.cs` | scelta di aree ed elementi, *Crea elemento*, *Seleziona poligoni esistenti* |
| `Model/EditorConvert.cs` | *Trasforma in*: un bordo, due bordi, interasse |
| `Model/EditorGroups.cs` | gruppi e versioni |
| `Model/RoadMarking.cs`, `Model/EditorMarkings.cs` | segnaletica orizzontale (stop, frecce, strisce pedonali), inverti inizio e fine, senso unico |
| `Model/Driveway.cs`, `Model/EditorDriveways.cs` | passi carrai e area di manovra |
| `Model/Maneuver.cs`, `Model/EditorManeuvers.cs` | manovra di un mezzo lungo un tracciato |
| `IO/Wgs84.cs` | conversione in latitudine e longitudine (Street View) |
| `IO/BlenderExport.cs` | esportazione per Blender (GLB, PLY, script che prepara la scena per Cycles) |
| `BlenderRenderWindow.axaml(.cs)` | render con il Blender installato, in background, con l'immagine nella finestra |
| `IO/PhotoReal.cs`, `PhotoRealWindow.axaml` | immagine fotorealistica della vista 3D (BVH, path tracing, filtro à-trous) |
| `Model/EditorHide.cs` | oggetti dei livelli nascosti uno a uno |
| `Model/EditorPoints.cs` | albero e rotatoria: posa con un clic, maniglie del centro e dei raggi |
| `Model/Junction.cs`, `Model/EditorJunction.cs` | intersezione: testate delle corsie, raccordi curvi, scelta con i clic |
| `Model/EditorCut.cs` | cutter: taglio di un elemento in due con una linea |
| `IO/VrScene.cs`, `IO/VrServer.cs`, `VrWindow.axaml`, `Assets/vr.html` | visore VR: scena per materiale, server https sulla rete locale, finestra, pagina WebXR (WebGL2, senza librerie) |
| `IO/McpServer.cs`, `McpHost.cs`, `IO/McpBridge.cs`, `MainWindowMcp.cs`, `IO/ClaudeDesktopConfig.cs` | server MCP per gli assistenti AI |
| `IO/` | lettura GeoPackage, scrittura DXF/CSV, file di progetto |
| `IO/SourceData.cs`, `IO/ShpReader.cs` | lettura di file grandi (indice spaziale del GeoPackage) e shapefile |
| `IO/GpkgClipper.cs` | ritaglio e scrittura del GeoPackage ridotto |
| `IO/ProjectPackage.cs`, `SharePackageWindow.axaml`, `FileAssociations.cs` | pacchetto `.ciclozip` (creazione ed estrazione), finestra «Condividi progetto», doppio clic sui file su Windows |
| `ClipWindow.axaml`, `Controls/ClipCanvas.cs` | finestra *Ritaglia dati* |
| `IO/Export3D.cs`, `IO/Textures.cs`, `Export3DWindow.axaml` | esportazione 3D in glTF/GLB, texture generate, finestra |
| `IO/PhotoMatch.cs`, `IO/PhotoRender.cs`, `PhotoView.axaml`, `Controls/PhotoCanvas.cs`, `Controls/PickMapCanvas.cs` | fotoinserimento: calcolo della fotocamera, disegno sulla foto, finestra |
| `IO/CarRemoval.cs` | rimozione delle auto: rilevamento (YOLOX), sagome (SAM), appoggio a terra e confronto con il progetto, ricostruzione (LaMa) con ONNX Runtime |
| `IO/ModelDownloader.cs`, `ModelDownloadWindow.axaml` | download dei modelli per «Rimuovi auto» la prima volta che servono |
| `MainWindow.axaml` | interfaccia |
| `MainWindowPdf.cs`, `ExportPdfWindow.axaml` | esportazione PDF (planimetrie dei gruppi, sezioni, fotoinserimenti) |
