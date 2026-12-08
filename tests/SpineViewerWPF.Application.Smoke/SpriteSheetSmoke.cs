using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpineViewerWPF.Application;
using SpineViewerWPF.Core;
using SpineViewerWPF.Wpf;

// TASK-081: one PNG grid and its JSON, with the same frames as the PNG sequence.
static class SpriteSheetSmoke
{
    public static async Task RunAsync(AssetService service, ViewerProjectStore store, AnimationExportRequest sequenceRequest, string temporaryRoot)
    {
        var root = Path.Combine(temporaryRoot, "sprite-sheet");
        Directory.CreateDirectory(root);
        var skeleton = Path.Combine(root, "hero.json");
        var json = JsonNode.Parse(File.ReadAllText(sequenceRequest.SkeletonPath))!;
        json["animations"]!["rise/up"] = JsonNode.Parse("""{"bones":{"sprite":{"translate":[{},{"time":0.5,"y":8}]}}}""");
        File.WriteAllText(skeleton, json.ToJsonString());
        var atlas = Path.Combine(root, "hero.atlas");
        File.Copy(sequenceRequest.AtlasPath!, atlas);
        File.Copy(Path.Combine(Path.GetDirectoryName(sequenceRequest.AtlasPath!)!, "png.png"), Path.Combine(root, "png.png"));
        var source = File.ReadAllBytes(skeleton);

        // Layout: near-square, inside the limits, or refused.
        Check(SpriteSheet.Create(100, 100, 7, 1 << 24) is { Columns: 3, Rows: 3 }, "Seven square frames were not a 3 x 3 grid.");
        Check(SpriteSheet.Create(300, 100, 6, 1 << 24) is { Columns: 2, Rows: 3 }, "Wide frames were not stacked.");
        Check(SpriteSheet.Create(64, 64, 1, 1 << 24) is { Columns: 1, Rows: 1 }, "One frame was not one cell.");
        Expect<InvalidOperationException>(() => SpriteSheet.Create(4096, 4096, 2, 1 << 24));

        // Fixed size, auto fit, and a scene hold exactly the sequence's pixels.
        var request = sequenceRequest with { SkeletonPath = skeleton, AtlasPath = atlas, Animation = "move", DurationSeconds = 1, StartSeconds = 0.2f, FramesPerSecond = 10, Overwrite = false };
        var scene = new SceneLayerDocument(skeleton, atlas, request.RuntimeOverride, "move", "", 3, 2, 1.5, 30, true, false, true, 0.5, 0, 1, false, null);
        var variants = new (string Name, AnimationExportRequest Request)[]
        {
            ("fixed", request with { Framing = null, Width = 48, Height = 32 }),
            ("fit", request with { Framing = new ExportFraming(1, 3) }),
            ("scene", request with { Framing = null, Width = 48, Height = 32, SceneLayers = [scene] })
        };
        foreach (var (name, variant) in variants)
        {
            var frames = service.Export(variant with { OutputDirectory = Path.Combine(root, "frames"), FilePrefix = name });
            var reports = new List<AnimationExportProgress>();
            var output = Path.Combine(root, "sheets", name + ".png");
            var sheet = service.ExportSpriteSheet(variant, output, false, default, new InlineProgress(reports.Add));
            var image = Read(sheet.ImagePath);
            var data = JsonNode.Parse(File.ReadAllText(sheet.DataPath))!;
            Check(sheet.DataPath == Path.Combine(root, "sheets", name + ".sheet.json") && sheet.FrameCount == 9
                  && (sheet.FrameWidth, sheet.FrameHeight) == (frames.Width, frames.Height)
                  && (image.Width, image.Height) == (sheet.Width, sheet.Height),
                $"{name}: the sheet result did not describe its files.");
            Check(reports[^1] == new AnimationExportProgress(9, 9), $"{name}: progress did not finish.");
            Check((string?)data["meta"]!["image"] == name + ".png" && (int)data["meta"]!["size"]!["w"]! == image.Width
                  && (int)data["meta"]!["size"]!["h"]! == image.Height, $"{name}: the JSON did not describe the image.");
            var order = data["animations"]![name]!.AsArray().Select(node => (string)node!).ToArray();
            Check(order.Length == 9 && order[0] == name + "-0000" && data["frames"]!.AsObject().Count == 9, $"{name}: the JSON frame list was wrong.");
            var visible = false;
            for (var index = 0; index < order.Length; index++)
            {
                var entry = data["frames"]![order[index]]!;
                Check((double)entry["duration"]! == 100, $"{name}: the frame duration was wrong.");
                var cell = Crop(image, (int)entry["frame"]!["x"]!, (int)entry["frame"]!["y"]!, (int)entry["frame"]!["w"]!, (int)entry["frame"]!["h"]!);
                Check(cell.SequenceEqual(Read(frames.OutputPaths[index]).Pixels), $"{name}: frame {index} differs from the PNG sequence.");
                visible |= cell.Any(value => value != 0);
            }
            Check(visible, $"{name}: the sheet was empty.");
        }

        // Existing files: either one refuses; confirmed overwrite replaces both.
        var target = Path.Combine(root, "sheets", "fixed.png");
        var targetData = Path.Combine(root, "sheets", "fixed.sheet.json");
        var expected = File.ReadAllBytes(target);
        File.Delete(target);
        Expect<IOException>(() => service.ExportSpriteSheet(variants[0].Request, target, false));
        Check(!File.Exists(target), "A refused sheet wrote its image.");
        File.WriteAllText(targetData, "old");
        service.ExportSpriteSheet(variants[0].Request, target, true);
        Check(File.ReadAllBytes(target).SequenceEqual(expected) && File.ReadAllText(targetData) != "old", "Overwrite did not replace the sheet.");

        // Failure and cancellation write nothing.
        var canceledDirectory = Path.Combine(root, "canceled");
        using (var cancellation = new CancellationTokenSource())
            Expect<OperationCanceledException>(() => service.ExportSpriteSheet(variants[0].Request, Path.Combine(canceledDirectory, "a.png"), false,
                cancellation.Token, new InlineProgress(value => { if (value.CompletedFrames == 9) cancellation.Cancel(); })));
        Expect<InvalidOperationException>(() => service.ExportSpriteSheet(
            request with { Framing = null, Width = 4096, Height = 4096 }, Path.Combine(canceledDirectory, "b.png"), false));
        Check(!Directory.Exists(canceledDirectory), "A canceled or oversized sheet wrote files.");

        // Shell: one sheet, then one per animation, beside a Spine JSON of the same name.
        string? askedFormat = null;
        using var shell = new ShellViewModel(
            WorkspaceState.Empty, true, store, _ => null, service,
            chooseAssetPath: () => skeleton,
            chooseEncodedExportPath: format => { askedFormat = format; return Path.Combine(root, "hero.png"); },
            userSettings: UserSettingsStore.InMemory());
        shell.SetViewportSize(64, 64);
        await shell.OpenAssetAsync(skeleton);
        shell.IsPlaying = false;
        shell.ExportFormat = "Sprite sheet";
        shell.ExportFramesPerSecond = 10;
        Check(!shell.IsEncodedExport && shell.ExportSizeSummary.StartsWith("Sprite sheet · ", StringComparison.Ordinal), $"The summary was '{shell.ExportSizeSummary}'.");
        await ExportAsync(shell, Path.Combine(root, "hero.sheet.json"));
        Check(askedFormat == "Sprite sheet" && File.Exists(Path.Combine(root, "hero.png")) && shell.LastAction == "Exported 11 frames to hero.png"
              && shell.LastExportSize.Contains("columns"), $"The shell sheet export ended with '{shell.LastAction}', '{shell.LastExportSize}'.");
        Check(File.ReadAllBytes(skeleton).SequenceEqual(source), "The sheet replaced the Spine JSON beside it.");
        shell.ExportAnimationScope = "All animations";
        await ExportAsync(shell, Path.Combine(root, "hero-rise_up.sheet.json"));
        Check(new[] { "hero-move.png", "hero-move.sheet.json", "hero-rise_up.png", "hero-rise_up.sheet.json" }.All(name => File.Exists(Path.Combine(root, name))),
            $"The batch did not write one sheet per animation: {shell.LastAction}");
        Check(!shell.IsDirty && !Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories).Any(), "The sheet export dirtied the project or left temporary files.");
        Console.WriteLine("TASK-081: sprite sheet export passed.");
    }

    private static async Task ExportAsync(ShellViewModel shell, string lastFile)
    {
        shell.ExportCommand.Execute(null);
        for (var attempt = 0; attempt < 1000 && shell.IsExporting; attempt++) await Task.Delay(10);
        Check(!shell.IsExporting && File.Exists(lastFile), $"The export did not finish: {shell.LastAction} {shell.Diagnostics.LastOrDefault()?.Message}");
    }

    private static (int Width, int Height, byte[] Pixels) Read(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = new FormatConvertedBitmap(
            BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
        frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
        return (frame.PixelWidth, frame.PixelHeight, pixels);
    }

    private static byte[] Crop((int Width, int Height, byte[] Pixels) image, int x, int y, int width, int height) =>
        Enumerable.Range(y, height).SelectMany(row => image.Pixels.Skip((row * image.Width + x) * 4).Take(width * 4)).ToArray();

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class InlineProgress(Action<AnimationExportProgress> report) : IProgress<AnimationExportProgress>
    {
        public void Report(AnimationExportProgress value) => report(value);
    }
}
