using System.Text.Json.Nodes;
using SpineViewerWPF.Application;
using SpineViewerWPF.Core;
using SpineViewerWPF.Wpf;

// TASK-083: several skins on one layer, merged in order.
static class SkinCombinationSmoke
{
    private static readonly string[] Lines =
    [
        "v21_08", "v21_25", "v31_07", "v32", "v34_02", "v35_51", "v36_32", "v36_39",
        "v36_53", "v37_94", "v38_95", "v40_31", "v40", "v41", "v42", "v43"
    ];

    public static void Run(AssetService service, string temporaryRoot)
    {
        foreach (var line in Lines)
        {
            var directory = Path.Combine(temporaryRoot, "skins", line);
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Directory.GetCurrentDirectory(), "tests", "fixtures", line + "-minimal")))
                File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
            var path = Path.Combine(directory, "minimal.json");
            var skinBones = WriteSkins(path, path);

            using var session = service.OpenRenderSession(path, null, null).Session;
            PreviewSceneFrame Scene(params string[] skins) => session.RenderScene("move", 0, false, skins);
            Check(Slots(Scene("default")) == "sprite", $"{line}: the default skin showed {Slots(Scene("default"))}.");
            Check(Slots(Scene("red")) == "sprite,hat", $"{line}: one skin showed {Slots(Scene("red"))}.");
            var both = Scene("red", "blue");
            Check(Slots(both) == "sprite,hat,cape" && Near(X(both, "hat"), 20) && Near(X(both, "cape"), -20), $"{line}: two skins showed {Slots(both)}.");
            Check(Near(X(Scene("red", "alt"), "hat"), 40) && Near(X(Scene("alt", "red"), "hat"), 20), $"{line}: the later skin did not win.");
            Check(Slots(Scene("default", "blue")) == "sprite,cape", $"{line}: a skin did not combine with the default skin.");
            Check(Slots(Scene("default")) == "sprite", $"{line}: a combination stayed after returning to one skin.");
            if (skinBones)
                Check(both.Bones!.Any(bone => bone.Name == "capeBone") && Scene("red").Bones!.All(bone => bone.Name != "capeBone"),
                    $"{line}: skin bones did not follow the combination.");
            try
            {
                Scene("red", "missing");
                throw new InvalidOperationException($"{line}: an unknown skin was accepted.");
            }
            catch (ArgumentException)
            {
            }
            Check(Slots(Scene("red", "blue")) == "sprite,hat,cape", $"{line}: an unknown skin broke the session.");
        }
        Console.WriteLine($"TASK-083: skin combinations passed on {Lines.Length} Runtime lines.");
    }

    public static async Task RunShellAsync(AssetService service, ViewerProjectStore store, AnimationExportRequest sequenceRequest, string temporaryRoot)
    {
        var root = Path.Combine(temporaryRoot, "skins-shell");
        Directory.CreateDirectory(root);
        var skeleton = Path.Combine(root, "hero.json");
        var atlas = Path.Combine(root, "hero.atlas");
        WriteSkins(sequenceRequest.SkeletonPath, skeleton);
        File.Copy(sequenceRequest.AtlasPath!, atlas);
        File.Copy(Path.Combine(Path.GetDirectoryName(sequenceRequest.AtlasPath!)!, "png.png"), Path.Combine(root, "png.png"));
        var other = Path.Combine(root, "other.json");
        File.Copy(skeleton, other);
        File.Copy(atlas, Path.Combine(root, "other.atlas"));
        var project = Path.Combine(root, "hero" + ViewerProjectStore.Extension);
        var output = Path.Combine(root, "out");

        ShellViewModel Open() => new(
            WorkspaceState.Empty, true, store, _ => project, service,
            confirmDiscardChanges: () => true,
            chooseExportPath: () => Path.Combine(output, "clip.png"),
            userSettings: UserSettingsStore.InMemory());
        using var shell = Open();
        shell.SetViewportSize(128, 128);
        await shell.OpenAssetAsync(skeleton);
        shell.IsPlaying = false;
        var layer = shell.SelectedSceneLayer!;
        Check(layer.CanCombineSkins && !layer.HasExtraSkins && layer.ExtraSkinsLabel == "+" && layer.ToDocument().ExtraSkins is null, "A new layer had extra skins.");
        SkinOptionViewModel Option(string name) => layer.SkinOptions.Single(option => option.Name == name);
        Check(Option("default").IsIncluded && !Option("default").CanToggle, "The main skin could be unchecked.");

        // Check order is merge order; every change is one Undo step.
        Option("red").IsIncluded = true;
        Option("blue").IsIncluded = true;
        Check(layer.AppliedSkins.SequenceEqual(["default", "red", "blue"]) && layer.ExtraSkinsLabel == "+2" && shell.IsDirty, $"Checking skins applied {layer.AppliedSkinsLabel}.");
        await PreviewShows(shell, service, skeleton, atlas, ["default", "red", "blue"]);
        shell.UndoCommand.Execute(null);
        Check(layer.AppliedSkins.SequenceEqual(["default", "red"]) && !Option("blue").IsIncluded, "Undo did not remove the last skin.");
        shell.RedoCommand.Execute(null);
        Check(layer.AppliedSkins.SequenceEqual(["default", "red", "blue"]), "Redo did not restore the skin.");
        layer.SelectedSkin = "red";
        Check(layer.AppliedSkins.SequenceEqual(["red", "blue"]), "An extra skin chosen as the main skin was kept twice.");
        shell.UndoCommand.Execute(null);
        Check(layer.AppliedSkins.SequenceEqual(["default", "red", "blue"]), "Undo did not restore the main skin.");
        layer.Animation = "rise";
        shell.UndoCommand.Execute(null);
        Check(layer.Animation == "move", "Undo did not restore the animation.");
        layer.SkinFilter = "BL";
        Check(layer.FilteredSkinOptions.Single().Name == "blue", "The skin filter did not match.");
        layer.SkinFilter = "";

        // Export, sidecar, and a second session keep the combination.
        shell.ExportSizeMode = "Fixed size";
        shell.ExportWidth = shell.ExportHeight = 128;
        shell.ExportFramesPerSecond = 1;
        shell.ExportCommand.Execute(null);
        for (var attempt = 0; attempt < 1000 && shell.IsExporting; attempt++) await Task.Delay(10);
        var exported = File.ReadAllBytes(Path.Combine(output, "clip-0000.png"));
        byte[] Expected(string name, params string[] skins)
        {
            var result = service.Export(sequenceRequest with
            {
                SkeletonPath = skeleton, AtlasPath = atlas, Animation = "move", DurationSeconds = 1, StartSeconds = 0, FramesPerSecond = 1,
                Width = 128, Height = 128, Framing = null, SceneLayers = null, Skins = skins, OutputDirectory = Path.Combine(root, "expected"), FilePrefix = name, Overwrite = true
            });
            return File.ReadAllBytes(result.OutputPaths[0]);
        }
        Check(exported.SequenceEqual(Expected("all", "default", "red", "blue")) && !exported.SequenceEqual(Expected("one", "default")),
            $"The export did not use the combined skins: {shell.LastAction}");
        shell.SaveCommand.Execute(null);
        Check(!shell.IsDirty && store.Load(project).SceneLayers![0].ExtraSkins!.SequenceEqual(["red", "blue"]), $"The sidecar did not store the skins: {shell.LastAction}");
        using (var reopened = Open())
        {
            reopened.SetViewportSize(128, 128);
            await reopened.OpenProjectAsync(project);
            Check(reopened.SelectedSceneLayer!.AppliedSkins.SequenceEqual(["default", "red", "blue"]) && !reopened.IsDirty, "Opening the project lost the skins.");
        }

        // A project written before TASK-083, and one naming a skin the asset lost.
        var json = JsonNode.Parse(File.ReadAllText(project))!;
        json["sceneLayers"]![0]!["extraSkins"] = new JsonArray("gone", "blue");
        File.WriteAllText(project, json.ToJsonString());
        using (var changed = Open())
        {
            await changed.OpenProjectAsync(project);
            Check(changed.SelectedSceneLayer!.AppliedSkins.SequenceEqual(["default", "blue"]), "A missing extra skin was not dropped.");
        }
        json["sceneLayers"]![0]!.AsObject().Remove("extraSkins");
        File.WriteAllText(project, json.ToJsonString());
        using (var old = Open())
        {
            await old.OpenProjectAsync(project);
            Check(old.SelectedSceneLayer!.AppliedSkins.SequenceEqual(["default"]), "An older project did not open with one skin.");
        }

        // Copy appearance to another layer, then reopen the first asset.
        await shell.AddLayerPathsAsync([other]);
        shell.SelectedSceneLayer = shell.SceneLayers[0];
        shell.CopyAppearanceParametersCommand.Execute(null);
        shell.SelectedSceneLayer = shell.SceneLayers[1];
        shell.PasteLayerParametersCommand.Execute(null);
        Check(shell.SceneLayers[1].AppliedSkins.SequenceEqual(["default", "red", "blue"]), "Copying appearance did not copy the skins.");
        shell.ClearExtraSkinsCommand.Execute(null);
        Check(!shell.SceneLayers[1].HasExtraSkins && shell.SceneLayers[0].HasExtraSkins, "Clear did not act on the selected layer only.");
        await shell.OpenAssetAsync(other);
        await shell.OpenAssetAsync(skeleton);
        Check(shell.SelectedSceneLayer!.AppliedSkins.SequenceEqual(["default", "red", "blue"]), "Reopening the asset did not remember its skins.");

        // An asset whose default skin is empty fits when its first skin shows.
        var empty = Path.Combine(root, "empty.json");
        var emptyJson = JsonNode.Parse(File.ReadAllText(skeleton))!;
        emptyJson["slots"]!.AsArray()[0]!.AsObject().Remove("attachment");
        File.WriteAllText(empty, emptyJson.ToJsonString());
        File.Copy(atlas, Path.Combine(root, "empty.atlas"));
        shell.ShowBones = false;
        await shell.OpenAssetAsync(empty);
        shell.IsPlaying = false;
        for (var attempt = 0; attempt < 500 && shell.SelectedSceneLayer!.PreviewScene is null; attempt++) await Task.Delay(10);
        Check(shell.ViewportPanX == 0, "An empty asset moved the view.");
        shell.SelectedSceneLayer!.SelectedSkin = "alt";
        for (var attempt = 0; attempt < 500 && shell.ViewportPanX == 0; attempt++) await Task.Delay(10);
        Check(shell.ViewportPanX < -30, $"The first visible skin was not fitted (pan {shell.ViewportPanX}).");
        var pan = shell.ViewportPanX;
        shell.SelectedSceneLayer.SelectedSkin = "red";
        await Task.Delay(300);
        Check(shell.ViewportPanX == pan, "A later skin change moved the view.");
        Console.WriteLine("TASK-083: shell skin combinations passed.");
    }

    // The CPU preview equals a direct render with the same skins.
    private static async Task PreviewShows(ShellViewModel shell, AssetService service, string skeleton, string atlas, string[] skins)
    {
        using var session = service.OpenRenderSession(skeleton, atlas, null).Session;
        var slots = Slots(session.RenderScene("move", 0, false, skins));
        for (var attempt = 0; attempt < 500; attempt++)
        {
            if (shell.SelectedSceneLayer!.PreviewScene is { } scene && Slots(scene) == slots) return;
            shell.ShowBones = true; // the CPU preview publishes scenes while debug geometry is on
            await Task.Delay(10);
        }
        throw new InvalidOperationException($"The preview did not show {slots}.");
    }

    // Adds slots "hat" and "cape" and the skins red (hat at 20), alt (hat at 40),
    // and blue (cape at -20). Returns whether the format has skin bones (3.8+).
    private static bool WriteSkins(string source, string target)
    {
        var json = JsonNode.Parse(File.ReadAllText(source))!.AsObject();
        json.Remove("physics");
        json.Remove("constraints");
        var modern = json["skins"] is JsonArray;
        var slots = json["slots"]!.AsArray();
        var region = (string)slots[0]!["attachment"]!;
        if (modern) json["bones"]!.AsArray().Add(JsonNode.Parse("""{ "name": "capeBone", "parent": "root", "skin": true }"""));
        slots.Add(JsonNode.Parse("""{ "name": "hat", "bone": "root", "attachment": "hat" }"""));
        slots.Add(JsonNode.Parse($$"""{ "name": "cape", "bone": "{{(modern ? "capeBone" : "root")}}", "attachment": "cape" }"""));
        foreach (var (name, slot, x) in new[] { ("red", "hat", 20), ("alt", "hat", 40), ("blue", "cape", -20) })
        {
            // Versions differ in which key names the atlas region, so set both.
            var attachments = JsonNode.Parse($$$"""{ "{{{slot}}}": { "{{{slot}}}": { "name": "{{{region}}}", "path": "{{{region}}}", "x": {{{x}}}, "width": 8, "height": 8 } } }""")!;
            if (!modern)
            {
                json["skins"]![name] = attachments;
                continue;
            }
            var skin = new JsonObject { ["name"] = name, ["attachments"] = attachments };
            if (name == "blue") skin["bones"] = new JsonArray("capeBone");
            json["skins"]!.AsArray().Add(skin);
        }
        json["animations"]!["rise"] = JsonNode.Parse("""{"bones":{"sprite":{"translate":[{"time":0},{"time":1,"y":8}]}}}""");
        File.WriteAllText(target, json.ToJsonString());
        return modern;
    }

    private static string Slots(PreviewSceneFrame scene) => string.Join(',', scene.DrawCommands.Select(command => command.SlotName));

    private static float X(PreviewSceneFrame scene, string slot) =>
        scene.DrawCommands.Single(command => command.SlotName == slot).Vertices.Average(vertex => vertex.X);

    private static bool Near(float value, float expected) => Math.Abs(value - expected) < 1e-3f;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
