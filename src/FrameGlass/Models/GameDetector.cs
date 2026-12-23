namespace FrameGlass.Models;

public readonly record struct ForegroundWindowInfo(
    int ProcessId,
    string ProcessName,
    string ExecutablePath,
    bool IsFullscreen,
    bool HasActiveFpsStream,
    bool IsShellOrDesktop,
    bool IsOwnProcess);

public readonly record struct GameDetectionResult(bool IsGame, string Reason);

/// <summary>
/// Pure, deterministic classifier for whether the active foreground window is a game.
/// Prevents FrameGlass from lingering on the desktop, browsers, terminals, or video players.
/// </summary>
public static class GameDetector
{
    private static readonly HashSet<string> NonGameProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows shell & system UI
        "explorer", "dwm", "shellexperiencehost", "startmenuexperiencehost", "searchhost",
        "searchui", "applicationframehost", "lockapp", "textinputhost", "taskmgr",
        "systemsettings", "control", "mmc", "regedit", "snippingtool", "screenclippinghost",
        "widgets", "widgetservice", "phoneexperiencehost", "ms-teams", "teams",

        // Browsers
        "chrome", "msedge", "firefox", "brave", "opera", "operagx", "vivaldi", "arc",
        "chromium", "zen", "floorp", "waterfox", "librewolf",

        // Editors / IDEs / Terminals / Dev tools
        "code", "devenv", "rider64", "clion64", "idea64", "pycharm64", "webstorm64",
        "antigravity", "cursor", "windsurf", "notepad", "notepad++", "sublime_text",
        "windowsterminal", "powershell", "pwsh", "cmd", "conhost", "wt", "mintty",
        "bash", "git-bash", "postman", "insomnia",

        // Chat / Productivity / Media players
        "discord", "slack", "telegram", "whatsapp", "signal", "zoom", "spotify",
        "vlc", "mpv", "mpc-hc64", "mpc-be64", "potplayer64", "wmplayer", "photos",
        "microsoft.photos", "obs64", "streamlabs", "winword", "excel", "powerpnt",
        "outlook", "acrobat", "acrord32", "sumatrapdf", "foxitpdfreader", "obsidian",
        "notion", "figma", "blender",

        // Game launchers & overlays (not games themselves)
        "steam", "steamwebhelper", "epicgameslauncher", "gog galaxy", "galaxyclient",
        "ubisoftconnect", "upc", "eadesktop", "origin", "battle.net", "riotclientservices",
        "riotclientux", "xboxpcapp", "playnite.fullscreenapp", "playnite.desktopapp",
        "msiafterburner", "rtss", "hwinfo64", "cpuz", "gpuz", "frameglass",
        "nvidia overlay", "nvidia share", "nvcontainer", "geforceexperience"
    };

    private static readonly string[] GamePathHints =
    [
        @"\steamapps\common\",
        @"\epic games\",
        @"\gog galaxy\games\",
        @"\gog games\",
        @"\xboxgames\",
        @"\riot games\",
        @"\ubisoft game launcher\games\",
        @"\ea games\",
        @"\origin games\",
        @"\battle.net\",
        @"\games\"
    ];

    private static readonly string[] IgnoredPathTokens =
    [
        "crashhandler", "crashreporter", "unins000", "setup.exe", "launcher",
        "updater", "installer", "redist", "vcredist", "dxsetup", "webhelper", "helper"
    ];

    public static GameDetectionResult Evaluate(ForegroundWindowInfo info)
    {
        if (info.ProcessId <= 0 || info.IsOwnProcess || info.IsShellOrDesktop)
            return new(false, "Desktop / Shell");

        var name = (info.ProcessName ?? "").Trim();
        if (name.Length == 0)
            return new(false, "No foreground window");

        if (NonGameProcesses.Contains(name))
            return new(false, $"Excluded app ({name})");

        if (info.HasActiveFpsStream)
            return new(true, $"Active FPS stream ({name})");

        if (IsKnownGamePath(info.ExecutablePath))
            return new(true, $"Game library ({name})");

        if (info.IsFullscreen)
            return new(true, $"Fullscreen ({name})");

        return new(false, $"Desktop app ({name})");
    }

    public static bool IsKnownGamePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var lower = path.ToLowerInvariant().Replace('/', '\\');

        bool matchesLibrary = false;
        foreach (var hint in GamePathHints)
        {
            if (lower.Contains(hint, StringComparison.Ordinal))
            {
                matchesLibrary = true;
                break;
            }
        }
        if (!matchesLibrary) return false;

        foreach (var ignored in IgnoredPathTokens)
        {
            if (lower.Contains(ignored, StringComparison.Ordinal))
                return false;
        }
        return true;
    }
}
