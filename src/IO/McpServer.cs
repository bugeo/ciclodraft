using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CicloDraft.Geometry;
using CicloDraft.Model;

namespace CicloDraft.IO;

/// <summary>
/// Server MCP (Model Context Protocol) su stdin/stdout: «CicloDraft --mcp».
/// Un assistente AI può aprire un progetto, leggere elementi e misure, modificarli, disegnarne di nuovi
/// ed esportare DXF, CSV e 3D, con lo stesso codice del programma.
/// I messaggi sono JSON-RPC 2.0, uno per riga. Tutto ciò che non è protocollo va su stderr.
/// Le coordinate scambiate sono quelle del sistema di riferimento del GeoPackage (assolute, in metri).
/// </summary>
public static class McpServer
{
    const string Version = "1.1.0";
    static readonly Editor OwnEd = new();
    static string? _ownPath;

    /// <summary>
    /// Programma aperto che ospita il server (modalità «dal vivo»): gli strumenti lavorano sul progetto
    /// aperto nella finestra, non su una copia letta dal disco. Null = modalità a sé stante (--mcp-solo).
    /// </summary>
    public static ILiveHost? Live;
    public static bool LiveInstructions;

    static Editor Ed => Live?.Editor ?? OwnEd;
    static string? _projectPath
    {
        get => Live != null ? Live.ProjectPath : _ownPath;
        set { if (Live != null) { if (value != null) Live.Saved(value); } else _ownPath = value; }
    }
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run()
    {
        CultureInfo.CurrentCulture = Inv;
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        // qualunque scrittura «normale» su Console finisce su stderr, per non sporcare il protocollo
        Console.SetOut(Console.Error);
        var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        string? line;
        while ((line = stdin.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonNode? msg;
            try { msg = JsonNode.Parse(line); }
            catch { Send(stdout, Error(null, -32700, "JSON non valido")); continue; }
            if (msg is JsonArray batch)
            {
                var replies = new JsonArray();
                foreach (var m in batch) if (Handle(m) is { } r) replies.Add(r);
                if (replies.Count > 0) Send(stdout, replies);
            }
            else if (Handle(msg) is { } reply) Send(stdout, reply);
        }
        return 0;
    }

    static void Send(StreamWriter w, JsonNode n) => w.WriteLine(n.ToJsonString());

    /// <summary>Un messaggio JSON-RPC (o un lotto) ricevuto via HTTP; null se non c'è niente da rispondere.</summary>
    public static async Task<string?> HandleTextAsync(string text)
    {
        JsonNode? msg;
        try { msg = JsonNode.Parse(text); }
        catch { return Error(null, -32700, "JSON non valido").ToJsonString(); }
        if (msg is JsonArray batch)
        {
            var replies = new JsonArray();
            foreach (var m in batch) if (await HandleAsync(m) is { } r) replies.Add(r);
            return replies.Count > 0 ? replies.ToJsonString() : null;
        }
        return (await HandleAsync(msg))?.ToJsonString();
    }

    /// <summary>Risposte a initialize, ping e tools/list quando il programma non è aperto (usato dal ponte).</summary>
    public static JsonNode? HandleOffline(JsonObject msg) => Handle(msg);

    static readonly HashSet<string> OpenTools = new() { "apri_progetto", "apri_geopackage", "apri_ciclozip", "apri_cicloz" };

    /// <summary>Come Handle, ma le aperture di file passano dalla finestra del programma (che è asincrona).</summary>
    static async Task<JsonNode?> HandleAsync(JsonNode? msg)
    {
        if (Live == null || msg is not JsonObject o || o["method"]?.GetValue<string>() != "tools/call") return AfterCall(msg, Handle(msg));
        string name = o["params"]?["name"]?.GetValue<string>() ?? "";
        if (!OpenTools.Contains(name)) return AfterCall(msg, Handle(msg));
        var id = o["id"]?.DeepClone();
        var args = o["params"]?["arguments"] as JsonObject ?? new JsonObject();
        JsonObject content;
        try { content = ToolResult(await LiveOpen(name, args), false); }
        catch (ToolError te) { content = ToolResult(te.Message, true); }
        catch (Exception ex) { content = ToolResult("Errore: " + ex.Message, true); }
        return Result(id, content);
    }

    static readonly HashSet<string> ReadOnlyTools = new() { "progetti_recenti", "elenco_note", "elenco_livelli", "elenco_elementi", "dettaglio_elemento", "totali", "esporta_dxf", "esporta_csv", "esporta_3d", "condividi_progetto", "salva_progetto", "elenco_gruppi", "elenco_segnaletica" };

    /// <summary>Dopo una modifica, la finestra si aggiorna e registra il passo nella cronologia (Annulla funziona).</summary>
    static JsonNode? AfterCall(JsonNode? msg, JsonNode? reply)
    {
        if (Live != null && msg?["method"]?.GetValue<string>() == "tools/call"
            && !ReadOnlyTools.Contains(msg["params"]?["name"]?.GetValue<string>() ?? "")) Live.Changed();
        return reply;
    }

    static async Task<object> LiveOpen(string name, JsonObject a)
    {
        var host = Live!;
        if (host.HasUnsavedChanges)
            throw new ToolError("Nel programma ci sono modifiche non salvate: chiedi all'utente di salvarle (o salvale con salva_progetto) prima di aprire un altro file.");
        string path = Str(a, "percorso");
        if (!File.Exists(path)) throw new ToolError("File non trovato: " + path);
        if (name == "apri_geopackage")
        {
            host.OpenGeoPackage(path);
            if (Ed.Data == null) throw new ToolError(Ed.Message);
            return new { aperto = path, sistema_di_riferimento = Ed.Data.Crs, livelli = Layers() };
        }
        if (name is "apri_ciclozip" or "apri_cicloz")
        {
            var info = ProjectPackage.ReadInfo(path);
            var pname = info?.Nome is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(path);
            var dest = ProjectPackage.FreeFolder(OptStr(a, "cartella") ?? Path.GetDirectoryName(Path.GetFullPath(path))!, pname);
            path = await Task.Run(() => ProjectPackage.Extract(path, dest));
        }
        await host.OpenProject(path);
        if (!string.Equals(host.ProjectPath, path, StringComparison.OrdinalIgnoreCase)) throw new ToolError(Ed.Message);
        return new
        {
            progetto = path, sistema_di_riferimento = Ed.Data!.Crs,
            elementi = Ed.Project.Elements.Count, fotoinserimenti = Ed.Project.Photos.Count,
            estensione = Extent(),
            elenco = Ed.Project.Elements.Select(Summary).ToList()
        };
    }

    static JsonNode? Handle(JsonNode? msg)
    {
        if (msg is not JsonObject o) return Error(null, -32600, "Richiesta non valida");
        var id = o["id"]?.DeepClone();
        string method = o["method"]?.GetValue<string>() ?? "";
        bool isNotification = id == null;
        try
        {
            switch (method)
            {
                case "initialize":
                {
                    string pv = o["params"]?["protocolVersion"]?.GetValue<string>() ?? "2025-06-18";
                    return Result(id, new JsonObject
                    {
                        ["protocolVersion"] = pv,
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                        ["serverInfo"] = new JsonObject { ["name"] = "ciclodraft", ["title"] = "CicloDraft", ["version"] = Version },
                        ["instructions"] =
                            "CicloDraft disegna piste ciclabili, marciapiedi e carreggiate su un GeoPackage. " +
                            (Live != null || LiveInstructions
                                ? "Lavori sul progetto aperto in questo momento nella finestra di CicloDraft: l'utente vede subito ogni modifica e può annullarla. Se non c'è niente di aperto, apri un progetto con apri_progetto o un GeoPackage con apri_geopackage. "
                                : "Prima apri un progetto (.ciclo) con apri_progetto, oppure un GeoPackage con apri_geopackage. ") +
                            "Le coordinate sono in metri nel sistema di riferimento del GeoPackage. " +
                            "Le modifiche restano in memoria finché non chiami salva_progetto."
                    });
                }
                case "notifications/initialized":
                case "notifications/cancelled":
                    return null;
                case "ping":
                    return Result(id, new JsonObject());
                case "tools/list":
                    return Result(id, new JsonObject { ["tools"] = ToolList() });
                case "tools/call":
                {
                    string name = o["params"]?["name"]?.GetValue<string>() ?? "";
                    var args = o["params"]?["arguments"] as JsonObject ?? new JsonObject();
                    JsonObject content;
                    try { content = ToolResult(CallTool(name, args), false); }
                    catch (ToolError te) { content = ToolResult(te.Message, true); }
                    catch (Exception ex) { content = ToolResult("Errore: " + ex.Message, true); }
                    return Result(id, content);
                }
                default:
                    return isNotification ? null : Error(id, -32601, "Metodo non disponibile: " + method);
            }
        }
        catch (Exception ex) { return isNotification ? null : Error(id, -32603, ex.Message); }
    }

    static JsonObject Result(JsonNode? id, JsonNode result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
    static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    static JsonObject ToolResult(object payload, bool isError)
    {
        string text = payload is string s ? s : JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["isError"] = isError
        };
    }

    sealed class ToolError(string message) : Exception(message);

    /// <summary>La finestra del programma, vista dal server MCP.</summary>
    public interface ILiveHost
    {
        Editor Editor { get; }
        string? ProjectPath { get; }
        bool HasUnsavedChanges { get; }
        Task OpenProject(string path);
        void OpenGeoPackage(string path);
        /// <summary>Il progetto è stato salvato dal server in questo file.</summary>
        void Saved(string path);
        /// <summary>Il progetto è stato modificato dal server.</summary>
        void Changed();
    }

    // ───────────────────────── strumenti ─────────────────────────

    static JsonObject Prop(string type, string description, JsonArray? enumValues = null)
    {
        var p = new JsonObject { ["type"] = type, ["description"] = description };
        if (enumValues != null) p["enum"] = enumValues;
        return p;
    }

    static JsonObject Tool(string name, string title, string description, JsonObject props, string[] required, bool readOnly = false, bool destructive = false)
    {
        var schema = new JsonObject { ["type"] = "object", ["properties"] = props };
        if (required.Length > 0) schema["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray());
        return new JsonObject
        {
            ["name"] = name, ["title"] = title, ["description"] = description, ["inputSchema"] = schema,
            ["annotations"] = new JsonObject { ["readOnlyHint"] = readOnly, ["destructiveHint"] = destructive }
        };
    }

    static JsonObject IdArray(string d) => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" }, ["description"] = d };

    static JsonArray TypeEnum() => new(Element.Choosable.Select(t => (JsonNode)t.ToString()).ToArray());

    static JsonArray ToolList() => new(
        Tool("apri_progetto", "Apri progetto", "Apre un progetto CicloDraft (.ciclo) con il suo GeoPackage. Restituisce un riepilogo.",
            new JsonObject
            {
                ["percorso"] = Prop("string", "Percorso del file .ciclo"),
                ["geopackage"] = Prop("string", "Percorso del GeoPackage, se non è dove lo indica il progetto (facoltativo)")
            }, new[] { "percorso" }),
        Tool("progetti_recenti", "Progetti recenti", "I progetti e i GeoPackage aperti di recente nel programma CicloDraft (il primo è l'ultimo aperto): utile per trovare il file su cui l'utente sta lavorando.",
            new JsonObject(), Array.Empty<string>(), readOnly: true),
        Tool("apri_geopackage", "Apri GeoPackage", "Inizia un progetto nuovo e vuoto su un GeoPackage (ruoli dei livelli proposti dal nome).",
            new JsonObject { ["percorso"] = Prop("string", "Percorso del file .gpkg") }, new[] { "percorso" }),
        Tool("elenco_livelli", "Livelli", "Livelli del GeoPackage aperto: nome, tipo di geometria, numero di elementi, ruolo e visibilità.",
            new JsonObject(), Array.Empty<string>(), readOnly: true),
        Tool("elenco_elementi", "Elementi", "Tutti gli elementi del progetto con tipo, modalità, larghezza, estensione, superficie e larghezze minima/massima/media.",
            new JsonObject(), Array.Empty<string>(), readOnly: true),
        Tool("dettaglio_elemento", "Dettaglio elemento", "Tutti i dati di un elemento: misure, linea (inizio e fine), variatori di sezione, strisce, stalli del parcheggio.",
            new JsonObject { ["id"] = Prop("integer", "Id dell'elemento (da elenco_elementi)") }, new[] { "id" }, readOnly: true),
        Tool("elenco_note", "Disegni e note sulla mappa",
            "I tratti disegnati a mano dall'utente con la penna e le note di testo sulla mappa: id, tipo (tratto o testo), colore, punti [E, N] (i tratti sono semplificati), lunghezza, testo. " +
            "L'utente li usa per indicare dove vuole qualcosa (es. «lungo la linea rossa voglio una ciclabile»): usa disegna_lungo_nota per trasformare un tratto in un elemento.",
            new JsonObject(), Array.Empty<string>(), readOnly: true),
        Tool("disegna_lungo_nota", "Disegna lungo un tratto",
            "Disegna un nuovo elemento usando come linea un tratto fatto a mano dall'utente (da elenco_note). modalita: «bordo» (l'elemento sta da un lato del tratto), «interasse» (il tratto è l'asse: metà per parte) o «poligono» (il tratto è il contorno chiuso).",
            new JsonObject
            {
                ["nota"] = Prop("integer", "Id del tratto (da elenco_note)"),
                ["tipo"] = Prop("string", "Tipo di elemento", TypeEnum()),
                ["modalita"] = Prop("string", "Come usare il tratto", new JsonArray("bordo", "interasse", "poligono")),
                ["larghezza"] = Prop("number", "Larghezza in metri (facoltativa: predefinita per il tipo)"),
                ["lato"] = Prop("string", "Solo per «bordo»: lato guardando il tratto dall'inizio alla fine (facoltativo)", new JsonArray("sinistra", "destra")),
                ["semplifica"] = Prop("number", "Tolleranza di semplificazione del tratto in metri (predefinita 0,5)"),
                ["aggancia"] = Prop("boolean", "Aggancia i punti a muri ed elementi vicini (predefinito: no)"),
                ["nome"] = Prop("string", "Nome (facoltativo)"),
                ["togli_nota"] = Prop("boolean", "Togli il tratto dalla mappa dopo aver disegnato l'elemento (predefinito: no)")
            }, new[] { "nota", "tipo", "modalita" }),
        Tool("aggiungi_nota", "Aggiungi nota", "Scrive una nota di testo sulla mappa (es. una spiegazione per l'utente) nel punto [E, N].",
            new JsonObject
            {
                ["testo"] = Prop("string", "Testo della nota"),
                ["punto"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" }, ["description"] = "[E, N]" },
                ["colore"] = Prop("string", "Colore", new JsonArray("rosso", "arancione", "giallo", "verde", "blu", "viola", "nero", "bianco"))
            }, new[] { "testo", "punto" }),
        Tool("elimina_nota", "Elimina nota", "Toglie dalla mappa un tratto o una nota di testo.",
            new JsonObject { ["nota"] = Prop("integer", "Id (da elenco_note)") }, new[] { "nota" }, destructive: true),
        Tool("totali", "Totali per tipo", "Superficie e lunghezza totali per tipo di elemento.",
            new JsonObject(), Array.Empty<string>(), readOnly: true),
        Tool("disegna_elemento", "Disegna elemento",
            "Disegna un nuovo elemento da una lista di punti [E, N]. modalita: «bordo» (l'elemento sta da un lato della linea), «interasse» (metà per parte) o «poligono» (contorno chiuso, almeno 3 punti).",
            new JsonObject
            {
                ["tipo"] = Prop("string", "Tipo di elemento", TypeEnum()),
                ["modalita"] = Prop("string", "Come interpretare i punti", new JsonArray("bordo", "interasse", "poligono")),
                ["punti"] = new JsonObject { ["type"] = "array", ["description"] = "Punti [E, N] in metri, nel sistema di riferimento del GeoPackage", ["items"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" }, ["minItems"] = 2, ["maxItems"] = 2 } },
                ["larghezza"] = Prop("number", "Larghezza in metri (facoltativa: predefinita per il tipo)"),
                ["lato"] = Prop("string", "Solo per «bordo»: lato dell'elemento guardando la linea dal primo all'ultimo punto (facoltativo: scelto in automatico, lontano dagli edifici)", new JsonArray("sinistra", "destra")),
                ["aggancia"] = Prop("boolean", "Aggancia i punti a muri ed elementi vicini (predefinito: no)"),
                ["nome"] = Prop("string", "Nome (facoltativo)")
            }, new[] { "tipo", "modalita", "punti" }),
        Tool("modifica_elemento", "Modifica elemento", "Cambia nome, tipo, larghezza, lato, strisce di mezzeria o stalli di un elemento. Indica solo i campi da cambiare.",
            new JsonObject
            {
                ["id"] = Prop("integer", "Id dell'elemento"),
                ["nome"] = Prop("string", "Nuovo nome"),
                ["tipo"] = Prop("string", "Nuovo tipo", TypeEnum()),
                ["larghezza"] = Prop("number", "Larghezza in metri"),
                ["inverti_lato"] = Prop("boolean", "Sposta l'elemento dall'altra parte della sua linea (solo elementi disegnati dal bordo)"),
                ["strisce"] = Prop("integer", "Numero di strisce di mezzeria; -1 = automatico"),
                ["stile_strisce"] = Prop("string", "Tipo di strisce", new JsonArray("Tratteggiata", "Continua", "DoppiaContinua")),
                ["linee_stalli"] = Prop("boolean", "Parcheggio: mostra le linee degli stalli"),
                ["altezza"] = Prop("number", "Marciapiede, aiuola o ciclopedonale: altezza sopra la strada (m)"),
                ["separata"] = Prop("boolean", "Ciclopedonale: true = bici e pedoni separati da una striscia, false = percorso misto"),
                ["senso_unico"] = Prop("boolean", "Carreggiata o corsia: true = senso unico, dall'inizio alla fine della linea"),
                ["inverti_inizio_fine"] = Prop("boolean", "Scambia inizio e fine della linea (cambia anche il verso del senso unico); l'elemento resta dov'è"),
                ["lunghezza_stalli"] = Prop("number", "Parcheggio: lunghezza dello stallo in metri"),
                ["colore_stalli"] = Prop("string", "Parcheggio: colore delle linee degli stalli", new JsonArray("Blu", "Bianco", "Giallo"))
            }, new[] { "id" }),
        Tool("aggiungi_variatore", "Aggiungi variatore di sezione",
            "Tra le progressive «inizio» e «fine» (metri lungo la linea dell'elemento) la larghezza cambia gradualmente di «variazione» metri e resta cambiata dopo la fine.",
            new JsonObject
            {
                ["id"] = Prop("integer", "Id dell'elemento"),
                ["inizio"] = Prop("number", "Progressiva di inizio (m)"),
                ["fine"] = Prop("number", "Progressiva di fine (m)"),
                ["variazione"] = Prop("number", "Variazione di larghezza in metri (positiva = allarga)")
            }, new[] { "id", "inizio", "fine", "variazione" }),
        Tool("elimina_variatore", "Elimina variatore", "Elimina un variatore di sezione di un elemento.",
            new JsonObject { ["id"] = Prop("integer", "Id dell'elemento"), ["numero"] = Prop("integer", "Numero del variatore (1 = il primo)") },
            new[] { "id", "numero" }, destructive: true),
        Tool("affianca_elemento", "Aggiungi elemento affiancato",
            "Crea un nuovo elemento accanto a quello indicato, lungo come lui e agganciato al suo contorno (destra/sinistra guardando la linea dall'inizio alla fine).",
            new JsonObject
            {
                ["id"] = Prop("integer", "Id dell'elemento di partenza"),
                ["lato"] = Prop("string", "Lato", new JsonArray("sinistra", "destra")),
                ["tipo"] = Prop("string", "Tipo del nuovo elemento (facoltativo: come quello di partenza)", TypeEnum()),
                ["larghezza"] = Prop("number", "Larghezza del nuovo elemento (facoltativa)")
            }, new[] { "id", "lato" }),
        Tool("elimina_elemento", "Elimina elemento", "Elimina un elemento dal progetto.",
            new JsonObject { ["id"] = Prop("integer", "Id dell'elemento") }, new[] { "id" }, destructive: true),
        Tool("elenco_gruppi", "Elenco gruppi", "I gruppi del progetto (versioni o tratti): id, nome, colore, visibilità, se è il gruppo corrente, elementi, posti auto e superfici per tipo. Gli elementi senza gruppo hanno gruppo 0.",
            new JsonObject(), Array.Empty<string>(), readOnly: true),
        Tool("crea_gruppo", "Crea gruppo", "Nuovo gruppo, con un colore diverso dagli altri; facoltativamente ci mette subito degli elementi. Diventa il gruppo corrente: i nuovi elementi disegnati entrano lì.",
            new JsonObject
            {
                ["nome"] = Prop("string", "Nome del gruppo (facoltativo: «Gruppo N»)"),
                ["elementi"] = IdArray("Id degli elementi da mettere nel gruppo (facoltativo)")
            }, Array.Empty<string>()),
        Tool("modifica_gruppo", "Modifica gruppo", "Rinomina un gruppo, lo sposta in un'altra posizione dell'elenco, lo mostra o lo nasconde (un gruppo nascosto non si vede, non conta nei totali e non va nelle esportazioni), lo rende corrente o mostra solo quello.",
            new JsonObject
            {
                ["id"] = Prop("integer", "Id del gruppo"),
                ["nome"] = Prop("string", "Nuovo nome"),
                ["visibile"] = Prop("boolean", "Mostra (true) o nasconde (false) il gruppo"),
                ["corrente"] = Prop("boolean", "true: i nuovi elementi entrano in questo gruppo; false: in nessun gruppo"),
                ["solo"] = Prop("boolean", "true: mostra solo questo gruppo e nasconde tutti gli altri"),
                ["posizione"] = Prop("integer", "Nuova posizione nell'elenco dei gruppi (1 = in cima)")
            }, new[] { "id" }),
        Tool("assegna_gruppo", "Assegna a gruppo", "Sposta degli elementi in un gruppo (ogni elemento sta in un solo gruppo); gruppo 0 li toglie da tutti i gruppi.",
            new JsonObject
            {
                ["gruppo"] = Prop("integer", "Id del gruppo, 0 = nessun gruppo"),
                ["elementi"] = IdArray("Id degli elementi")
            }, new[] { "gruppo", "elementi" }),
        Tool("nuova_versione_gruppo", "Nuova versione del gruppo", "Copia tutti gli elementi del gruppo (con le loro linee e gli agganci interni) in un nuovo gruppo «Nome – versione N», visibile e corrente; l'originale viene nascosto. Serve per confrontare soluzioni diverse.",
            new JsonObject { ["id"] = Prop("integer", "Id del gruppo") }, new[] { "id" }),
        Tool("elimina_gruppo", "Elimina gruppo", "Elimina il gruppo; i suoi elementi restano, senza gruppo.",
            new JsonObject { ["id"] = Prop("integer", "Id del gruppo") }, new[] { "id" }, destructive: true),
        Tool("aggiungi_segnaletica", "Aggiungi segnaletica", "Dipinge un segnale orizzontale sulla strada sotto il punto: stop (linea di arresto con la scritta STOP), freccia o strisce pedonali. Stop e frecce si mettono al centro della corsia e nel verso di marcia (senso unico, oppure si tiene la destra); le strisce pedonali attraversano tutta la strada.",
            new JsonObject
            {
                ["tipo"] = Prop("string", "Tipo di segnale", new JsonArray("Stop", "Dritto", "Destra", "DrittoDestra", "Pedonale")),
                ["punto"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" }, ["description"] = "[E, N] nel sistema di riferimento del GeoPackage" },
                ["gira"] = Prop("boolean", "true = nel verso opposto a quello proposto"),
                ["percorso"] = new JsonObject { ["type"] = "array", ["description"] = "Solo strisce pedonali: punti [E, N] del tracciato dell'attraversamento, da un lato all'altro della strada (se c'è, «punto» è ignorato)", ["items"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" } } }
            }, new[] { "tipo", "punto" }),
        Tool("elenco_segnaletica", "Elenco segnaletica", "I segnali orizzontali posati: id, tipo, posizione [E, N] e direzione di marcia (gradi, 0 = Est, antiorario).",
            new JsonObject(), Array.Empty<string>(), readOnly: true),
        Tool("elimina_segnaletica", "Elimina segnaletica", "Toglie un segnale orizzontale.",
            new JsonObject { ["id"] = Prop("integer", "Id del segnale") }, new[] { "id" }, destructive: true),
        Tool("salva_progetto", "Salva progetto", "Salva il progetto (.ciclo). Senza percorso sovrascrive il file aperto.",
            new JsonObject { ["percorso"] = Prop("string", "Percorso del file .ciclo (facoltativo)") }, Array.Empty<string>()),
        Tool("esporta_dxf", "Esporta DXF", "Esporta il progetto in DXF (R12, metri, coordinate del GeoPackage).",
            new JsonObject
            {
                ["percorso"] = Prop("string", "File .dxf da scrivere"),
                ["contesto"] = Prop("boolean", "Includi muri e livelli di sfondo (predefinito: sì)"),
                ["etichette"] = Prop("boolean", "Includi i testi con nome e misure (predefinito: sì)")
            }, new[] { "percorso" }),
        Tool("condividi_progetto", "Condividi progetto (.ciclozip)",
            "Crea un pacchetto .ciclozip (zip) con il progetto, il suo GeoPackage e i fotoinserimenti, da mandare a un'altra persona.",
            new JsonObject
            {
                ["percorso"] = Prop("string", "File .ciclozip da scrivere"),
                ["fotoinserimenti"] = Prop("boolean", "Includi le foto dei fotoinserimenti con i loro file (predefinito: sì)"),
                ["foto_senza_auto"] = Prop("boolean", "Includi le foto ripulite dalle auto (predefinito: sì)")
            }, new[] { "percorso" }),
        Tool("apri_ciclozip", "Apri pacchetto (.ciclozip)",
            "Estrae un pacchetto .ciclozip (anche il vecchio .cicloz) in una cartella nuova (con il nome del progetto) e apre il progetto che contiene.",
            new JsonObject
            {
                ["percorso"] = Prop("string", "File .ciclozip"),
                ["cartella"] = Prop("string", "Cartella in cui creare la cartella del progetto (predefinita: quella del pacchetto)")
            }, new[] { "percorso" }),
        Tool("esporta_csv", "Esporta CSV", "Esporta le misure di tutti gli elementi in CSV.",
            new JsonObject { ["percorso"] = Prop("string", "File .csv da scrivere") }, new[] { "percorso" }),
        Tool("esporta_3d", "Esporta 3D", "Esporta la scena 3D (glTF binario .glb) con edifici, progetto, segnaletica e alberi.",
            new JsonObject
            {
                ["percorso"] = Prop("string", "File .glb da scrivere"),
                ["texture"] = Prop("boolean", "Materiali realistici con texture (predefinito: sì)"),
                ["altezza_edifici"] = Prop("number", "Altezza degli edifici senza altezza nei dati (m, predefinita 10)")
            }, new[] { "percorso" })
    );

    static object CallTool(string name, JsonObject a)
    {
        switch (name)
        {
            case "apri_progetto": return OpenProject(Str(a, "percorso"), OptStr(a, "geopackage"));
            case "apri_geopackage":
            {
                var path = Str(a, "percorso");
                if (!File.Exists(path)) throw new ToolError("GeoPackage non trovato: " + path);
                var d = GpkgReader.Load(path);
                Ed.SetData(d); _projectPath = null;
                return new { aperto = path, sistema_di_riferimento = d.Crs, livelli = Layers() };
            }
            case "progetti_recenti":
                return RecentFiles.Load().OrderByDescending(r => r.Pinned).ThenByDescending(r => r.Opened)
                    .Select(r => new { percorso = r.Path, tipo = r.Kind, fissato = r.Pinned, aperto_il = r.Opened.ToString("yyyy-MM-dd HH:mm"), esiste = File.Exists(r.Path) }).ToList();
            case "elenco_note": Need(); return Notes();
            case "disegna_lungo_nota": Need(); return DrawAlongNote(a);
            case "aggiungi_nota":
            {
                Need();
                if (a["punto"] is not JsonArray pt || pt.Count < 2) throw new ToolError("punto deve essere [E, N].");
                var o = Ed.Data!.Origin;
                var n = new Annotation
                {
                    IsText = true, Text = Str(a, "testo"), Size = 16,
                    Color = ColorOf(OptStr(a, "colore") ?? "blu"),
                    Pts = new() { new V2(pt[0]!.GetValue<double>() - o.X, pt[1]!.GetValue<double>() - o.Y) }
                };
                Ed.Project.Annotations.Add(n);
                return new { id = Ed.Project.Annotations.Count, testo = n.Text };
            }
            case "elimina_nota":
            {
                Need();
                var n = NoteById(a);
                Ed.Project.Annotations.Remove(n);
                return new { eliminata = true };
            }
            case "elenco_livelli": Need(); return Layers();
            case "elenco_elementi": Need(); return Ed.Project.Elements.Select(Summary).ToList();
            case "dettaglio_elemento": Need(); return Detail(El(a));
            case "totali":
                Need();
                return Ed.Project.Elements.Where(e => e.Error == null).GroupBy(e => e.Type)
                    .Select(g => new { tipo = g.Key.ToString(), etichetta = Element.TypeLabel(g.Key), elementi = g.Count(), superficie_m2 = R(g.Sum(e => e.Metrics.Area)), lunghezza_m = R(g.Sum(e => e.Metrics.Length)) }).ToList();
            case "disegna_elemento": Need(); return Draw(a);
            case "modifica_elemento": Need(); return Modify(a);
            case "aggiungi_variatore":
            {
                Need(); var e = El(a);
                if (e.Mode != ElementMode.Offset) throw new ToolError("I variatori si usano solo sugli elementi tracciati con una larghezza.");
                double L = PL.Length(e.Guide);
                double t1 = Num(a, "inizio"), t2 = Num(a, "fine"), dv = Num(a, "variazione");
                if (t1 < 0 || t1 > L || t2 < 0 || t2 > L) throw new ToolError($"Le progressive devono stare tra 0 e {L:0.00} m.");
                if (Math.Abs(t2 - t1) < 0.2) throw new ToolError("Inizio e fine devono distare almeno 20 cm.");
                e.Variators.Add(new SectionVariator { T1 = t1, T2 = t2, Delta = Math.Round(dv, 3) });
                Ed.Project.Regenerate();
                return Detail(e);
            }
            case "elimina_variatore":
            {
                Need(); var e = El(a); int n = (int)Num(a, "numero");
                if (n < 1 || n > e.Variators.Count) throw new ToolError($"L'elemento ha {e.Variators.Count} variatori.");
                e.Variators.RemoveAt(n - 1); Ed.Project.Regenerate();
                return Detail(e);
            }
            case "affianca_elemento":
            {
                Need(); var e = El(a);
                Ed.Selected = e; Ed.Mode = Mode.Idle;
                if (!Ed.CanAddAlongside) throw new ToolError("Si può affiancare solo a un elemento tracciato con una larghezza, senza errori.");
                string lato = Str(a, "lato");
                int before = Ed.Project.Elements.Count;
                Ed.AddAlongside(lato == "sinistra");
                if (Ed.Project.Elements.Count == before || Ed.Selected is not { } ne) throw new ToolError(Ed.Message);
                if (OptStr(a, "tipo") is { } tp) Ed.SetSelectedType(ParseType(tp));
                if (OptNum(a, "larghezza") is { } w) Ed.SetSelectedWidth(w);
                return new { messaggio = Ed.Message, elemento = Detail(ne) };
            }
            case "elimina_elemento":
            {
                Need(); var e = El(a);
                Ed.Selected = e; Ed.Mode = Mode.Idle;
                int before = Ed.Project.Elements.Count;
                Ed.DeleteSelected();
                if (Ed.Project.Elements.Count == before) throw new ToolError(Ed.Message);
                return new { eliminato = e.Name, elementi_rimasti = Ed.Project.Elements.Count };
            }
            case "condividi_progetto":
            {
                Need(); var path = Str(a, "percorso");
                if (!path.EndsWith(ProjectPackage.Ext, StringComparison.OrdinalIgnoreCase)) path += ProjectPackage.Ext;
                var o = new PackageOptions { Photos = OptBool(a, "fotoinserimenti") ?? true };
                o.CleanPhotos = o.Photos && (OptBool(a, "foto_senza_auto") ?? true);
                var pname = _projectPath != null ? Path.GetFileNameWithoutExtension(_projectPath) : Path.GetFileNameWithoutExtension(path);
                var r = ProjectPackage.Create(path, Ed.Project, Ed.Data!, pname, o);
                return new { pacchetto = path, contenuto = r };
            }
            case "apri_ciclozip":
            case "apri_cicloz":
            {
                var path = Str(a, "percorso");
                if (!File.Exists(path)) throw new ToolError("Pacchetto non trovato: " + path);
                var info = ProjectPackage.ReadInfo(path);
                var pname = info?.Nome is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(path);
                var dest = ProjectPackage.FreeFolder(OptStr(a, "cartella") ?? Path.GetDirectoryName(Path.GetFullPath(path))!, pname);
                var ciclo = ProjectPackage.Extract(path, dest);
                return OpenProject(ciclo, null);
            }
            case "elenco_gruppi": Need(); return Groups();
            case "crea_gruppo":
            {
                Need();
                var els = OptIds(a, "elementi").Select(ElById).ToList();
                var g = Ed.NewGroupEmpty();
                if (OptStr(a, "nome") is { } nm) Ed.RenameGroup(g, nm);
                foreach (var e in els) e.Group = g.Id;
                Ed.Project.Regenerate(); Ed.NotifyAll();
                return GroupInfo(g);
            }
            case "modifica_gruppo":
            {
                Need(); var g = Grp(a);
                if (OptStr(a, "nome") is { } nm) Ed.RenameGroup(g, nm);
                if (OptBool(a, "visibile") is { } v) Ed.SetGroupVisible(g, v);
                if (OptBool(a, "solo") == true) Ed.SoloGroup(g);
                if (OptNum(a, "posizione") is { } pos) Ed.MoveGroup(g, (int)pos - 1);
                if (OptBool(a, "corrente") is { } c) Ed.CurrentGroup = c ? g.Id : (Ed.CurrentGroup == g.Id ? 0 : Ed.CurrentGroup);
                return GroupInfo(g);
            }
            case "assegna_gruppo":
            {
                Need();
                int gid = (int)Num(a, "gruppo");
                var g = gid == 0 ? null : Ed.FindGroup(gid) ?? throw new ToolError($"Gruppo {gid} inesistente.");
                var els = OptIds(a, "elementi").Select(ElById).ToList();
                if (els.Count == 0) throw new ToolError("Indica almeno un elemento.");
                foreach (var e in els) e.Group = gid;
                if (g is { Visible: false }) g.Visible = true;
                if (Ed.Selected is { } s && !Ed.Project.IsShown(s)) Ed.Selected = null;
                Ed.Project.Regenerate(); Ed.NotifyAll();
                return new { gruppo = g?.Name ?? "nessuno", spostati = els.Select(e => e.Name).ToList() };
            }
            case "nuova_versione_gruppo":
            {
                Need(); var g = Grp(a);
                if (!Ed.Project.Elements.Any(e => e.Group == g.Id)) throw new ToolError($"«{g.Name}» non ha elementi da copiare.");
                var ng = Ed.DuplicateGroup(g);
                return new { originale_nascosto = g.Name, nuova_versione = GroupInfo(ng) };
            }
            case "elimina_gruppo":
            {
                Need(); var g = Grp(a);
                int n = Ed.Project.Elements.Count(e => e.Group == g.Id);
                Ed.DeleteGroup(g);
                return new { eliminato = g.Name, elementi_rimasti_senza_gruppo = n };
            }
            case "aggiungi_segnaletica":
            {
                Need();
                var kind = Enum.Parse<MarkingKind>(Str(a, "tipo"), true);
                var pt = a["punto"] as JsonArray ?? throw new ToolError("Manca il parametro «punto».");
                var o = Ed.Data!.Origin;
                var w = new V2(pt[0]!.GetValue<double>() - o.X, pt[1]!.GetValue<double>() - o.Y);
                Ed.StartMarking(kind);
                if (kind == MarkingKind.Pedonale && a["percorso"] is JsonArray path && path.Count >= 2)
                {
                    foreach (var q in path) if (q is JsonArray qa && qa.Count >= 2) Ed.CrossPts.Add(new V2(qa[0]!.GetValue<double>() - o.X, qa[1]!.GetValue<double>() - o.Y));
                    Ed.FinishCrossing();
                }
                else Ed.PlaceMarkingAt(w);
                var m = Ed.SelectedMarking!;
                if (OptBool(a, "gira") == true) Ed.RotateMarking(180);
                return MarkingInfo(m);
            }
            case "elenco_segnaletica": Need(); return Ed.Project.Markings.Select(MarkingInfo).ToList();
            case "elimina_segnaletica":
            {
                Need();
                int id = (int)Num(a, "id");
                var m = Ed.Project.Markings.FirstOrDefault(x => x.Id == id) ?? throw new ToolError($"Segnale {id} inesistente.");
                Ed.SelectMarking(m); Ed.DeleteMarking();
                return new { eliminato = id };
            }
            case "salva_progetto":
            {
                Need();
                var path = OptStr(a, "percorso") ?? _projectPath ?? throw new ToolError("Indica il percorso del file .ciclo.");
                ProjectFile.Save(path, Ed.Project, Ed.Data);
                _projectPath = path;
                return new { salvato = path, elementi = Ed.Project.Elements.Count };
            }
            case "esporta_dxf":
            {
                Need(); var path = Str(a, "percorso");
                DxfWriter.Write(path, Ed.Project, Ed.Data, OptBool(a, "contesto") ?? true, OptBool(a, "etichette") ?? true);
                return new { esportato = path, dimensione_byte = new FileInfo(path).Length };
            }
            case "esporta_csv":
            {
                Need(); var path = Str(a, "percorso");
                CsvWriter.Write(path, Ed.Project);
                return new { esportato = path, righe = Ed.Project.Elements.Count };
            }
            case "esporta_3d":
            {
                Need(); var path = Str(a, "percorso");
                var o = new Export3DOptions { Textures = OptBool(a, "texture") ?? true, DefaultBuildingHeight = OptNum(a, "altezza_edifici") ?? 10 };
                var r = Export3D.Write(path, Ed.Project, Ed.Data, o);
                return new { esportato = r.Path, triangoli = r.Triangles, elementi = r.Elements, edifici = r.Buildings, alberi = r.Trees, dimensione_byte = r.Bytes };
            }
            default: throw new ToolError("Strumento sconosciuto: " + name);
        }
    }

    // ───────────────────────── operazioni ─────────────────────────

    static object OpenProject(string path, string? gpkgOverride)
    {
        if (!File.Exists(path)) throw new ToolError("Progetto non trovato: " + path);
        var dto = ProjectFile.Read(path);
        var gp = gpkgOverride ?? dto.GpkgPath;
        if (gp != null && !Path.IsPathRooted(gp)) gp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ProjectFile.LocalRel(gp));
        if (gp == null || !File.Exists(gp))
        {
            var alt = gp != null ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ProjectFile.AnyFileName(gp)) : null;
            if (alt != null && File.Exists(alt)) gp = alt;
            else throw new ToolError($"Il GeoPackage del progetto non è stato trovato ({dto.GpkgPath}). Indicalo con il parametro «geopackage».");
        }
        V2? origin = dto.Origin is { Length: 2 } o ? new V2(o[0], o[1]) : null;
        var d = GpkgReader.Load(gp, origin);
        foreach (var l in d.Layers)
        {
            if (dto.LayerRoles.TryGetValue(l.Name, out var r)) l.Role = r;
            l.Visible = !dto.HiddenLayers.Contains(l.Name);
        }
        var proj = ProjectFile.ToProject(dto, d.Origin);
        ProjectFile.LoadPhotos(dto, proj, path, d.Origin);
        Ed.SetData(d, proj);
        _projectPath = path;
        return new
        {
            progetto = path, geopackage = gp, sistema_di_riferimento = d.Crs,
            elementi = proj.Elements.Count, fotoinserimenti = proj.Photos.Count,
            estensione = Extent(),
            elenco = proj.Elements.Select(Summary).ToList()
        };
    }

    static readonly (string name, string hex)[] NoteColors =
    {
        ("rosso", "#E53935"), ("arancione", "#FB8C00"), ("giallo", "#FDD835"), ("verde", "#43A047"),
        ("blu", "#1E88E5"), ("viola", "#8E24AA"), ("nero", "#212121"), ("bianco", "#FFFFFF")
    };
    static string ColorOf(string name) => NoteColors.FirstOrDefault(c => c.name == name.Trim().ToLowerInvariant()).hex ?? "#1E88E5";
    static string ColorName(string hex) => NoteColors.FirstOrDefault(c => string.Equals(c.hex, hex, StringComparison.OrdinalIgnoreCase)).name ?? hex;

    static Annotation NoteById(JsonObject a)
    {
        int id = (int)(OptNum(a, "nota") ?? 0);
        if (id < 1 || id > Ed.Project.Annotations.Count) throw new ToolError($"Nota {id} inesistente: le note vanno da 1 a {Ed.Project.Annotations.Count}.");
        return Ed.Project.Annotations[id - 1];
    }

    static object Notes()
    {
        var o = Ed.Data!.Origin;
        double R(double v) => Math.Round(v, 2);
        return Ed.Project.Annotations.Select((n, i) =>
        {
            var pts = n.IsText ? n.Pts : PL.Simplify(n.Pts, 0.5);
            // elementi vicini al tratto (entro 5 m), per capire dove sta
            var near = Ed.Project.Shown.Where(e => e.Polygon.Count >= 3 && pts.Any(p => PL.PointInRing(e.Polygon, p) || PL.Project(new List<V2>(e.Polygon) { e.Polygon[0] }, p).Distance < 5))
                .Select(e => e.Name).Take(8).ToList();
            return new
            {
                id = i + 1,
                tipo = n.IsText ? "testo" : "tratto",
                colore = ColorName(n.Color),
                testo = n.IsText ? n.Text : null,
                lunghezza_m = n.IsText ? (double?)null : R(PL.Length(n.Pts)),
                chiuso = !n.IsText && n.Pts.Count > 2 && V2.Dist(n.Pts[0], n.Pts[^1]) < Math.Max(1.5, PL.Length(n.Pts) * 0.05),
                punti = pts.Select(p => new[] { R(p.X + o.X), R(p.Y + o.Y) }).ToList(),
                vicino_a = near
            };
        }).ToList();
    }

    static object DrawAlongNote(JsonObject a)
    {
        var n = NoteById(a);
        if (n.IsText) throw new ToolError("Quella nota è un testo, non un tratto.");
        var pts = PL.Simplify(n.Pts, Math.Max(0.05, OptNum(a, "semplifica") ?? 0.5));
        bool poly = OptStr(a, "modalita") == "poligono";
        if (poly && pts.Count > 3 && V2.Dist(pts[0], pts[^1]) < 2) pts.RemoveAt(pts.Count - 1);
        if (pts.Count < 2) throw new ToolError("Il tratto è troppo corto.");
        var o = Ed.Data!.Origin;
        var args = (JsonObject)a.DeepClone();
        args.Remove("nota"); args.Remove("semplifica"); args.Remove("togli_nota");
        args["punti"] = new JsonArray(pts.Select(p => (JsonNode)new JsonArray(p.X + o.X, p.Y + o.Y)).ToArray());
        var res = Draw(args);
        if (OptBool(a, "togli_nota") == true) Ed.Project.Annotations.Remove(n);
        return res;
    }

    static object Draw(JsonObject a)
    {
        var t = ParseType(Str(a, "tipo"));
        string mode = Str(a, "modalita");
        if (a["punti"] is not JsonArray pts || pts.Count < 2) throw new ToolError("Servono almeno due punti.");
        bool poly = mode == "poligono", centered = mode == "interasse";
        if (!poly && !centered && mode != "bordo") throw new ToolError("modalita deve essere «bordo», «interasse» o «poligono».");
        if (poly && pts.Count < 3) throw new ToolError("Un poligono richiede almeno tre punti.");
        var origin = Ed.Data!.Origin;
        bool snap = OptBool(a, "aggancia") ?? false;
        bool oldSnap = Ed.SnapOn, oldFollow = Ed.FollowOn;
        Ed.SnapOn = snap; Ed.FollowOn = snap;
        try
        {
            Ed.Mode = Mode.Idle;
            Ed.StartDrawElement(t, centered, poly);
            foreach (var p in pts)
            {
                if (p is not JsonArray xy || xy.Count < 2) throw new ToolError("Ogni punto è [E, N].");
                Ed.TraceClick(new V2(xy[0]!.GetValue<double>() - origin.X, xy[1]!.GetValue<double>() - origin.Y), 0.5);
            }
            Ed.TraceFinish();
            // un poligono chiuso si salva subito
            if (poly && Ed.Mode == Mode.Idle && Ed.Selected is { Mode: ElementMode.Polygon } pe)
            {
                if (OptStr(a, "nome") is { } pn && pn.Trim().Length > 0) pe.Name = pn.Trim();
                return new { messaggio = Ed.Message, elemento = Detail(pe) };
            }
            if (Ed.Mode != Mode.SetWidth) { var msg = Ed.Message; Ed.TraceCancel(); throw new ToolError(msg); }
            if (OptNum(a, "larghezza") is { } w) Ed.SetDraftWidth(w);
            if (!poly && !centered && OptStr(a, "lato") is { } side)
            {
                int want = side == "sinistra" ? 1 : -1;
                if (Ed.DraftSide != want) Ed.FlipDraftSide();
            }
            Ed.BuildPreview();
            Ed.Commit();
            if (Ed.Selected is not { } e || Ed.Mode != Mode.Idle) { var msg = Ed.Message; Ed.CancelDraft(false); throw new ToolError(msg); }
            if (OptStr(a, "nome") is { } nm && nm.Trim().Length > 0) e.Name = nm.Trim();
            return new { messaggio = Ed.Message, elemento = Detail(e) };
        }
        finally { Ed.SnapOn = oldSnap; Ed.FollowOn = oldFollow; }
    }

    static object Modify(JsonObject a)
    {
        var e = El(a);
        Ed.Selected = e; Ed.Mode = Mode.Idle;
        if (OptStr(a, "nome") is { } nm && nm.Trim().Length > 0) e.Name = nm.Trim();
        if (OptStr(a, "tipo") is { } tp) Ed.SetSelectedType(ParseType(tp));
        if (OptNum(a, "larghezza") is { } w)
        {
            if (e.Mode != ElementMode.Offset) throw new ToolError("La larghezza si cambia solo sugli elementi tracciati.");
            Ed.SetSelectedWidth(w);
        }
        if (OptBool(a, "inverti_lato") == true)
        {
            if (e.Centered || e.Mode != ElementMode.Offset) throw new ToolError("Il lato si inverte solo sugli elementi disegnati dal bordo.");
            Ed.FlipSelected();
        }
        if (OptNum(a, "strisce") is { } n || OptStr(a, "stile_strisce") is not null)
        {
            if (!e.SupportsDividers) throw new ToolError("Questo tipo di elemento non ha strisce di mezzeria.");
            int count = OptNum(a, "strisce") is { } c ? (int)c : e.Dividers;
            var style = OptStr(a, "stile_strisce") is { } st ? Enum.Parse<DividerStyle>(st, true) : e.DividerStyle;
            Ed.SetSelectedDividers(count, style);
        }
        if (OptBool(a, "linee_stalli") is not null || OptNum(a, "lunghezza_stalli") is not null || OptStr(a, "colore_stalli") is not null)
        {
            if (!e.IsParking) throw new ToolError("Gli stalli valgono solo per i parcheggi.");
            StallColor? sc = OptStr(a, "colore_stalli") is { } cs ? (Enum.TryParse<StallColor>(cs, true, out var cv) ? cv : throw new ToolError("colore_stalli: Blu, Bianco o Giallo.")) : null;
            Ed.SetSelectedStalls(OptBool(a, "linee_stalli") ?? e.StallLines, OptNum(a, "lunghezza_stalli") ?? e.StallLength, sc);
        }
        if (OptBool(a, "separata") is { } sepv)
        {
            if (e.Type != ElementType.Ciclopedonale) throw new ToolError("«separata» vale solo per i ciclopedonali.");
            Ed.SetSelectedSeparated(sepv);
        }
        if (OptBool(a, "inverti_inizio_fine") == true)
        {
            if (e.Mode == ElementMode.Polygon) throw new ToolError("Inizio e fine si invertono solo sugli elementi tracciati.");
            Ed.ReverseSelected();
        }
        if (OptBool(a, "senso_unico") is { } ow)
        {
            if (!e.SupportsOneWay) throw new ToolError("Il senso unico vale per carreggiate e corsie tracciate.");
            Ed.SetSelectedOneWay(ow);
        }
        if (OptNum(a, "altezza") is { } hgt)
        {
            if (!e.HasHeight) throw new ToolError("L'altezza vale solo per marciapiedi, aiuole e ciclopedonali.");
            Ed.SetSelectedHeight(hgt);
        }
        Ed.Project.Regenerate();
        return Detail(e);
    }

    // ───────────────────────── descrizioni ─────────────────────────

    static object Layers() => Ed.Data!.Layers.Select(l => new
    {
        nome = l.Name, geometria = l.GeomType, elementi = l.FeatureCount,
        ruolo = ((LayerRole)l.Role).ToString(), visibile = l.Visible
    }).ToList();

    static object Extent()
    {
        var b = Ed.Extent(); var o = Ed.Data!.Origin;
        return new { min_e = R(b.MinX + o.X), min_n = R(b.MinY + o.Y), max_e = R(b.MaxX + o.X), max_n = R(b.MaxY + o.Y) };
    }

    static ElementGroup Grp(JsonObject a)
    {
        int id = (int)Num(a, "id");
        return Ed.FindGroup(id) ?? throw new ToolError($"Gruppo {id} inesistente: gli id sono in elenco_gruppi.");
    }

    static Element ElById(int id) => Ed.Project.Find(id) ?? throw new ToolError($"Elemento {id} inesistente.");

    static List<int> OptIds(JsonObject a, string k) =>
        a[k] is JsonArray arr ? arr.Select(n => n is JsonValue v && v.TryGetValue<double>(out var d) ? (int)d : throw new ToolError($"«{k}» deve contenere id numerici.")).ToList() : new();

    static object MarkingInfo(RoadMarking m)
    {
        var o = Ed.Data!.Origin;
        return new { id = m.Id, tipo = m.Kind.ToString(), descrizione = RoadMarking.Label(m.Kind), punto = new[] { R(m.Pos.X + o.X), R(m.Pos.Y + o.Y) }, direzione_gradi = R(m.Angle * 180 / Math.PI), larghezza_m = R(m.Width) };
    }

    static object GroupInfo(ElementGroup g)
    {
        var els = Ed.Project.Elements.Where(e => e.Group == g.Id).ToList();
        return new
        {
            id = g.Id, nome = g.Name, colore = g.Color, visibile = g.Visible, corrente = Ed.CurrentGroup == g.Id,
            elementi = els.Select(e => new { id = e.Id, nome = e.Name, tipo = e.Type.ToString() }).ToList(),
            posti_auto = els.Where(e => e.IsParking && e.Error == null).Sum(e => e.StallCount),
            superfici_m2 = els.Where(e => e.Error == null).GroupBy(e => e.Type.ToString()).ToDictionary(x => x.Key, x => R(x.Sum(e => e.Metrics.Area)))
        };
    }

    static object Groups() => new
    {
        gruppi = Ed.Project.Groups.Select(GroupInfo).ToList(),
        senza_gruppo = Ed.Project.Elements.Where(e => e.Group == 0).Select(e => new { id = e.Id, nome = e.Name, tipo = e.Type.ToString() }).ToList()
    };

    static object Summary(Element e) => new
    {
        id = e.Id, nome = e.Name, tipo = e.Type.ToString(), modalita = ModeName(e),
        gruppo = e.Group, nome_gruppo = Ed.FindGroup(e.Group)?.Name, senso_unico = e.IsOneWay ? true : (bool?)null,
        larghezza_m = e.Mode == ElementMode.Offset ? R(e.Width) : (double?)null,
        estensione_m = R(e.Metrics.Length), superficie_m2 = R(e.Metrics.Area),
        larghezza_min_m = R(e.Metrics.WMin), larghezza_max_m = R(e.Metrics.WMax), larghezza_media_m = R(e.Metrics.WMean),
        variatori = e.Variators.Count, errore = e.Error
    };

    static object Detail(Element e)
    {
        var o = Ed.Data!.Origin;
        double[]? P(V2 v) => new[] { R(v.X + o.X), R(v.Y + o.Y) };
        return new
        {
            id = e.Id, nome = e.Name, tipo = e.Type.ToString(), etichetta = Element.TypeLabel(e.Type), modalita = ModeName(e),
            larghezza_m = e.Mode == ElementMode.Offset ? R(e.Width) : (double?)null,
            lato = e.Mode == ElementMode.Offset && !e.Centered ? (e.Side > 0 ? "sinistra" : "destra") : null,
            linea = e.Guide.Count >= 2 ? new { inizio = P(e.Guide[0]), fine = P(e.Guide[^1]), lunghezza_m = R(PL.Length(e.Guide)) } : null,
            misure = new
            {
                estensione_m = R(e.Metrics.Length), superficie_m2 = R(e.Metrics.Area),
                larghezza_min_m = R(e.Metrics.WMin), larghezza_max_m = R(e.Metrics.WMax), larghezza_media_m = R(e.Metrics.WMean)
            },
            variatori = e.Variators.Select((v, i) => new
            {
                numero = i + 1, inizio_m = R(v.T1), fine_m = R(v.T2), variazione_m = R(v.Delta),
                larghezza_prima_m = R(Ed.VariatorWidths(e, i).before), larghezza_dopo_m = R(Ed.VariatorWidths(e, i).after)
            }).ToList(),
            strisce = e.SupportsDividers ? new { numero = e.EffectiveDividers, automatico = e.Dividers < 0, stile = e.DividerStyle.ToString() } : null,
            stalli = e.IsParking ? new { linee = e.StallLines, lunghezza_m = R(e.StallLength), colore = e.StallColor.ToString() } : null,
            altezza_m = e.HasHeight ? R(e.Height) : (double?)null,
            ciclopedonale = e.Type == ElementType.Ciclopedonale ? (e.Separated ? "separata" : "mista") : null,
            errore = e.Error
        };
    }

    static string ModeName(Element e) => e.Mode switch
    {
        ElementMode.Polygon => "poligono",
        ElementMode.Fill => "riempimento",
        _ => e.Centered ? "interasse" : "bordo"
    };

    // ───────────────────────── argomenti ─────────────────────────

    static void Need() { if (Ed.Data == null) throw new ToolError("Nessun progetto aperto: usa prima apri_progetto o apri_geopackage."); }

    static Element El(JsonObject a)
    {
        int id = (int)Num(a, "id");
        return Ed.Project.Find(id) ?? throw new ToolError($"Nessun elemento con id {id}.");
    }

    static ElementType ParseType(string s) =>
        Enum.TryParse<ElementType>(s, true, out var t) ? (t == ElementType.CorsiaDoppia ? ElementType.Carreggiata : t)
        : Enum.GetValues<ElementType>().FirstOrDefault(x => string.Equals(Element.TypeLabel(x), s, StringComparison.OrdinalIgnoreCase)) is var f && string.Equals(Element.TypeLabel(f), s, StringComparison.OrdinalIgnoreCase) ? f
        : throw new ToolError($"Tipo sconosciuto «{s}». Tipi: {string.Join(", ", Element.Choosable)}.");

    static string Str(JsonObject a, string k) => OptStr(a, k) ?? throw new ToolError($"Manca il parametro «{k}».");
    static string? OptStr(JsonObject a, string k) => a[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double Num(JsonObject a, string k) => OptNum(a, k) ?? throw new ToolError($"Manca il parametro «{k}».");
    static double? OptNum(JsonObject a, string k)
    {
        if (a[k] is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<string>(out var s) && double.TryParse(s.Replace(',', '.'), NumberStyles.Float, Inv, out d)) return d;
        return null;
    }
    static bool? OptBool(JsonObject a, string k) => a[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    static double R(double v) => Math.Round(v, 3);
}
