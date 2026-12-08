using Microsoft.Win32;
using SpineRuntime.V40;
using SpineRuntime.V41;
using SpineViewerWPF.Application;
using System.Globalization;
using System.Windows;

namespace SpineViewerWPF.Wpf;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var state = WorkspaceState.Empty;
        var stateArgument = e.Args.FirstOrDefault(x => x.StartsWith("--state=", StringComparison.OrdinalIgnoreCase));
        if (stateArgument is not null)
            Enum.TryParse(stateArgument["--state=".Length..], true, out state);
        var assetArgument = e.Args.FirstOrDefault(x => x.StartsWith("--asset=", StringComparison.OrdinalIgnoreCase));
        var startupAsset = assetArgument?["--asset=".Length..];
        // TASK-073: tests point user settings (recent files, FFmpeg) at a scratch file.
        var settingsArgument = e.Args.FirstOrDefault(x => x.StartsWith("--settings=", StringComparison.OrdinalIgnoreCase));
        var settingsPath = settingsArgument?["--settings=".Length..];
        var userSettings = UserSettingsStore.Load(string.IsNullOrWhiteSpace(settingsPath) ? null : settingsPath);

        // TASK-077: the UI language is chosen once at startup (setting, or
        // --language= for tests) and merged over the English dictionary.
        var languageArgument = e.Args.FirstOrDefault(x => x.StartsWith("--language=", StringComparison.OrdinalIgnoreCase));
        var language = UiLanguage.Resolve(languageArgument?["--language=".Length..] ?? userSettings.Language, CultureInfo.CurrentUICulture);
        if (UiLanguage.Dictionary(language) is { } dictionary)
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = dictionary });
        // TASK-082: elements default to en-US, which picks fonts and Han glyph forms
        // for the wrong language.
        if (language != UiLanguage.English)
            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(language)));
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(language);

        string? ChooseAssetPath()
            => ChooseAssetPaths()?.FirstOrDefault();

        string? ChooseAtlasPath()
        {
            var dialog = new OpenFileDialog
            {
                Title = (string)FindResource("Text.SelectAtlasTitle"),
                Filter = (string)FindResource("Text.AtlasFilter"),
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                CheckFileExists = true,
                Multiselect = false
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        IReadOnlyList<string>? ChooseAssetPaths()
        {
            var dialog = new OpenFileDialog
            {
                Title = (string)FindResource("Text.OpenAssetTitle"),
                Filter = (string)FindResource("Text.AssetFilter"),
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                CheckFileExists = true,
                Multiselect = true
            };
            return dialog.ShowDialog() == true ? dialog.FileNames : null;
        }

        string? ChooseProjectPath(string suggestedPath)
        {
            var dialog = new SaveFileDialog
            {
                Title = (string)FindResource("Text.SaveProjectTitle"),
                Filter = (string)FindResource("Text.ProjectFilter"),
                DefaultExt = ViewerProjectStore.Extension,
                AddExtension = true,
                FileName = suggestedPath
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        string? ChooseProjectPathToOpen()
        {
            var dialog = new OpenFileDialog
            {
                Title = (string)FindResource("Text.OpenProjectTitle"),
                Filter = (string)FindResource("Text.ProjectFilter"),
                CheckFileExists = true,
                Multiselect = false
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        string? ChooseScreenshotPath()
        {
            var dialog = new SaveFileDialog
            {
                Title = (string)FindResource("Text.ScreenshotTitle"),
                Filter = (string)FindResource("Text.PngFilter"),
                DefaultExt = ".png",
                AddExtension = true,
                FileName = "spine-frame.png"
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        string? ChooseExportPath()
        {
            var dialog = new SaveFileDialog
            {
                Title = (string)FindResource("Text.ExportTitle"),
                Filter = (string)FindResource("Text.ExportPngFilter"),
                DefaultExt = ".png",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = "spine-animation.png"
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        // TASK-066: one output file per encoded format; the dialog's overwrite
        // prompt is the confirmation for replacing it.
        string? ChooseEncodedExportPath(string format)
        {
            var (filter, extension) = format switch
            {
                "Sprite sheet" => ("Text.ExportSpriteSheetFilter", ".png"),
                "GIF" => ("Text.ExportGifFilter", ".gif"),
                "WebP" => ("Text.ExportWebPFilter", ".webp"),
                "APNG" => ("Text.ExportApngFilter", ".png"),
                _ => ("Text.ExportMp4Filter", ".mp4")
            };
            var dialog = new SaveFileDialog
            {
                Title = (string)FindResource("Text.ExportEncodedTitle"),
                Filter = (string)FindResource(filter),
                DefaultExt = extension,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = "spine-animation" + extension
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        string? ChooseFfmpegPath()
        {
            var dialog = new OpenFileDialog
            {
                Title = (string)FindResource("Text.FfmpegTitle"),
                Filter = (string)FindResource("Text.FfmpegFilter"),
                CheckFileExists = true,
                Multiselect = false
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        string? ChooseBrowserFolder()
        {
            var dialog = new OpenFolderDialog
            {
                Title = (string)FindResource("Text.ChooseFolderTitle"),
                Multiselect = false
            };
            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        }

        bool ConfirmDiscardChanges() => MessageBox.Show(
            (string)FindResource("Text.DiscardPrompt"),
            (string)FindResource("Text.UnsavedTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning) == MessageBoxResult.Yes;

        var viewModel = new ShellViewModel(
            state,
            !e.Args.Contains("--compact", StringComparer.OrdinalIgnoreCase),
            new ViewerProjectStore(),
            ChooseProjectPath,
            new AssetService(new IRuntimeAdapter[]
            {
                new SpineRuntime.V21_08.LegacyRuntimeAdapter(), new SpineRuntime.V21_25.LegacyRuntimeAdapter(),
                new SpineRuntime.V31_07.LegacyRuntimeAdapter(), new SpineRuntime.V32.LegacyRuntimeAdapter(),
                new SpineRuntime.V34_02.LegacyRuntimeAdapter(), new SpineRuntime.V35_51.LegacyRuntimeAdapter(),
                new SpineRuntime.V36_32.LegacyRuntimeAdapter(), new SpineRuntime.V36_39.LegacyRuntimeAdapter(),
                new SpineRuntime.V36_53.LegacyRuntimeAdapter(), new SpineRuntime.V37_94.LegacyRuntimeAdapter(),
                new SpineRuntime.V38_95.LegacyRuntimeAdapter(), new SpineRuntime.V40_31.LegacyRuntimeAdapter(),
                new SpineV40Adapter(), new SpineV41Adapter(), new SpineRuntime.V42.Adapter(),
                new SpineRuntime.V43.Adapter()
            }),
            ChooseAssetPath,
            chooseAtlasPath: ChooseAtlasPath,
            confirmDiscardChanges: ConfirmDiscardChanges,
            chooseScreenshotPath: ChooseScreenshotPath,
            chooseExportPath: ChooseExportPath,
            chooseAssetPaths: ChooseAssetPaths,
            chooseProjectPathToOpen: ChooseProjectPathToOpen,
            chooseEncodedExportPath: ChooseEncodedExportPath,
            chooseFfmpegPath: ChooseFfmpegPath,
            userSettings: userSettings,
            copyImageToClipboard: PreviewFrameBitmap.CopyToClipboard,
            chooseBrowserFolder: ChooseBrowserFolder);
        MainWindow = new MainWindow
        {
            DataContext = viewModel
        };
        MainWindow.Show();
        if (!string.IsNullOrWhiteSpace(startupAsset))
            _ = viewModel.OpenAssetAsync(startupAsset);
    }
}
