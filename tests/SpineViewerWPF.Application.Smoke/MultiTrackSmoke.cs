using System.Text.Json.Nodes;
using SpineViewerWPF.Application;
using SpineViewerWPF.Core;
using SpineViewerWPF.Wpf;

// TASK-084: animations played over a layer's main animation.
static class MultiTrackSmoke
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
            var directory = Path.Combine(temporaryRoot, "tracks", line);
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Directory.GetCurrentDirectory(), "tests", "fixtures", line + "-minimal")))
                File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
            var path = Path.Combine(directory, "minimal.json");
            WriteAnimations(path, path);
            var opened = service.OpenRenderSession(path, null, null);
            using var session = opened.Session;

            PreviewSceneFrame Scene(float time, AnimationMix? mix, params AnimationTrackDocument[] tracks) =>
                session.RenderScene("move", time, false, ["default"], mix: mix, extraTracks: tracks);
            float X(PreviewSceneFrame scene) => scene.DrawCommands[0].Vertices.Average(vertex => vertex.X);
            var size = Size(session.RenderScene("move", 0.5f, false, ["default"]));
            float Grown(PreviewSceneFrame scene) => Size(scene) / size;
            void Is(float value, float expected, string what) =>
                Check(Math.Abs(value - expected) < 0.01f, $"{line}: {what} was {value:0.###}, expected {expected:0.###}.");
            AnimationTrackDocument grow = new("grow"), still = new("still");

            // "grow" scales 1 to 3 over 2 s, over "move", which slides for 1 s.
            Check(Math.Abs(opened.Inspection.DurationOf("move", [grow]) - 2) < 1e-4 && Math.Abs(opened.Inspection.DurationOf("grow", [still]) - 2) < 1e-4
                  && Math.Abs(opened.Inspection.DurationOf("move") - 1) < 1e-4 && opened.Inspection.DurationOf("", [grow]) == 0,
                $"{line}: the timeline was not as long as the longest track.");
            Is(Grown(Scene(0.5f, null, grow)), 1.5f, "the size with a second track");
            Is(Grown(Scene(0.5f, null, grow with { Alpha = 0.5 })), 1.25f, "the size at half strength");
            Is(Grown(Scene(0.5f, null, grow with { Alpha = 0 })), 1, "the size at zero strength");
            Is(Grown(Scene(2, null, grow)), 3, "the size at the end of the longest track");
            Is(Grown(Scene(0.5f, null, grow, still)), 2, "the size with a later pose track");
            Is(Grown(Scene(0.5f, null, still, grow)), 1.5f, "the size with an earlier pose track");
            Is(Grown(session.RenderScene("grow", 1.5f, false, ["default"], extraTracks: [new("move")])), 2.5f, "the size under a shorter track");

            // The 4.2/4.3 fixtures put Physics on the sliding bone, so only there the
            // position depends on its history.
            if (line is not ("v42" or "v43"))
            {
                Is(X(Scene(0.5f, null, grow)), X(Scene(0.5f, null)), "the position under a second track");
                Is(X(Scene(1.5f, null, grow)), X(Scene(0.5f, null)), "the position of a looping main animation");
                Is(X(Scene(1.5f, null)), X(Scene(1, null)), "the position held without extra tracks");
                Is(X(Scene(1, null, still)), X(Scene(1, null)), "the position at the end of the main animation");
            }

            // A main-track mix leaves the extra tracks at the request time.
            Is(Grown(Scene(0.5f, new AnimationMix("move", 0.75f, 1, 0.25f), grow)), 1.5f, "the size during a mix");
            Is(Grown(Scene(1.5f, new AnimationMix("move", 0.2f, 1, 0.25f), grow)), 2.5f, "the size during a later mix");
            Is(Grown(session.RenderScene("move", 0.5f, false, ["default"], physicsWarmupLoops: 1, extraTracks: [grow])), 1.5f, "the size after warm-up");

            var camera = new RenderCamera(0, 0, 1);
            var plain = session.RenderFrame("move", 0.5f, 64, 64, false, ["default"], camera: camera).Bgra32;
            Check(plain.SequenceEqual(session.RenderFrame("move", 0.5f, 64, 64, false, ["default"], camera: camera, extraTracks: []).Bgra32)
                  && !plain.SequenceEqual(session.RenderFrame("move", 0.5f, 64, 64, false, ["default"], camera: camera, extraTracks: [grow]).Bgra32),
                $"{line}: the CPU frame did not follow the extra tracks.");
            Throws<InvalidDataException>(() => Scene(0, null, new AnimationTrackDocument("missing")), line);
            Throws<ArgumentException>(() => Scene(0, null, new AnimationTrackDocument(" ")), line);
            Throws<ArgumentException>(() => Scene(0, null, grow with { Alpha = 1.5 }), line);
            Throws<ArgumentException>(() => Scene(0, null, Enumerable.Repeat(grow, AssetService.MaxExtraTracks + 1).ToArray()), line);
            Is(Grown(Scene(0.5f, null)), 1, "the size after removing the tracks");
        }
        Console.WriteLine($"TASK-084: extra tracks passed on {Lines.Length} Runtime lines.");
    }

    public static async Task RunShellAsync(AssetService service, ViewerProjectStore store, AnimationExportRequest sequenceRequest, string temporaryRoot)
    {
        var root = Path.Combine(temporaryRoot, "tracks-shell");
        var output = Path.Combine(root, "out");
        Directory.CreateDirectory(output);
        var skeleton = Path.Combine(root, "hero.json");
        var atlas = Path.Combine(root, "hero.atlas");
        WriteAnimations(sequenceRequest.SkeletonPath, skeleton);
        File.Copy(sequenceRequest.AtlasPath!, atlas);
        File.Copy(Path.Combine(Path.GetDirectoryName(sequenceRequest.AtlasPath!)!, "png.png"), Path.Combine(root, "png.png"));
        var other = Path.Combine(root, "other.json");
        File.Copy(skeleton, other);
        File.Copy(atlas, Path.Combine(root, "other.atlas"));
        var project = Path.Combine(root, "hero" + ViewerProjectStore.Extension);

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
        layer.Animation = "move";
        Check(layer.CanAddTrack && layer.ExtraTrackRows.Count == 0 && layer.ToDocument().ExtraTracks is null && Near(shell.Duration, 1), "A new layer had extra tracks.");

        // Every change is one Undo step; the timeline follows the longest track.
        shell.AddTrackCommand.Execute(null);
        var row = layer.ExtraTrackRows.Single();
        Check(row is { Number: 1, Alpha: 1 } && row.Animation != "move" && shell.IsDirty, $"The new track played {row.Animation}.");
        row.Animation = "grow";
        row.Alpha = 4;
        Check(row.Alpha == 1, "Track strength was not limited to 1.");
        row.Alpha = 0.5;
        Check(layer.ExtraTracks is [{ Animation: "grow", Alpha: 0.5 }] && Near(shell.Duration, 2) && ReferenceEquals(row, layer.ExtraTrackRows[0]), "Editing a track did not apply.");
        shell.UndoCommand.Execute(null);
        Check(layer.ExtraTracks is [{ Animation: "grow", Alpha: 1 }] && row.Alpha == 1, "Undo did not restore the strength.");
        shell.RedoCommand.Execute(null);
        row.Animation = "missing";
        Check(row.Animation == "grow", "A track took an unknown animation.");

        // "move" has an event at 0.5 s and loops once under the 2 s track.
        Check(shell.TimelineEventMarkers.Select(marker => marker.Fraction).SequenceEqual([0.25, 0.75]), "A looping track did not repeat its events.");
        shell.ReportCrossedEvent(1.4, 1.6, false);
        Check(shell.PlaybackEventLabel == "step", "A repeated event was not reported.");
        shell.MixDuration = 0.4;
        shell.IsPlaying = true;
        shell.Position = 1.5;
        layer.Animation = "still";
        Check(shell.MixFor(layer) is { FromAnimation: "move", FromTimeSeconds: > 0.4f and < 0.7f }, "A mix did not start inside the looping animation.");
        shell.IsPlaying = false;
        layer.Animation = "move";

        // Export equals a direct export with the same tracks, over the full timeline.
        shell.ExportSizeMode = "Fixed size";
        shell.ExportWidth = shell.ExportHeight = 128;
        shell.ExportFramesPerSecond = 2;
        shell.ExportCommand.Execute(null);
        for (var attempt = 0; attempt < 1000 && shell.IsExporting; attempt++) await Task.Delay(10);
        var exported = Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(File.ReadAllBytes).ToArray();
        var request = sequenceRequest with
        {
            SkeletonPath = skeleton, AtlasPath = atlas, Animation = "move", DurationSeconds = 2, StartSeconds = 0, FramesPerSecond = 2,
            Width = 128, Height = 128, Framing = null, SceneLayers = null, Skins = ["default"], OutputDirectory = Path.Combine(root, "expected"),
            FilePrefix = "tracks", Overwrite = true, ExtraTracks = [new("grow", 0.5)]
        };
        var expected = service.Export(request).OutputPaths.Select(File.ReadAllBytes).ToArray();
        Check(exported.Length == 5 && exported.Zip(expected).All(pair => pair.First.SequenceEqual(pair.Second)), $"The export had {exported.Length} frames: {shell.LastAction}");
        // A scene export clamps each layer to its own timeline, not to its main animation.
        var scene = service.Export(request with { FilePrefix = "scene", ExtraTracks = null, SceneLayers = [layer.ToDocument()] }).OutputPaths.Select(File.ReadAllBytes).ToArray();
        Check(scene.Zip(expected).All(pair => pair.First.SequenceEqual(pair.Second)), "A scene export did not match the single-layer export.");
        var batch = service.ExportBatch(new AnimationBatchExportRequest(request, ["move", "still"]), Path.Combine(root, "batch", "all.png"), null);
        Check(batch.All(item => item.FrameCount == 5), "A batch export did not cover the longest track.");

        // Sidecar: stored, restored, optional, and filtered.
        shell.SaveCommand.Execute(null);
        Check(!shell.IsDirty && store.Load(project).SceneLayers![0].ExtraTracks is [{ Animation: "grow", Alpha: 0.5 }], $"The sidecar did not store the track: {shell.LastAction}");
        async Task<IReadOnlyList<AnimationTrackDocument>> Reopened(Action<JsonObject> edit)
        {
            var json = JsonNode.Parse(File.ReadAllText(project))!;
            edit(json["sceneLayers"]![0]!.AsObject());
            File.WriteAllText(project, json.ToJsonString());
            using var reopened = Open();
            await reopened.OpenProjectAsync(project);
            Check(!reopened.IsDirty && reopened.SelectedSceneLayer is not null, $"The project did not open: {reopened.LastAction}");
            return reopened.SelectedSceneLayer!.ExtraTracks;
        }
        Check(await Reopened(_ => { }) is [{ Animation: "grow", Alpha: 0.5 }], "Opening the project lost the track.");
        Check(await Reopened(saved => saved["extraTracks"]!.AsArray().Insert(0, JsonNode.Parse("""{ "animation": "gone", "alpha": 1 }"""))) is [{ Animation: "grow" }], "A track with a missing animation was not dropped.");
        Check((await Reopened(saved => saved.Remove("extraTracks"))).Count == 0, "An older project did not open without extra tracks.");
        Throws<InvalidDataException>(() => store.Save(project, store.Load(project) with { SceneLayers = [layer.ToDocument() with { ExtraTracks = [new("grow", 2)] }] }), "sidecar");

        // Copy appearance, duplicate, and the per-asset memory keep the tracks.
        await shell.AddLayerPathsAsync([other]);
        shell.SelectedSceneLayer = shell.SceneLayers[0];
        shell.CopyAppearanceParametersCommand.Execute(null);
        shell.SelectedSceneLayer = shell.SceneLayers[1];
        shell.PasteLayerParametersCommand.Execute(null);
        Check(shell.SceneLayers[1].ExtraTracks is [{ Animation: "grow", Alpha: 0.5 }], "Copying appearance did not copy the track.");
        shell.SceneLayers[1].ExtraTrackRows[0].RemoveCommand.Execute(null);
        Check(shell.SceneLayers[1].ExtraTrackRows.Count == 0 && shell.SceneLayers[0].ExtraTracks.Count == 1 && Near(shell.Duration, 1), "Remove did not act on its own track.");
        for (var index = 0; index < AssetService.MaxExtraTracks + 2; index++) shell.AddTrackCommand.Execute(null);
        Check(shell.SelectedSceneLayer!.ExtraTracks.Count == AssetService.MaxExtraTracks && !shell.SelectedSceneLayer.CanAddTrack, "The track limit was not applied.");
        await shell.OpenAssetAsync(other);
        await shell.OpenAssetAsync(skeleton);
        Check(shell.SelectedSceneLayer!.ExtraTracks is [{ Animation: "grow", Alpha: 0.5 }] && Near(shell.Duration, 2), "Reopening the asset did not remember its tracks.");
        Console.WriteLine("TASK-084: shell extra tracks passed.");
    }

    // Adds "grow" (scale 1 to 3 over 2 s), "still" (scale 2, no length), and an event
    // "step" at 0.5 s of "move".
    private static void WriteAnimations(string source, string target)
    {
        var json = JsonNode.Parse(File.ReadAllText(source))!;
        json["events"] = JsonNode.Parse("""{ "step": {} }""");
        json["animations"]!["move"]!["events"] = JsonNode.Parse("""[ { "time": 0.5, "name": "step" } ]""");
        json["animations"]!["grow"] = JsonNode.Parse("""{ "bones": { "sprite": { "scale": [ { "time": 0, "x": 1, "y": 1 }, { "time": 2, "x": 3, "y": 3 } ] } } }""");
        json["animations"]!["still"] = JsonNode.Parse("""{ "bones": { "sprite": { "scale": [ { "time": 0, "x": 2, "y": 2 } ] } } }""");
        File.WriteAllText(target, json.ToJsonString());
    }

    private static float Size(PreviewSceneFrame scene)
    {
        var vertices = scene.DrawCommands[0].Vertices;
        return MathF.Sqrt(vertices.Max(a => vertices.Max(b => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y))));
    }

    private static void Throws<T>(Action action, string line) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"{line}: invalid extra tracks were accepted.");
    }

    private static bool Near(double value, double expected) => Math.Abs(value - expected) < 1e-3;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
