using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FancySchmancyZones;

/// <summary>A window position/size in screen pixels.</summary>
public readonly record struct Rect(int X, int Y, int W, int H);

/// <summary>One remembered window inside a locked layout.</summary>
public sealed class SavedWindow
{
    public string Title { get; set; } = "";
    public string Process { get; set; } = "";

    // Full path to the program's .exe, captured at lock time so we can relaunch it later.
    public string ExePath { get; set; } = "";

    // For Chrome/Edge: the profile folder this window used (e.g. "Profile 10"), so we relaunch
    // the right profile and drop it in the right spot. Empty for non-browser windows.
    public string Profile { get; set; } = "";

    public Rect Bounds { get; set; }

    // Live handle for this session only — never persisted (handles are not stable across restarts).
    [JsonIgnore] public IntPtr Hwnd { get; set; }
}

/// <summary>A named, locked layout: a set of windows and where they belong.</summary>
public sealed class LockedLayout
{
    public string Name { get; set; } = "";
    public List<SavedWindow> Windows { get; set; } = new();
}

/// <summary>What a double-tap of Ctrl does.</summary>
public enum FlipMode
{
    /// <summary>Step through the layouts top-to-bottom, in list order (the original behavior).</summary>
    InOrder,
    /// <summary>Jump to the most recently used layout — so you bounce between the two you use most.</summary>
    MostRecent,
    /// <summary>Show every layout on screen as a clickable card and let you pick one.</summary>
    PickCards
}

/// <summary>
/// A keyboard shortcut the user made by right-clicking a shape in the Arrange windows menu:
/// "these keys arrange THAT app (or browser profile, or all windows) in THAT shape".
/// </summary>
public sealed class ArrangeHotkey
{
    public const int ModAlt = 1, ModCtrl = 2, ModShift = 4;   // RegisterHotKey's own flags

    // What to arrange. Process "" = all windows; Profile "" = the whole app. Profile is the
    // browser profile's group key (see BrowserProfiles.ProfileOf), stable across restarts.
    public string Process { get; set; } = "";
    public string Profile { get; set; } = "";

    // What the menu called it when the shortcut was made ("Windows Terminal Host"), so it can
    // still be listed and removed when that app isn't open.
    public string Label { get; set; } = "";

    public Arrange.Shape Shape { get; set; }
    public int Modifiers { get; set; }
    public int Vk { get; set; }

    [JsonIgnore] public string KeysText => Describe(Modifiers, Vk);
    [JsonIgnore] public string ShapeText => ShapeName(Shape);

    public bool IsFor(string? process, string? profile, Arrange.Shape shape) =>
        Shape == shape
        && string.Equals(Process, process ?? "", StringComparison.OrdinalIgnoreCase)
        && Profile == (profile ?? "");

    public static string ShapeName(Arrange.Shape shape) => shape switch
    {
        Arrange.Shape.SideBySide => "Side by side",
        _ => shape.ToString()
    };

    /// <summary>"Ctrl+Alt+1" — the same style the rest of the app uses for its shortcuts.</summary>
    public static string Describe(int modifiers, int vk)
    {
        var parts = new List<string>();
        if ((modifiers & ModCtrl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");
        parts.Add(KeyName(vk));
        return string.Join("+", parts);
    }

    public static string KeyName(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),          // 0-9
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),          // A-Z
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),              // F1-F24
        >= 0x60 and <= 0x69 => "Num " + (vk - 0x60),           // number pad 0-9
        0x6A => "Num *", 0x6B => "Num +", 0x6D => "Num -", 0x6E => "Num .", 0x6F => "Num /",
        0x08 => "Backspace", 0x09 => "Tab", 0x0D => "Enter", 0x1B => "Esc", 0x20 => "Space",
        0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
        0x2D => "Insert", 0x2E => "Delete", 0x13 => "Pause",
        0xBA => ";", 0xBB => "=", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", 0xC0 => "`",
        0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'",
        _ => "Key " + vk
    };
}

/// <summary>User-adjustable app behavior, persisted alongside layouts.</summary>
public sealed class AppSettings
{
    public bool ArrangeGroupByApp { get; set; } = false;
    public bool ArrangeGridDownFirst { get; set; } = false;
    public string ArrangeTarget { get; set; } = "all";
    public List<string> ArrangeShortcuts { get; set; } = new();

    // Shortcuts made by right-clicking a shape in the Arrange windows menu.
    public List<ArrangeHotkey> ArrangeHotkeys { get; set; } = new();

    // When on, layouts remember which Chrome/Edge profile each browser window used, and
    // reopen/match that same profile. Turn off to treat all browser windows generically
    // (the pre-0.5.0 behavior) — e.g. if profile detection ever picks the wrong window.
    public bool MatchBrowserProfiles { get; set; } = true;

    // When on, switching to a layout minimizes every open window that ISN'T part of that
    // layout — leftovers from another layout, or anything opened since — so the layout you
    // switch to is never left partly hidden behind something else.
    public bool MinimizeOtherWindows { get; set; } = true;

    // When off (the default), "Open apps + arrange" never auto-launches a terminal/console
    // window — a blank one doesn't reproduce which folder or command was actually running in
    // it, so it's not useful, just clutter. Already-open terminal windows are still matched
    // and repositioned normally either way. Turn on only if you'd rather have blank ones open.
    public bool LaunchTerminalApps { get; set; } = false;

    // What a double-tap of Ctrl does. Defaults to showing the on-screen card picker.
    public FlipMode DoubleTapCtrl { get; set; } = FlipMode.PickCards;

    // When on, switching to a layout also switches each of its browser windows back to the TAB it
    // was saved on (a window's saved title IS its tab at save time; we re-select that tab in the
    // window's tab strip if it's still open). Off = windows are placed but tabs are left alone.
    public bool RestoreBrowserTab { get; set; } = true;

    // When on, a layout's Chrome/Edge window that can't be found by its exact page is filled with
    // any other open window of the SAME browser profile. Browser windows change title as you switch
    // tabs and same-profile windows can't be told apart, so this places your browser windows even
    // when the page has changed since you locked the layout. Off = browser windows only ever match
    // by their exact page (safer, but a re-tabbed window won't be placed).
    public bool LooseBrowserMatch { get; set; } = true;

    // What right-clicking a card in the picker does. Off (the default, and what every existing
    // install keeps) opens the little menu — Switch / Update / Rename / Delete. On makes a QUICK
    // right-click go straight to "update this layout to my current windows", because that's the one
    // people reach for constantly and the menu is a second click every time; HOLDING the right
    // button for half a second still opens the full menu, so nothing is lost.
    // Either way, right-clicking the BACKDROP still offers "save as a new layout".
    public bool PickerRightClickUpdates { get; set; } = false;
}

/// <summary>Everything we persist between runs.</summary>
public sealed class AppState
{
    public List<LockedLayout> Layouts { get; set; } = new();
    public AppSettings Settings { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Persist the flip-mode enum as a readable name ("PickCards"), and tolerate reordering.
        Converters = { new JsonStringEnumConverter() }
    };

    // FSZ_DATA_DIR points the whole app at another folder. It exists so the automated checks
    // can run the real save code without ever touching the user's real layouts.
    public static string Dir =>
        Environment.GetEnvironmentVariable("FSZ_DATA_DIR") is { Length: > 0 } overrideDir
            ? overrideDir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FancySchmancyZones");

    public static string FilePath => Path.Combine(Dir, "layouts.json");

    public static AppState Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath), JsonOpts) ?? new AppState();
        }
        catch { /* corrupt or unreadable — start clean rather than crash */ }
        return new AppState();
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOpts));
    }
}
