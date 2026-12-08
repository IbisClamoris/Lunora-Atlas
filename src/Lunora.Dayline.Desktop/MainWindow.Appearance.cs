using System.Text.Json;
using System.Globalization;
using System.Text;
using WinRT.Interop;
using System.Text.RegularExpressions;
using Lunora.Dayline.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Lunora_Dayline_Desktop;

public sealed partial class MainWindow : Window
{    private sealed record AppearancePreferences(string Theme, string Mode);
    private readonly UISettings _systemUiSettings = new();

    private string GetEffectiveAppearanceMode()
    {
        var selected = (AppearanceModePicker?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dark";
        if (selected != "system") return selected;
        var background = _systemUiSettings.GetColorValue(UIColorType.Background);
        var brightness = (background.R * 299 + background.G * 587 + background.B * 114) / 1000;
        return brightness >= 128 ? "light" : "dark";
    }
    private string AppearanceSettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline", "appearance-settings.json");

    private sealed record AtlasPalette(
        string Background, string Surface, string Sidebar, string Selected, string SagePanel,
        string Lavender, string Rose, string Text, string Secondary, string Border, string Accent,
        string AccentSoft, string Success, string Warning, string Danger);

    // Direct port of Lunora AppTheme._light/_dark role palettes.
    private static readonly Dictionary<string, (AtlasPalette Light, AtlasPalette Dark)> AppearancePalettes = new()
    {
        ["botanical"] = (
            new("#F3F5EF","#FCFDF9","#E8EEE4","#D8E4D3","#E5EDE1","#EAE5F1","#F2E4E2","#26352D","#68766D","#D7E0D5","#66866C","#E5EDE1","#6F9B78","#C49350","#C8797C"),
            new("#1C241F","#27312A","#222D25","#394B3D","#303E33","#40394A","#49383B","#F0F3EC","#B4C0B5","#435247","#A6C39F","#303E33","#6F9B78","#C49350","#C8797C")),
        ["lavender"] = (
            new("#F4F1F8","#FFFDFF","#EAE3F1","#DED2EB","#EDE6F4","#E5DDF2","#F1E3EB","#342B40","#766B83","#DED5E7","#8970A8","#EDE6F4","#6F9B78","#C49350","#C8797C"),
            new("#211D29","#2D2737","#292333","#443751","#393044","#493A5B","#4B3747","#F3EDF8","#C1B5CD","#4B4056","#C1A6E0","#393044","#6F9B78","#C49350","#C8797C")),
        ["rose_garden"] = (
            new("#F8F1F0","#FFFCFB","#F0E1E0","#E8D0D0","#F3E5E2","#ECE3EE","#F3DDDF","#3F2D32","#806D70","#E5D5D3","#AD737D","#F3E5E2","#6F9B78","#C49350","#C8797C"),
            new("#2A2024","#382A30","#30242A","#50363F","#443239","#49394C","#583A43","#F7ECEE","#CAB5BA","#514047","#D29AA5","#443239","#6F9B78","#C49350","#C8797C")),
        ["vintage_library"] = (
            new("#F2EBDD","#FFFBF1","#E7DCC7","#DCCBAE","#EDE2CC","#E9E0D6","#EEDDD0","#3D3528","#796E5C","#DED2BC","#947447","#EDE2CC","#6F9B78","#C49350","#C8797C"),
            new("#29251E","#373126","#302B22","#51442F","#423A2B","#494039","#4C3B30","#F5EBD8","#C6B99F","#514838","#D0B17A","#423A2B","#6F9B78","#C49350","#C8797C")),
        ["midnight"] = (
            new("#F0EDF5","#FCFAFF","#E3DCEB","#D5C9E2","#E9E1F0","#E2D8EF","#F0DFE9","#292333","#71677E","#D8CEE2","#8665A5","#E9E1F0","#6F9B78","#C49350","#C8797C"),
            new("#1D1925","#292331","#241F2D","#43344F","#342B40","#4A3B5C","#513744","#F5EFF9","#C1B3CC","#4C4058","#C3A0E5","#342B40","#6F9B78","#C49350","#C8797C")),
        ["moonlight"] = (
            new("#EEF3F7","#FCFEFF","#DDE8F0","#CBDCE8","#E3EDF3","#E3E8F2","#E4EBF0","#273642","#687B89","#D5E0E8","#6489A4","#E3EDF3","#6F9B78","#C49350","#C8797C"),
            new("#1C252D","#26333D","#222E38","#394F60","#2F414E","#3B4054","#3C4B55","#F0F5F8","#B6C5CF","#40515C","#A2C6DE","#2F414E","#6F9B78","#C49350","#C8797C")),
    };
    private static Windows.UI.Color ParseAppearanceColor(string value) =>
        Windows.UI.Color.FromArgb(255,
            Convert.ToByte(value.Substring(1, 2), 16),
            Convert.ToByte(value.Substring(3, 2), 16),
            Convert.ToByte(value.Substring(5, 2), 16));

    private static string TextureForTheme(string theme) => theme switch
    {
        "botanical" => "belaya-hlopkovaya-bumaga.png",
        "lavender" => "svetlaya-lavandovaya-bumaga.png",
        "rose_garden" => "rozovataya-bumaga.png",
        "vintage_library" => "starinnaya-bumaga-s-voloknami.png",
        "moonlight" => "lunno-kremovaya-bumaga.png",
        "midnight" => "temno-sinyaya-bumaga.png",
        _ => "lunno-kremovaya-bumaga.png"
    };

    private static string DecorationForTheme(string theme) => theme switch
    {
        "botanical" => "gerbarnaya-kompoziciya.svg",
        "lavender" => "buket-lavandy.svg",
        "rose_garden" => "venok.svg",
        "vintage_library" => "bibliotechnaya-kompoziciya.svg",
        "moonlight" => "sozvezdie.svg",
        "midnight" => "alhimicheskiy-ornament.svg",
        _ => "sozvezdie.svg"
    };

    private static string SecondaryDecorationForTheme(string theme) => theme switch
    {
        "botanical" => "vetochka-evkalipta.svg",
        "lavender" => "vetochka-lavandy.svg",
        "rose_garden" => "vetochka-s-listyami.svg",
        "vintage_library" => "pero.svg",
        "moonlight" => "zvezdnaya-rossyp.svg",
        "midnight" => "zvezdnaya-rossyp.svg",
        _ => "zvezdnaya-rossyp.svg"
    };

    private async Task LoadAppearanceSettingsAsync()
    {
        try
        {
            if (File.Exists(AppearanceSettingsPath))
            {
                await using var stream = File.OpenRead(AppearanceSettingsPath);
                var saved = await JsonSerializer.DeserializeAsync<AppearancePreferences>(stream);
                if (saved is not null)
                {
                    var themeIndex = AppearanceThemePicker.Items
                        .Cast<ComboBoxItem>().ToList()
                        .FindIndex(item => (item.Tag?.ToString() ?? "") == saved.Theme);
                    AppearanceThemePicker.SelectedIndex = themeIndex >= 0 ? themeIndex : 4;
                    AppearanceModePicker.SelectedIndex = saved.Mode switch { "light" => 0, "dark" => 1, "system" => 2, _ => 1 };
                }
            }
        }
        catch { AppearanceStatus.Text = "Не удалось прочитать настройки оформления."; }
        ApplyAppearance();
        if (_languageInitialized) ApplyLanguageToVisualTree();
    }

    private async void SaveAppearance_Click(object sender, RoutedEventArgs e)
    {
        var theme = (AppearanceThemePicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "moonlight";
        var mode = (AppearanceModePicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dark";
        Directory.CreateDirectory(Path.GetDirectoryName(AppearanceSettingsPath)!);
        var temp = AppearanceSettingsPath + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, new AppearancePreferences(theme, mode), new JsonSerializerOptions { WriteIndented = true });
        File.Move(temp, AppearanceSettingsPath, true);
        ApplyAppearance();
        AppearanceStatus.Text = "Оформление сохранено.";
        if (_languageInitialized) ApplyLanguageToVisualTree();
    }

    private void PageContent_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var width = PageContent.ActualWidth;
        var height = PageContent.ActualHeight;
        if (width <= 0 || height <= 0) return;

        // Keep the paper texture as a centered, restrained accent rather than a full-page wash.
        var textureWidth = width * 0.78;
        var textureHeight = height * 0.74;
        ThemeTextureImage.Width = textureWidth;
        ThemeTextureImage.Height = textureHeight;
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(ThemeTextureImage, (width - textureWidth) / 2 - 120);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(ThemeTextureImage, (height - textureHeight) / 2 - 35);

        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(ThemeDecorationImage, Math.Max(0, (width - 440) / 2));
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(ThemeDecorationImage, Math.Max(0, (height - 440) / 2 + 34));
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(ThemeSecondaryDecorationImage, Math.Max(0, width - 356));
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(ThemeSecondaryDecorationImage, 64);
    }
    private void ApplyAppearance()
    {
        var theme = (AppearanceThemePicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "moonlight";
        var mode = GetEffectiveAppearanceMode();
        if (!AppearancePalettes.TryGetValue(theme, out var palettes)) palettes = AppearancePalettes["moonlight"];
        var palette = mode == "light" ? palettes.Light : palettes.Dark;
        var background = ParseAppearanceColor(palette.Background);
        var surface = ParseAppearanceColor(palette.Surface);
        var sidebar = ParseAppearanceColor(palette.Sidebar);
        var accent = ParseAppearanceColor(palette.Accent);
        AtlasRootGrid.RequestedTheme = mode == "light" ? ElementTheme.Light : ElementTheme.Dark;
        ApplyPaletteResources(palette);
        AtlasRootGrid.Background = (Brush)Application.Current.Resources["AtlasBackgroundBrush"];
        SidebarSurface.Background = (Brush)Application.Current.Resources["AtlasSidebarBrush"];
        WorkspaceHeaderSurface.Background = (Brush)Application.Current.Resources["AtlasSurfaceBrush"];
        SettingsPanel.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        SettingsPanel.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

        var themeKey = theme switch
        {
            "botanical" => AtlasThemeAssets.Theme.Botanical,
            "lavender" => AtlasThemeAssets.Theme.Lavender,
            "rose_garden" => AtlasThemeAssets.Theme.RoseGarden,
            "vintage_library" => AtlasThemeAssets.Theme.VintageLibrary,
            "midnight" => AtlasThemeAssets.Theme.Midnight,
            _ => AtlasThemeAssets.Theme.Moonlight
        };
        AtlasThemeTextureImage.Source = new BitmapImage(AtlasThemeAssets.AppUri(AtlasThemeAssets.Texture(themeKey)));
        AtlasThemeTextureImage.Opacity = 0;
        AtlasThemeDecorationImage.Source = new SvgImageSource(AtlasThemeAssets.AppUri(AtlasThemeAssets.Decoration(themeKey)));
        AtlasThemeDecorationImage.Opacity = mode == "light" ? 0.15 : 0.11;
        AtlasThemeSecondaryDecorationImage.Source = new SvgImageSource(AtlasThemeAssets.AppUri(AtlasThemeAssets.Path(themeKey, "decor", SecondaryDecorationForTheme(theme))));
        AtlasThemeSecondaryDecorationImage.Opacity = mode == "light" ? 0.24 : 0.20;
        AtlasShortcutIconImage.Source = new SvgImageSource(AtlasThemeAssets.AppUri(AtlasThemeAssets.Path(themeKey, "decor", "atlas-emblem.svg")));
        AtlasSectionDividerImage.Source = new SvgImageSource(AtlasThemeAssets.AppUri(AtlasThemeAssets.Divider(themeKey, compact: true)));
        AtlasSectionDividerImage.Opacity = mode == "light" ? 0.72 : 0.48;
        ThemeTextureImage.Source = new BitmapImage(AtlasThemeAssets.AppUri(AtlasThemeAssets.Texture(themeKey)));
        ThemeTextureImage.Visibility = Visibility.Visible;
        ThemeDecorationImage.Source = new SvgImageSource(AtlasThemeAssets.AppUri(AtlasThemeAssets.Decoration(themeKey)));
        ThemeDecorationImage.Visibility = Visibility.Visible;
        ThemeSecondaryDecorationImage.Source = new SvgImageSource(AtlasThemeAssets.AppUri(AtlasThemeAssets.Path(themeKey, "decor", SecondaryDecorationForTheme(theme))));
        ThemeSecondaryDecorationImage.Visibility = Visibility.Visible;
        ThemeDividerImage.Visibility = Visibility.Collapsed;
        ThemeSectionDividerImage.Source = new SvgImageSource(AtlasThemeAssets.AppUri(AtlasThemeAssets.Divider(themeKey, compact: true)));
        ThemeSectionDividerImage.Visibility = Visibility.Visible;
        PageBackgroundDecorationImage.Visibility = Visibility.Collapsed;
        ThemeTextureImage.Opacity = 0;
        ThemeDecorationImage.Opacity = mode == "light" ? 0.42 : 0.34;
        ThemeSecondaryDecorationImage.Opacity = mode == "light" ? 0.34 : 0.30;
        PageBackgroundDecorationImage.Opacity = mode == "light" ? 0.13 : 0.095;
        ApplyTitleBarTheme(sidebar, accent, ParseAppearanceColor(palette.Text));
        MiniMapPanel.Background = (Brush)Application.Current.Resources["AtlasSidebarBrush"];
        MiniMapPanel.BorderBrush = (Brush)Application.Current.Resources["AtlasBorderBrush"];
        MiniMapCanvas.Background = (Brush)Application.Current.Resources["AtlasSurfaceBrush"];
        MiniMapRestoreButton.Background = (Brush)Application.Current.Resources["AtlasSidebarBrush"];
        MiniMapRestoreButton.BorderBrush = (Brush)Application.Current.Resources["AtlasBorderBrush"];
        SetActiveNavigation();
        ApplyAtlasIcon(theme, mode);

    }
    private AtlasPalette CurrentPalette
    {
        get
        {
            var theme = (AppearanceThemePicker?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "moonlight";
            var mode = GetEffectiveAppearanceMode();
            if (!AppearancePalettes.TryGetValue(theme, out var pair)) pair = AppearancePalettes["moonlight"];
            return mode == "light" ? pair.Light : pair.Dark;
        }
    }

    // Dynamic controls are created in code-behind. Route their legacy color values
    // through the active Lunora semantic palette instead of preserving old Moonlight blues.
    private Windows.UI.Color ThemeColorFromArgb(byte a, byte r, byte g, byte b)
    {
        var p = CurrentPalette;
        string role;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        if (r > 145 && g < 145 && b < 165 && r > g * 1.18) role = p.Danger;
        else if (r > 145 && g > 95 && g < 190 && b < 145 && r > b * 1.15) role = p.Warning;
        else if (g > r * 1.12 && g > b * 0.88 && g > 75) role = p.Success;
        else if (b > r * 1.12 && b > g * 1.02)
        {
            if (max < 65) role = p.Background;
            else if (max < 105) role = p.Surface;
            else if (max < 145) role = p.Selected;
            else if (max < 205) role = p.Secondary;
            else role = p.Text;
        }
        else if (max < 75) role = p.Background;
        else if (max < 125) role = p.Surface;
        else if (max < 195) role = p.Secondary;
        else role = p.Text;

        var color = ParseAppearanceColor(role);
        return Windows.UI.Color.FromArgb(a, color.R, color.G, color.B);
    }
    private static void SetPaletteBrush(string key, string hex)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is SolidColorBrush brush)
            brush.Color = ParseAppearanceColor(hex);
    }

    private static void ApplyPaletteResources(AtlasPalette p)
    {
        SetPaletteBrush("AtlasBackgroundBrush", p.Background);
        SetPaletteBrush("AtlasSurfaceBrush", p.Surface);
        SetPaletteBrush("AtlasSidebarBrush", p.Sidebar);
        SetPaletteBrush("AtlasSelectedBrush", p.Selected);
        SetPaletteBrush("AtlasSagePanelBrush", p.SagePanel);
        SetPaletteBrush("AtlasLavenderBrush", p.Lavender);
        SetPaletteBrush("AtlasRoseBrush", p.Rose);
        SetPaletteBrush("AtlasTextBrush", p.Text);
        SetPaletteBrush("AtlasSecondaryBrush", p.Secondary);
        SetPaletteBrush("AtlasBorderBrush", p.Border);
        SetPaletteBrush("AtlasAccentBrush", p.Accent);
        SetPaletteBrush("AtlasAccentSoftBrush", p.AccentSoft);
        SetPaletteBrush("AtlasSuccessBrush", p.Success);
        SetPaletteBrush("AtlasWarningBrush", p.Warning);
        SetPaletteBrush("AtlasDangerBrush", p.Danger);
    }
    private static string Hex(Windows.UI.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private async void ApplyAtlasIcon(string theme, string mode)
    {
        MainScroll.Visibility = _currentView == "atlas" ? Visibility.Collapsed : Visibility.Visible;
        AtlasPage.Visibility = _currentView == "atlas" ? Visibility.Visible : Visibility.Collapsed;
        var palette = CurrentPalette;
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "Assets", "AtlasIcons", $"{theme}.svg");
        var svg = File.ReadAllText(sourcePath, Encoding.UTF8);
        // Keep the compass artwork, but recolor its metalwork and central star from the active theme/mode.
        var sourceSvg = File.ReadAllText(sourcePath, Encoding.UTF8);
        var sourceColors = Regex.Matches(sourceSvg, "#[0-9A-Fa-f]{6}")
            .Select(m => m.Value.ToUpperInvariant()).Distinct().ToList();
        if (sourceColors.Count >= 3)
        {
            svg = svg.Replace(sourceColors[0], palette.Background)
                     .Replace(sourceColors[1], palette.Accent)
                     .Replace(sourceColors[2], palette.Text);
        }
        var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var writer = new Windows.Storage.Streams.DataWriter(stream))
        {
            writer.WriteBytes(Encoding.UTF8.GetBytes(svg));
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        stream.Seek(0);
        var imageSource = new SvgImageSource();
        await imageSource.SetSourceAsync(stream);
        AtlasLogoImage.Source = imageSource;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AtlasIcons", $"{theme}_{mode}.ico");
        if (!File.Exists(iconPath))
            iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AtlasIcons", $"{theme}.ico");
        if (File.Exists(iconPath))
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd));
            appWindow.SetIcon(iconPath);
        }
    }
    private sealed record PlannerSettings(TimeOnly Start, TimeOnly End, int FocusMinutes, int BreakMinutes, string AssistantProvider = "Basic");
    private string PlannerSettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline", "planner-settings.json");
    private PlannerSettings _plannerSettings = new(new TimeOnly(9, 0), new TimeOnly(18, 0), 90, 10);
    private static readonly HttpClient AssistantHttpClient = new() { Timeout = TimeSpan.FromMinutes(3) };

    private async Task LoadPlannerSettingsAsync()
    {
        try { if (File.Exists(PlannerSettingsPath)) { await using var stream = File.OpenRead(PlannerSettingsPath); _plannerSettings = await JsonSerializer.DeserializeAsync<PlannerSettings>(stream) ?? _plannerSettings; } } catch { }
        AssistantProviderPicker.SelectedIndex = string.Equals(_plannerSettings.AssistantProvider, "Local", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        AssistantModeLabel.Text = AssistantProviderPicker.SelectedIndex == 1 ? "LOCAL AI" : "BASIC";
        AssistantProviderStatus.Text = AssistantProviderPicker.SelectedIndex == 1 ? "Проверка локальной модели выполняется при первом запросе." : "Встроенный режим готов к работе.";
        if (_languageInitialized) ApplyLanguageToVisualTree();
    }

    private async void SaveAssistantProvider_Click(object sender, RoutedEventArgs e)
    {
        var selected = (AssistantProviderPicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Basic";
        _plannerSettings = _plannerSettings with { AssistantProvider = selected };
        Directory.CreateDirectory(Path.GetDirectoryName(PlannerSettingsPath)!);
        var temp = PlannerSettingsPath + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, _plannerSettings, new JsonSerializerOptions { WriteIndented = true });
        File.Move(temp, PlannerSettingsPath, true);
        AssistantModeLabel.Text = selected == "Local" ? "LOCAL AI" : "BASIC";
        AssistantProviderStatus.Text = selected == "Local"
            ? "Режим Local сохранён. Проверяю Qwen3 4B…"
            : "Режим Atlas Basic сохранён.";
        if (selected == "Local")
        {
            var provider = new OllamaAssistantProvider(AssistantHttpClient, enabled: true);
            AssistantProviderStatus.Text = await provider.CheckAvailabilityAsync()
                ? "Qwen3 4B найдена. Локальный помощник готов."
                : "Ollama или Qwen3 4B недоступна. Basic продолжит работать.";
        }
        if (_languageInitialized) ApplyLanguageToVisualTree();
    }
    private async void SavePlannerSettings_Click(object sender, RoutedEventArgs e)
    {
        var start = TimeOnly.FromTimeSpan(WorkdayStartPicker.Time); var end = TimeOnly.FromTimeSpan(WorkdayEndPicker.Time);
        if (end <= start) { PlannerSettingsStatus.Text = "Окончание должно быть позже начала."; if (_languageInitialized) ApplyLanguageToVisualTree(); return; }
        _plannerSettings = new PlannerSettings(start, end, (int)FocusIntervalInput.Value, (int)BreakDurationInput.Value, (AssistantProviderPicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Basic");
        AssistantProviderStatus.Text = _plannerSettings.AssistantProvider == "Local" ? "Выбран Qwen3 4B. Ollama должна быть запущена." : "Выбран встроенный Atlas Basic.";
        Directory.CreateDirectory(Path.GetDirectoryName(PlannerSettingsPath)!); var temp = PlannerSettingsPath + ".tmp";
        await using (var stream = File.Create(temp)) await JsonSerializer.SerializeAsync(stream, _plannerSettings, new JsonSerializerOptions { WriteIndented = true });
        File.Move(temp, PlannerSettingsPath, true); PlannerSettingsStatus.Text = "Сохранено. Пересчитываю план…";
        if (_currentView == "today") await BuildPlanAsync(); PlannerSettingsStatus.Text = "Настройки сохранены."; if (_languageInitialized) ApplyLanguageToVisualTree();
    }
    private readonly DayPlanner _planner = new();
    private bool _hasBuiltPlan;

    private readonly TaskTextParser _textParser = new();

    private readonly ProjectStore _projectStore = new();

    private readonly ProjectReferenceStore _referenceStore = new();

    private readonly CanvasStore _canvasStore = new();

    private readonly CanvasConnectionStore _canvasConnectionStore = new();
    private readonly CanvasSnapshotStore _canvasSnapshotStore = new();

    private readonly SemaphoreSlim _canvasLoadLock = new(1, 1);

    private IReadOnlyList<AtlasCanvasNode> _canvasNodes = [];

    private IReadOnlyList<AtlasCanvasConnection> _canvasConnections = [];

    private sealed record CanvasHistoryState(Guid ProjectId, IReadOnlyList<AtlasCanvasNode> Nodes, IReadOnlyList<AtlasCanvasConnection> Connections);
    private sealed record CanvasHistoryDocument(List<CanvasHistoryState> Undo, List<CanvasHistoryState> Redo);
    private readonly Dictionary<Guid, Stack<CanvasHistoryState>> _canvasUndoByProject = new();
    private readonly Dictionary<Guid, Stack<CanvasHistoryState>> _canvasRedoByProject = new();
    private readonly HashSet<Guid> _canvasHistoryLoaded = new();
    private static readonly JsonSerializerOptions CanvasHistoryJsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private bool _restoringCanvasHistory;

    private string GetCanvasHistoryPath(Guid projectId)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline", "CanvasHistory");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, projectId.ToString("N") + ".json");
    }


}
