using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FancySchmancyZones;

/// <summary>
/// Owns every arrange shortcut registered with Windows: the six fixed Ctrl+Alt ones the user
/// can tick in Arrangement settings, and the ones they make themselves by right-clicking a
/// shape in the Arrange windows menu.
/// </summary>
internal sealed class ArrangeShortcuts : NativeWindow, IDisposable
{
    internal static readonly (string Key, string Label, int Vk)[] Choices =
    {
        ("menu", "Ctrl+Alt+W — Open menu", 0x57),
        ("cascade", "Ctrl+Alt+C — Cascade current app", 0x43),
        ("grid", "Ctrl+Alt+G — Grid current app", 0x47),
        ("side", "Ctrl+Alt+S — Side by side current app", 0x53),
        ("undo", "Ctrl+Alt+Z — Undo arrangement", 0x5A),
        ("all", "Ctrl+Alt+A — Cascade all windows", 0x41)
    };
    private const uint NoRepeat = 0x4000;       // holding the keys down fires once, not a stream
    private const int FirstCustomId = 100;      // ids below this belong to Choices
    private readonly Action<string> _action;
    private readonly Action<ArrangeHotkey>? _custom;
    private readonly HashSet<int> _registered = new();
    private readonly Dictionary<int, ArrangeHotkey> _customRegistered = new();
    internal ArrangeShortcuts(Action<string> action, Action<ArrangeHotkey>? custom = null)
    {
        _action = action;
        _custom = custom;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
    }

    /// <summary>Register exactly these shortcuts (dropping whatever was registered before).
    /// Returns a readable line for each one Windows refused — another app already has it.</summary>
    internal List<string> Apply(IEnumerable<string> enabled, IEnumerable<ArrangeHotkey> custom)
    {
        Suspend();
        var failed = new List<string>();
        var keys = enabled.ToHashSet();
        for (int i = 0; i < Choices.Length; i++)
        {
            if (!keys.Contains(Choices[i].Key)) continue;
            if (RegisterHotKey(Handle, i + 1, NoRepeat | 3, Choices[i].Vk)) _registered.Add(i + 1);
            else failed.Add(Choices[i].Label);
        }
        int id = FirstCustomId;
        foreach (var hotkey in custom)
        {
            if (RegisterHotKey(Handle, id, NoRepeat | (uint)hotkey.Modifiers, hotkey.Vk)) _customRegistered[id] = hotkey;
            else failed.Add($"{hotkey.KeysText} — {hotkey.Label}: {hotkey.ShapeText}");
            id++;
        }
        return failed;
    }

    /// <summary>Let go of every shortcut — used while the "set a shortcut" window is open, so
    /// pressing an existing combination is captured there instead of arranging windows.</summary>
    internal void Suspend()
    {
        foreach (int id in _registered) UnregisterHotKey(Handle, id);
        foreach (int id in _customRegistered.Keys) UnregisterHotKey(Handle, id);
        _registered.Clear();
        _customRegistered.Clear();
    }

    /// <summary>The fixed shortcut already using these keys, if it's switched on.</summary>
    internal static string? EnabledChoiceUsing(IEnumerable<string> enabled, int modifiers, int vk)
    {
        if (modifiers != (ArrangeHotkey.ModCtrl | ArrangeHotkey.ModAlt)) return null;
        var keys = enabled.ToHashSet();
        foreach (var choice in Choices)
            if (choice.Vk == vk && keys.Contains(choice.Key)) return choice.Label;
        return null;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312)
        {
            int id = m.WParam.ToInt32();
            if (_registered.Contains(id)) _action(Choices[id - 1].Key);
            else if (_customRegistered.TryGetValue(id, out var hotkey)) _custom?.Invoke(hotkey);
        }
        base.WndProc(ref m);
    }
    public void Dispose()
    {
        Suspend();
        DestroyHandle();
    }
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, int vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
