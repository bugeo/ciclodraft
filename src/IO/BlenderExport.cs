using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CicloDraft.Model;

namespace CicloDraft.IO;

/// <summary>
/// Esportazione per Blender: una cartella con la scena (GLB), persone e veicoli (PLY con i colori), un'impostazione
/// (JSON) e uno script che in Blender importa tutto, mette la stessa inquadratura della vista 3D, il sole, il cielo, Cycles
/// e salva <c>scena.blend</c>. «Apri in Blender.bat» apre Blender con lo script; «Renderizza.bat» fa il render senza aprirlo.
/// </summary>
public static class BlenderExport
{
    public record Camera(double X, double Y, double Z, double Fx, double Fy, double Fz, double FovDeg, int Width, int Height);

    public static void Write(string dir, Project project, GpkgData data, Export3DOptions o, (float[] P, uint[] C)? users, Camera cam)
    {
        Directory.CreateDirectory(dir);
        // una scena.blend di un'esportazione precedente verrebbe aperta al posto di quella nuova
        foreach (var old in new[] { "scena.blend", "scena.blend1", "persone_veicoli.ply" })
            try { File.Delete(Path.Combine(dir, old)); } catch { }
        o.Sun = false;
        Export3D.Write(Path.Combine(dir, "scena.glb"), project, data, o);
        if (users is { } u && u.C.Length > 0) WritePly(Path.Combine(dir, "persone_veicoli.ply"), u.P, u.C);
        WriteConfig(dir, cam, cam.Width, 256);
        File.WriteAllText(Path.Combine(dir, "scena.py"), Script, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "Apri in Blender.bat"), Bat(false), Encoding.ASCII);
        File.WriteAllText(Path.Combine(dir, "Renderizza.bat"), Bat(true), Encoding.ASCII);
        File.WriteAllText(Path.Combine(dir, "LEGGIMI.txt"), Readme, new UTF8Encoding(true));
    }

    /// <summary>
    /// Impostazioni lette dallo script (inquadratura, dimensione, campioni): si riscrivono senza rifare la scena quando
    /// si cambia solo la dimensione o la qualità del render.
    /// </summary>
    public static void WriteConfig(string dir, Camera cam, int width, int samples)
    {
        int height = Math.Max(16, (int)Math.Round(width * (double)cam.Height / Math.Max(1, cam.Width)));
        var cfg = new JsonObject
        {
            ["camera"] = new JsonObject
            {
                ["posizione"] = new JsonArray(cam.X, cam.Y, cam.Z),
                ["direzione"] = new JsonArray(cam.Fx, cam.Fy, cam.Fz),
                ["fov_verticale"] = cam.FovDeg
            },
            ["risoluzione"] = new JsonArray(width, height),
            ["sole"] = new JsonArray(-0.45, -0.55, 0.75),
            ["campioni"] = samples
        };
        File.WriteAllText(Path.Combine(dir, "scena.json"), cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Triangoli con il colore di ciascuno (PLY binario: Blender legge i colori dei vertici).</summary>
    static void WritePly(string path, float[] P, uint[] C)
    {
        int nt = C.Length;
        using var fs = File.Create(path);
        var head = $"ply\nformat binary_little_endian 1.0\ncomment CicloDraft: persone e veicoli\nelement vertex {nt * 3}\nproperty float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nelement face {nt}\nproperty list uchar int vertex_indices\nend_header\n";
        fs.Write(Encoding.ASCII.GetBytes(head));
        using var w = new BinaryWriter(fs);
        for (int t = 0; t < nt; t++)
        {
            uint c = C[t];
            byte Up(uint ch) => (byte)Math.Min(255, (int)(ch * 1.15));   // il colore della vista è già ombreggiato
            for (int k = 0; k < 3; k++)
            {
                w.Write(P[9 * t + 3 * k]); w.Write(P[9 * t + 3 * k + 1]); w.Write(P[9 * t + 3 * k + 2]);
                w.Write(Up(c & 255)); w.Write(Up((c >> 8) & 255)); w.Write(Up((c >> 16) & 255));
            }
        }
        for (int t = 0; t < nt; t++) { w.Write((byte)3); w.Write(3 * t); w.Write(3 * t + 1); w.Write(3 * t + 2); }
    }

    /// <summary>Blender installato su questo computer (il più recente), se si trova.</summary>
    public static string? FindBlender()
    {
        var cands = new List<string>();
        if (AppSettings.Load().BlenderPath is { Length: > 0 } saved) cands.Add(saved);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                {
                    if (string.IsNullOrEmpty(pf)) continue;
                    var bf = Path.Combine(pf, "Blender Foundation");
                    if (Directory.Exists(bf))
                        foreach (var d in Directory.GetDirectories(bf, "Blender*").OrderByDescending(VersionOf))
                            cands.Add(Path.Combine(d, "blender.exe"));
                    cands.Add(Path.Combine(pf, "Steam", "steamapps", "common", "Blender", "blender.exe"));
                }
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                cands.Add(Path.Combine(local, "Programs", "Blender Foundation", "Blender", "blender.exe"));
            }
            else if (OperatingSystem.IsMacOS()) cands.Add("/Applications/Blender.app/Contents/MacOS/Blender");
            else { cands.Add("/usr/bin/blender"); cands.Add("/snap/bin/blender"); }
        }
        catch { }
        return cands.FirstOrDefault(File.Exists);
    }

    static Version VersionOf(string dir)
    {
        var s = new string(Path.GetFileName(dir).SkipWhile(c => !char.IsDigit(c)).ToArray());
        return Version.TryParse(s, out var v) ? v : new Version(0, 0);
    }

    static string Bat(bool render) => $"""
        @echo off
        rem CicloDraft: {(render ? "render della scena senza aprire Blender (l'immagine e' render.png)" : "apre Blender con la scena pronta (poi F12 per il render)")}
        setlocal enabledelayedexpansion
        set "B="
        for /d %%D in ("%ProgramFiles%\Blender Foundation\Blender*") do if exist "%%D\blender.exe" set "B=%%D\blender.exe"
        if not defined B if exist "%ProgramFiles(x86)%\Steam\steamapps\common\Blender\blender.exe" set "B=%ProgramFiles(x86)%\Steam\steamapps\common\Blender\blender.exe"
        if not defined B (
          echo Blender non trovato. Installalo da https://www.blender.org oppure apri Blender e,
          echo nella scheda Scripting, apri ed esegui scena.py di questa cartella.
          pause
          exit /b 1
        )
        cd /d "%~dp0"
        if exist "scena.blend" (
          {(render ? "\"!B!\" -b \"scena.blend\" --python-expr \"import bpy,os;bpy.ops.render.render();bpy.data.images['Render Result'].save_render(os.path.join(os.path.dirname(bpy.data.filepath),'render.png'))\"" : "start \"\" \"!B!\" \"scena.blend\"")}
        ) else (
          {(render ? "\"!B!\" -b --python \"scena.py\" -- --render" : "start \"\" \"!B!\" --python \"scena.py\"")}
        )
        {(render ? "echo.\r\necho Fatto: render.png e' in questa cartella.\r\npause" : "")}
        """.Replace("\n", "\r\n");

    const string Readme = """
        Scena di CicloDraft per Blender (versione 3.6 o successiva)

        - Doppio clic su «Apri in Blender.bat»: Blender si apre con la scena già pronta (stessa inquadratura della vista 3D,
          sole, cielo, Cycles). Premi F12 per il render. La prima volta lo script salva anche scena.blend in questa cartella:
          le volte successive puoi aprire direttamente quello.
        - Doppio clic su «Renderizza.bat»: fa il render senza aprire Blender e salva render.png qui.
        - Senza i .bat (o su Mac): apri Blender, scheda Scripting, Apri → scena.py → Esegui.

        Per cambiare la qualità: in Blender, Proprietà di render → Campionamento (predefinito 256 campioni, con il filtro
        del rumore). Il render usa la scheda video se Blender la trova, altrimenti il processore.
        File: scena.glb (scena), persone_veicoli.ply (persone e veicoli, se c'erano), scena.json (inquadratura e impostazioni).
        """;

    /// <summary>Script per Blender: importa, inquadra, illumina, imposta Cycles e salva scena.blend.</summary>
    const string Script = """
        # CicloDraft -> Blender: prepara la scena per il render (Blender 3.6 o successivo)
        import bpy, os, sys, json, math, traceback
        from mathutils import Vector

        def log(msg):
            print("CicloDraft: " + msg)

        def step(name, fn):
            # ogni parte è indipendente: se una non riesce, le altre vanno avanti (l'errore resta nella console)
            try:
                fn()
                log(name + " ok")
            except Exception:
                log(name + " NON riuscito:")
                traceback.print_exc()

        d = os.path.dirname(os.path.abspath(__file__)) if "__file__" in dir() and __file__ else os.path.dirname(bpy.data.filepath)
        cfg = json.load(open(os.path.join(d, "scena.json"), encoding="utf-8"))
        scene = bpy.context.scene
        scenes = [scene] + [x for x in bpy.data.scenes if x != scene]

        # scena vuota (senza toccare le preferenze di Blender)
        for ob in list(bpy.data.objects):
            bpy.data.objects.remove(ob, do_unlink=True)
        for coll in (bpy.data.meshes, bpy.data.cameras, bpy.data.lights, bpy.data.materials):
            for x in list(coll):
                if x.users == 0:
                    coll.remove(x)

        # inquadratura della vista 3D: per prima, così il render ha sempre la sua camera
        c = cfg["camera"]
        cam_data = bpy.data.cameras.new("Inquadratura")
        cam_data.sensor_fit = "VERTICAL"
        cam_data.angle = math.radians(c["fov_verticale"])
        cam_data.clip_start = 0.1
        cam_data.clip_end = 5000
        cam = bpy.data.objects.new("Inquadratura", cam_data)
        cam.location = Vector(c["posizione"])
        cam.rotation_euler = Vector(c["direzione"]).to_track_quat("-Z", "Y").to_euler()
        w, h = cfg["risoluzione"]
        for sc in scenes:
            if cam.name not in sc.collection.objects:
                sc.collection.objects.link(cam)
            sc.camera = cam
            sc.render.resolution_x = w
            sc.render.resolution_y = h
            sc.render.resolution_percentage = 100
        log("camera ok")

        # scena (GLB: Blender la mette con Z in alto, X a est, Y a nord, come CicloDraft)
        def import_glb():
            before = set(bpy.data.objects)
            bpy.ops.import_scene.gltf(filepath=os.path.join(d, "scena.glb"))
            for ob in set(bpy.data.objects) - before:
                if ob.type in ("CAMERA", "LIGHT"):
                    bpy.data.objects.remove(ob, do_unlink=True)
        step("scena.glb", import_glb)

        # persone e veicoli, con i loro colori
        def import_ply():
            ply = os.path.join(d, "persone_veicoli.ply")
            if not os.path.exists(ply):
                return
            before = set(bpy.data.objects)
            if hasattr(bpy.ops.wm, "ply_import"):
                bpy.ops.wm.ply_import(filepath=ply)
            else:
                bpy.ops.import_mesh.ply(filepath=ply)
            for ob in set(bpy.data.objects) - before:
                if ob.type != "MESH":
                    continue
                ob.name = "Persone e veicoli"
                me = ob.data
                attr = None
                if hasattr(me, "color_attributes") and len(me.color_attributes):
                    attr = me.color_attributes[0].name
                elif hasattr(me, "vertex_colors") and len(me.vertex_colors):
                    attr = me.vertex_colors[0].name
                mat = bpy.data.materials.new("Persone e veicoli")
                try:
                    mat.use_nodes = True
                except Exception:
                    pass
                bsdf = mat.node_tree.nodes.get("Principled BSDF") if mat.node_tree else None
                if attr and bsdf:
                    node = mat.node_tree.nodes.new("ShaderNodeVertexColor")
                    node.layer_name = attr
                    mat.node_tree.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
                    bsdf.inputs["Roughness"].default_value = 0.55
                me.materials.clear()
                me.materials.append(mat)
        step("persone e veicoli", import_ply)

        # sole (da sud-ovest, alto) e cielo
        s = Vector(cfg["sole"]).normalized()
        def sun():
            sun_data = bpy.data.lights.new("Sole", "SUN")
            sun_data.energy = 4.5
            sun_data.angle = math.radians(0.8)
            sun_data.color = (1.0, 0.95, 0.88)
            ob = bpy.data.objects.new("Sole", sun_data)
            for sc in scenes:
                sc.collection.objects.link(ob)
            ob.rotation_euler = (-s).to_track_quat("-Z", "Y").to_euler()
        step("sole", sun)

        def sky():
            world = bpy.data.worlds.new("Cielo")
            for sc in scenes:
                sc.world = world
            try:
                world.use_nodes = True
            except Exception:
                pass
            nt = world.node_tree
            bg = nt.nodes.get("Background")
            if bg is None:
                bg = nt.nodes.new("ShaderNodeBackground")
                out = nt.nodes.get("World Output") or nt.nodes.new("ShaderNodeOutputWorld")
                nt.links.new(bg.outputs["Background"], out.inputs["Surface"])
            bg.inputs["Color"].default_value = (0.55, 0.68, 0.88, 1)
            bg.inputs["Strength"].default_value = 0.8
            sk = nt.nodes.new("ShaderNodeTexSky")
            types = [t.identifier for t in sk.bl_rna.properties["sky_type"].enum_items]
            for t in ("NISHITA", "MULTIPLE_SCATTERING", "SINGLE_SCATTERING", "HOSEK_WILKIE"):
                if t in types:
                    sk.sky_type = t
                    break
            if hasattr(sk, "sun_disc"):
                sk.sun_disc = False
            if hasattr(sk, "sun_elevation"):
                sk.sun_elevation = math.asin(s.z)
                sk.sun_rotation = math.atan2(s.x, s.y)
            if hasattr(sk, "sun_direction"):
                sk.sun_direction = s
            nt.links.new(sk.outputs["Color"], bg.inputs["Color"])
            bg.inputs["Strength"].default_value = 0.35
        step("cielo", sky)

        # Cycles, filtro del rumore, resa da pellicola
        def cycles():
            for sc in scenes:
                sc.render.engine = "CYCLES"
                sc.cycles.samples = int(cfg.get("campioni", 256))
                sc.cycles.use_denoising = True
                sc.render.image_settings.file_format = "PNG"
                sc.render.filepath = os.path.join(d, "render.png")
        step("Cycles", cycles)

        def colors():
            vs = scene.view_settings
            for vt in ("AgX", "Filmic"):
                try:
                    vs.view_transform = vt
                    break
                except TypeError:
                    pass
            try:
                vs.look = "AgX - Medium High Contrast" if vs.view_transform == "AgX" else "Medium High Contrast"
            except TypeError:
                pass
        step("colori", colors)

        def gpu():
            prefs = bpy.context.preferences.addons["cycles"].preferences
            for kind in ("OPTIX", "CUDA", "HIP", "ONEAPI", "METAL"):
                try:
                    prefs.compute_device_type = kind
                except TypeError:
                    continue
                prefs.get_devices()
                devs = [x for x in prefs.devices if x.type == kind]
                if devs:
                    for x in devs:
                        x.use = True
                    for sc in scenes:
                        sc.cycles.device = "GPU"
                    log("scheda video: " + kind)
                    return
            log("scheda video non trovata: render col processore")
        step("scheda video", gpu)

        # la vista 3D di Blender guarda dalla camera
        def view():
            for win in bpy.context.window_manager.windows:
                for area in win.screen.areas:
                    if area.type == "VIEW_3D":
                        area.spaces[0].region_3d.view_perspective = "CAMERA"
        step("vista dalla camera", view)

        step("salvataggio scena.blend", lambda: bpy.ops.wm.save_as_mainfile(filepath=os.path.join(d, "scena.blend")))

        if "--render" in sys.argv:
            log("render: inizio")
            sys.stdout.flush()
            bpy.ops.render.render(write_still=True)
            log("render: fatto")
        """;
}
