namespace Lunora_Dayline_Desktop;

/// <summary>
/// Central registry for the original Lunora theme asset packs.
/// Paths are relative to the Desktop project's Assets/Themes directory.
/// </summary>
internal static class AtlasThemeAssets
{
    internal enum Theme
    {
        Botanical,
        Lavender,
        RoseGarden,
        VintageLibrary,
        Moonlight,
        Midnight
    }

    internal static Theme DefaultTheme => Theme.Moonlight;

    internal static string Folder(Theme theme) => theme switch
    {
        Theme.Botanical => "botanical",
        Theme.Lavender => "lavender",
        Theme.RoseGarden => "rose_garden",
        Theme.VintageLibrary => "vintage_library",
        Theme.Moonlight => "moonlight",
        Theme.Midnight => "midnight",
        _ => "moonlight"
    };

    internal static string Path(Theme theme, string category, string filename) =>
        $"Assets/Themes/{Folder(theme)}/{category}/{filename}";

    internal static string Texture(Theme theme) => Path(theme, "textures", theme switch
    {
        Theme.Botanical => "belaya-hlopkovaya-bumaga.png",
        Theme.Lavender => "svetlaya-lavandovaya-bumaga.png",
        Theme.RoseGarden => "rozovataya-bumaga.png",
        Theme.VintageLibrary => "starinnaya-bumaga-s-voloknami.png",
        Theme.Moonlight => "lunno-kremovaya-bumaga.png",
        Theme.Midnight => "temno-sinyaya-bumaga.png",
        _ => "lunno-kremovaya-bumaga.png"
    });

    internal static string Decoration(Theme theme) => Path(theme, "decor", theme switch
    {
        Theme.Botanical => "gerbarnaya-kompoziciya.svg",
        Theme.Lavender => "buket-lavandy.svg",
        Theme.RoseGarden => "venok.svg",
        Theme.VintageLibrary => "bibliotechnaya-kompoziciya.svg",
        Theme.Moonlight => "sozvezdie.svg",
        Theme.Midnight => "alhimicheskiy-ornament.svg",
        _ => "sozvezdie.svg"
    });

    internal static string Divider(Theme theme, bool compact = false) =>
        Path(theme, "dividers", compact ? "korotkiy-dlya-kartochek.svg" : theme switch
        {
            Theme.Botanical => "s-vetochkami.svg",
            Theme.Lavender => "s-malenkimi-cvetami.svg",
            Theme.RoseGarden => "s-butonami-i-listyami.svg",
            Theme.VintageLibrary => "s-perom.svg",
            Theme.Moonlight => "lunnye-fazy.svg",
            Theme.Midnight => "temnye-cvety-i-listya.svg",
            _ => "lunnye-fazy.svg"
        });

    internal static string Frame(Theme theme, bool dialog = false) =>
        Path(theme, "frames", dialog ? "dialogovoe-okno.svg" : "prostaya-kartochka.svg");

    internal static string Extra(Theme theme) => Path(theme, "extras", theme switch
    {
        Theme.Botanical => "pechat-gerbariya.svg",
        Theme.Lavender => "cvetochnaya-pechat.svg",
        Theme.RoseGarden => "rozetka.svg",
        Theme.VintageLibrary => "surguchnaya-pechat.svg",
        Theme.Moonlight => "nebesnaya-pechat.svg",
        Theme.Midnight => "misticheskaya-pechat.svg",
        _ => "nebesnaya-pechat.svg"
    });

    internal static string Icon(Theme theme, string name, int size = 24) =>
        Path(theme, $"icons/{size}", $"{System.IO.Path.GetFileNameWithoutExtension(name)}.svg");

    internal static string EmptyState(Theme theme, string key) =>
        Path(theme, "empty-states", key switch
        {
            "tasks" => "poka-net-zadach.svg",
            "calendar" => "kalendar-poka-pust.svg",
            "notifications" => "net-uvedomleniy.svg",
            "search" => "poisk-nichego-ne-nashel.svg",
            "attachments" => "otsutstvuyut-vlozheniya.svg",
            "error" => "oshibka-zagruzki.svg",
            "offline" => "net-podklyucheniya.svg",
            _ => "poka-net-zadach.svg"
        });

    internal static Uri AppUri(string relativeAssetPath) =>
        new($"ms-appx:///{relativeAssetPath.Replace('\\', '/')}");
}