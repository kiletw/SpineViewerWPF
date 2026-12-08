using System.Text.Json.Nodes;
using SpineViewerWPF.Application;
using SpineViewerWPF.Core;
using SpineViewerWPF.Wpf;

// TASK-080: the A-B playback range loops, restarts, reports events, and exports.
static class LoopRangeSmoke
{
    public static async Task RunAsync(AssetService service, ViewerProjectStore store, AnimationExportRequest sequenceRequest, string temporaryRoot)
    {
        var root = Path.Combine(temporaryRoot, "loop-range");
        Directory.CreateDirectory(root);
        var skeleton = Path.Combine(root, "hero.json");
        var json = JsonNode.Parse(File.ReadAllText(sequenceRequest.SkeletonPath))!;
        json["events"] = JsonNode.Parse("""{ "inside": {}, "outside": {} }""");
        json["animations"]!["move"]!["events"] = JsonNode.Parse("""[ { "time": 0.3, "name": "inside" }, { "time": 0.9, "name": "outside" } ]""");
        json["animations"]!["rise"] = JsonNode.Parse("""{"bones":{"sprite":{"translate":[{},{"time":2,"y":8}]}}}""");
        json["animations"]!["still"] = JsonNode.Parse("""{"bones":{"sprite":{"translate":[{"x":1}]}}}""");
        File.WriteAllText(skeleton, json.ToJsonString());
        File.Copy(sequenceRequest.AtlasPath!, Path.Combine(root, "hero.atlas"));
        File.Copy(Path.Combine(Path.GetDirectoryName(sequenceRequest.AtlasPath!)!, "png.png"), Path.Combine(root, "png.png"));
        var output = Path.Combine(root, "out");
        Directory.CreateDirectory(output);

        using var shell = new ShellViewModel(
            WorkspaceState.Empty, true, store, _ => null, service,
            chooseAssetPath: () => skeleton,
            chooseExportPath: () => Path.Combine(output, "clip.png"),
            userSettings: UserSettingsStore.InMemory());
        shell.SetViewportSize(64, 64);
        await shell.OpenAssetAsync(skeleton);
        shell.IsPlaying = false;
        Check(Near(shell.Duration, 1) && !shell.HasLoopRange && !shell.ClearLoopRangeCommand.CanExecute(null), "A new asset had a loop range.");
        Check(shell.NextPosition(0.9, 0.2) is { Wrapped: true } whole && Near(whole.Next, 0.1), "Looping without a range changed.");

        // Points out of range are refused instead of making an empty range.
        shell.Position = 1;
        shell.SetLoopStartCommand.Execute(null);
        shell.Position = 0;
        shell.SetLoopEndCommand.Execute(null);
        Check(!shell.HasLoopRange, "An empty range was accepted.");

        shell.Position = 0.2;
        shell.SetLoopStartCommand.Execute(null);
        shell.Position = 0.6;
        shell.SetLoopEndCommand.Execute(null);
        Check(shell.HasLoopRange && shell.LoopRangeMarkers is [{ Label: "A" } a, { Label: "B" } b] && Near(a.Fraction, 0.2) && Near(b.Fraction, 0.6),
            $"The A-B range was '{shell.LoopRangeLabel}'.");
        Check(!shell.IsDirty, "A loop range dirtied the project.");

        // From inside (or exactly at B) playback wraps to A; from after B it first runs out.
        Check(shell.NextPosition(0.55, 0.1) is { Wrapped: true } wrap && Near(wrap.Next, 0.25) && Near(wrap.End, 0.6), "Playback did not wrap from B to A.");
        Check(shell.NextPosition(0.6, 0.05) is { Wrapped: true } atEnd && Near(atEnd.Next, 0.25), "Playback at B did not wrap to A.");
        Check(shell.NextPosition(0.3, 0.1) is { Wrapped: false, Finished: false } inside && Near(inside.Next, 0.4), "Playback inside the range wrapped.");
        Check(shell.NextPosition(0.7, 0.1) is { Wrapped: false } after && Near(after.Next, 0.8), "Playback after B did not continue.");
        Check(shell.NextPosition(0.95, 0.1) is { Wrapped: true } tail && Near(tail.Next, 0.25), "Playback after B did not return to A.");
        Check(shell.NextPosition(0.55, 1.3).Next is >= 0.2 and < 0.6, "A long step left the range.");

        // A wrapping tick only passes events inside the range.
        shell.ReportCrossedEvent(0.55, 0.35, true, 0.6);
        Check(shell.PlaybackEventLabel == "inside", $"Wrapping reported '{shell.PlaybackEventLabel}'.");

        shell.RestartCommand.Execute(null);
        shell.IsPlaying = false;
        Check(shell.Position is >= 0.2 and < 0.6, "Restart did not start at A.");
        shell.StopCommand.Execute(null);
        Check(Near(shell.Position, 0.2), "Stop did not return to A.");
        shell.Loop = false;
        Check(shell.NextPosition(0.55, 0.1) is { Finished: true, Wrapped: false } once && Near(once.Next, 0.6), "Playback without Loop did not stop at B.");
        shell.Loop = true;

        // Export: 0.2 to 0.6 s at 10 fps, the same frames as the equal custom range.
        shell.ExportFramesPerSecond = 10;
        shell.ExportRangeMode = "A-B range";
        Check(shell.ExportSizeSummary.Contains("A-B 0.2–0.6s") && !shell.IsExportCustomRange, $"Export summary was '{shell.ExportSizeSummary}'.");
        var looped = await ExportAsync(shell, output);
        shell.ExportRangeMode = "Custom";
        shell.ExportRangeStart = 0.2;
        shell.ExportRangeEnd = 0.6;
        var custom = await ExportAsync(shell, output);
        Check(looped.Length > 1 && looped.Length == custom.Length && looped.Zip(custom).All(pair => pair.First.SequenceEqual(pair.Second)),
            $"The A-B export had {looped.Length} frames, the custom range {custom.Length}.");
        Check(shell.HasLoopRange, "Exporting cleared the loop range.");

        // Setting A after B drops B; another animation drops the range.
        shell.Position = 0.8;
        shell.SetLoopStartCommand.Execute(null);
        Check(shell.LoopRangeMarkers is [{ } start, { } end] && Near(start.Fraction, 0.8) && Near(end.Fraction, 1), "A after B did not extend to the end.");
        shell.SelectedSceneLayer!.Animation = "rise";
        Check(!shell.HasLoopRange && Near(shell.Duration, 2), "Switching the animation kept the range.");
        shell.ExportRangeMode = "A-B range";
        Check(!shell.ExportSizeSummary.Contains("A-B"), "An A-B export without a range was not the whole animation.");
        shell.Position = 1;
        shell.SetLoopEndCommand.Execute(null);
        Check(shell.HasLoopRange, "B alone did not set a range.");
        shell.ClearLoopRangeCommand.Execute(null);
        Check(!shell.HasLoopRange && shell.LoopRangeLabel == "", "Clear did not remove the range.");

        // Switching from a zero-length animation to an animation re-enables the timeline.
        shell.SelectedSceneLayer!.Animation = "still";
        Check(!shell.CanPlay, "A zero-length animation could play.");
        var announced = false;
        shell.PropertyChanged += (_, args) => announced |= args.PropertyName == nameof(shell.CanPlay) && shell.CanPlay;
        shell.SelectedSceneLayer.Animation = "move";
        Check(announced, "Choosing an animation did not announce that playback is available.");
        Console.WriteLine("TASK-080: A-B playback range passed.");
    }

    private static async Task<byte[][]> ExportAsync(ShellViewModel shell, string output)
    {
        foreach (var file in Directory.EnumerateFiles(output)) File.Delete(file);
        shell.ExportCommand.Execute(null);
        for (var attempt = 0; attempt < 1000 && (shell.IsExporting || !Directory.EnumerateFiles(output).Any()); attempt++) await Task.Delay(10);
        Check(!shell.IsExporting, "The export did not finish.");
        return Directory.EnumerateFiles(output).Order(StringComparer.Ordinal).Select(File.ReadAllBytes).ToArray();
    }

    private static bool Near(double value, double expected) => Math.Abs(value - expected) < 1e-3;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
