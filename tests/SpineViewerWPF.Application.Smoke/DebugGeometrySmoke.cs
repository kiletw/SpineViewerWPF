using System.Text.Json.Nodes;
using SpineViewerWPF.Application;

// TASK-079: preview scenes report bone joints and tips on every Runtime line.
static class DebugGeometrySmoke
{
    private static readonly string[] Lines =
    [
        "v21_08", "v21_25", "v31_07", "v32", "v34_02", "v35_51", "v36_32", "v36_39",
        "v36_53", "v37_94", "v38_95", "v40_31", "v40", "v41", "v42", "v43"
    ];

    public static void Run(AssetService service, string temporaryRoot)
    {
        var root = Path.Combine(temporaryRoot, "debug-geometry");
        var fixtures = Path.Combine(Directory.GetCurrentDirectory(), "tests", "fixtures");
        foreach (var line in Lines)
        {
            var directory = Path.Combine(root, line);
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(Path.Combine(fixtures, line + "-minimal")))
                File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
            var path = Path.Combine(directory, "minimal.json");

            // The sprite bone points up (rotation 90) with length 10 and "move"
            // translates it from x = 0 to 8, so mid-animation the joint is (x, 0)
            // inside that range and the tip is (x, 10).
            var json = JsonNode.Parse(File.ReadAllText(path))!;
            var sprite = json["bones"]!.AsArray().Single(bone => (string?)bone!["name"] == "sprite")!;
            sprite["length"] = 10;
            sprite["rotation"] = 90;
            json.AsObject().Remove("physics"); // 4.2/4.3 fixtures put Physics on the sprite bone
            File.WriteAllText(path, json.ToJsonString());

            using var session = service.OpenRenderSession(path, null, null).Session;
            var scene = session.RenderScene("move", 0.5f, false, ["default"]);
            var bones = scene.Bones;
            Check(bones is { Count: 2 } && bones[0].Name == "root" && bones[1].Name == "sprite",
                $"{line}: bones were not reported in skeleton order ({bones?.Count.ToString() ?? "null"}).");
            var root0 = bones![0];
            var bone = bones[1];
            Check(Near(root0.X, 0) && Near(root0.Y, 0) && Near(root0.TipX, 0) && Near(root0.TipY, 0),
                $"{line}: the zero-length root bone was at ({root0.X}, {root0.Y}) -> ({root0.TipX}, {root0.TipY}).");
            Check(bone.X > 1 && bone.X < 7 && Near(bone.Y, 0) && Near(bone.TipX, bone.X) && Near(bone.TipY, 10),
                $"{line}: the sprite bone was at ({bone.X}, {bone.Y}) -> ({bone.TipX}, {bone.TipY}).");
            // The square attachment is centered on its bone, in the same space as the bones.
            var vertices = scene.DrawCommands.Single().Vertices;
            Check(Math.Abs(vertices.Average(vertex => vertex.X) - bone.X) < 1e-3 && Math.Abs(vertices.Average(vertex => vertex.Y) - bone.Y) < 1e-3,
                $"{line}: bones and draw commands were not in the same space.");
        }
        Console.WriteLine($"TASK-079: bone geometry passed on {Lines.Length} Runtime lines.");
    }

    private static bool Near(float value, float expected) => Math.Abs(value - expected) < 1e-3f;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
