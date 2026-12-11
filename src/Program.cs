using Avalonia;

namespace CicloCAD;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // collegamento MCP su stdin/stdout verso il programma aperto (gli strumenti lavorano sulla finestra)
        if (args.Length > 0 && args[0] == "--mcp") return CicloCAD.IO.McpBridge.Run();
        // server MCP a sé stante, senza interfaccia grafica: lavora sui file
        if (args.Length > 0 && args[0] == "--mcp-solo") return CicloCAD.IO.McpServer.Run();
        if (args.Length > 0 && args[0] == "--photo-test") return SelfTest.RunPhoto(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--project-polys")
        {
            var dto = CicloCAD.IO.ProjectFile.Read(args[2]);
            var d = CicloCAD.IO.GpkgReader.Load(args[1], new CicloCAD.Geometry.V2(dto.Origin![0], dto.Origin[1]));
            var pr = CicloCAD.IO.ProjectFile.ToProject(dto, d.Origin);
            var polys = pr.Elements.Where(e => e.Polygon.Count >= 3).Select(e => e.Polygon.Select(v => new[] { v.X + d.Origin.X, v.Y + d.Origin.Y }).ToList()).ToList();
            File.WriteAllText(args[3], System.Text.Json.JsonSerializer.Serialize(polys));
            return 0;
        }
        if (args.Length > 0 && args[0] == "--layers")
        {
            var d = CicloCAD.IO.GpkgReader.Load(args[1]);
            foreach (var l in d.Layers) System.Console.WriteLine($"{l.Name} | {(CicloCAD.IO.LayerRole)l.Role} | {l.FeatureCount}");
            return 0;
        }
        if (args.Length > 0 && args[0] == "--textures")
        {
            Directory.CreateDirectory(args[1]);
            void W(string n, CicloCAD.IO.Tex t) => File.WriteAllBytes(Path.Combine(args[1], n + ".png"), t.Png());
            W("asfalto", CicloCAD.IO.TextureFactory.Asphalt()); W("pietra", CicloCAD.IO.TextureFactory.StoneSlabs("#BFB8AA", 3));
            W("granito", CicloCAD.IO.TextureFactory.Granite()); W("resina", CicloCAD.IO.TextureFactory.Resin("#B5462F", 4));
            W("vernice", CicloCAD.IO.TextureFactory.Paint()); W("erba", CicloCAD.IO.TextureFactory.Grass()); W("coppi", CicloCAD.IO.TextureFactory.RoofTiles());
            W("bici", CicloCAD.IO.TextureFactory.BikeSymbol());
            for (int i = 0; i < 2; i++) { W($"piano_{i}", CicloCAD.IO.TextureFactory.FacadeFloor(CicloCAD.IO.TextureFactory.Palettes[i], i)); W($"terra_{i}", CicloCAD.IO.TextureFactory.FacadeGround(CicloCAD.IO.TextureFactory.Palettes[i], i)); }
            W("terra_2", CicloCAD.IO.TextureFactory.FacadeGround(CicloCAD.IO.TextureFactory.Palettes[2], 2));
            return 0;
        }
        if (args.Length > 0 && args[0] == "--export3d-test") return SelfTest.RunExport3D(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--clip-test") return SelfTest.RunClip(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--selftest-disegno") return SelfTest.RunDraw(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--selftest-anello") return SelfTest.RunRing(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--selftest-curve") return SelfTest.RunCurve(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run(args.Skip(1).ToArray());
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
