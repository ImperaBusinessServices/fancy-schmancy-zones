using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FancySchmancyZones;

/// <summary>
/// "Press the keys you want" — opened by right-clicking a shape in the Arrange windows menu.
/// It only collects a key combination (or a request to remove the existing one); the caller
/// saves it. Every shortcut this app owns is switched off while this is open, so pressing a
/// combination that's already in use lands here instead of arranging windows.
/// </summary>
internal sealed class HotkeyForm : Form
{
    private const int ProbeId = 0xB0F0;
    private readonly Label _keys = new();
    private readonly Label _status = new();
    private readonly Button _save = new();
    private readonly Func<int, int, string?> _conflict;
    private readonly bool _hadShortcut;
    private bool _dark;
    private bool _error;

    /// <summary>True once a usable combination has been pressed. Save stays clickable-looking
    /// only then; it is never truly disabled, because a disabled button's text can't be
    /// coloured and goes unreadable on the dark theme.</summary>
    internal bool CanSave { get; private set; }

    internal int Modifiers { get; private set; }
    internal int Vk { get; private set; }
    /// <summary>True when the user chose "Remove shortcut" rather than Save.</summary>
    internal bool RemoveRequested { get; private set; }

    /// <param name="conflict">Given (modifiers, key), names what in THIS app already uses that
    /// combination, or null if nothing does.</param>
    internal HotkeyForm(string target, string shape, int modifiers, int vk, Func<int, int, string?> conflict)
    {
        _conflict = conflict;
        _hadShortcut = vk != 0;
        Text = "Keyboard shortcut";
        AutoScaleMode = AutoScaleMode.Font;
        AutoScaleDimensions = new SizeF(7f, 15f);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);

        var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, RowCount = 4, Padding = new Padding(20), Margin = new Padding(0) };
        Controls.Add(layout);

        // Every size below comes from the font, never from fixed pixel counts — the same text
        // is half as big again on a 150% screen, and fixed boxes there cut the words off.
        int line = Font.Height;
        int width = line * 20;
        var keysFont = new Font(Font.FontFamily, 17, FontStyle.Bold);

        var heading = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, line * 2 / 3) };
        heading.Controls.Add(new Label { Text = "Shortcut to arrange", AutoSize = true, Name = "hint",
            Margin = new Padding(0, 0, 0, 2) });
        heading.Controls.Add(new Label { Text = target, AutoSize = true, MaximumSize = new Size(width, 0),
            Font = new Font(Font.FontFamily, 14, FontStyle.Bold), Margin = new Padding(0, 0, 0, 2) });
        heading.Controls.Add(new Label { Text = shape, AutoSize = true, MaximumSize = new Size(width, 0),
            Font = new Font(Font.FontFamily, 12), Margin = new Padding(0) });
        layout.Controls.Add(heading, 0, 0);

        _keys.AutoSize = false;
        _keys.Size = new Size(width, keysFont.Height * 2);
        _keys.TextAlign = ContentAlignment.MiddleCenter;
        _keys.Font = keysFont;
        _keys.BorderStyle = BorderStyle.FixedSingle;
        _keys.Name = "keybox";
        _keys.Margin = new Padding(0, 0, 0, line / 2);
        layout.Controls.Add(_keys, 0, 1);

        // Always at least two lines tall, so the window doesn't jump as the message changes;
        // free to grow for the rare longer one.
        _status.AutoSize = true;
        _status.MaximumSize = new Size(width, 0);
        _status.MinimumSize = new Size(width, line * 2 + 4);
        _status.Margin = new Padding(0, 0, 0, line * 2 / 3);
        layout.Controls.Add(_status, 0, 2);

        var footer = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, Margin = new Padding(0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        if (_hadShortcut)
        {
            var remove = new Button { Text = "Remove shortcut", AutoSize = true,
                MinimumSize = new Size(96, 36), Anchor = AnchorStyles.Left, Margin = new Padding(0) };
            remove.Click += (_, _) => { RemoveRequested = true; DialogResult = DialogResult.OK; };
            footer.Controls.Add(remove, 0, 0);
        }
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(0) };
        _save.Text = "Save"; _save.Name = "primary";
        _save.AutoSize = true; _save.MinimumSize = new Size(96, 36); _save.Margin = new Padding(8, 0, 0, 0);
        _save.Click += (_, _) => { if (CanSave) DialogResult = DialogResult.OK; };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel,
            AutoSize = true, MinimumSize = new Size(96, 36), Margin = new Padding(0) };
        buttons.Controls.Add(_save); buttons.Controls.Add(cancel);
        footer.Controls.Add(buttons, 1, 0);
        layout.Controls.Add(footer, 0, 3);
        AcceptButton = _save; CancelButton = cancel;

        if (_hadShortcut)
        {
            _keys.Text = Spaced(ArrangeHotkey.Describe(modifiers, vk));
            _status.Text = "That's the shortcut now. Press different keys to change it.";
        }
        else
        {
            _keys.Text = "Press your keys…";
            _status.Text = "Hold Ctrl, Alt or Shift and press a key — for example Ctrl+Alt+1.";
        }

        try { _dark = (int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) == 0; } catch { }
        PaintTheme(this);
    }

    private static string Spaced(string keys) => keys.Replace("+", " + ");

    /// <summary>Every key press comes through here before any button sees it.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        Keys held = keyData & Keys.Modifiers;

        // Ctrl / Alt / Shift on their own: show what's held so far. Swallowed, so a lone Alt
        // doesn't wander off into the window's system menu.
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu)
        {
            if (!CanSave) { _keys.Text = Spaced(ArrangeHotkey.Describe(ToModifiers(held), 0)).Replace("Key 0", "…"); }
            return true;
        }
        if (key is Keys.LWin or Keys.RWin) return base.ProcessCmdKey(ref msg, keyData);

        // The keys a dialog needs for itself keep working: Esc cancels, Enter saves, Tab and
        // Space move between and press the buttons, Alt+F4 closes.
        if (key is Keys.Escape or Keys.Enter or Keys.Tab) return base.ProcessCmdKey(ref msg, keyData);
        if (held == Keys.None && (key is Keys.Space or Keys.Left or Keys.Right or Keys.Up or Keys.Down))
            return base.ProcessCmdKey(ref msg, keyData);
        if (held == Keys.Alt && key == Keys.F4) return base.ProcessCmdKey(ref msg, keyData);

        TryCapture(keyData);
        return true;
    }

    private static int ToModifiers(Keys held) =>
        ((held & Keys.Control) != 0 ? ArrangeHotkey.ModCtrl : 0)
        | ((held & Keys.Alt) != 0 ? ArrangeHotkey.ModAlt : 0)
        | ((held & Keys.Shift) != 0 ? ArrangeHotkey.ModShift : 0);

    /// <summary>Offer a key combination. Returns null if it was accepted (Save is now on), or
    /// the reason it can't be used — which is also what the window is showing.</summary>
    internal string? TryCapture(Keys keyData)
    {
        int vk = (int)(keyData & Keys.KeyCode);
        int modifiers = ToModifiers(keyData & Keys.Modifiers);
        string keys = ArrangeHotkey.Describe(modifiers, vk);
        _keys.Text = Spaced(keys);

        string? problem = Problem(modifiers, vk, keys);
        _error = problem != null;
        if (problem != null)
        {
            Vk = 0; Modifiers = 0;
            _status.Text = problem;
        }
        else
        {
            Vk = vk; Modifiers = modifiers;
            _status.Text = "That one's free. Save to keep it, or press different keys.";
        }
        CanSave = problem == null;
        PaintTheme(this);
        return problem;
    }

    private string? Problem(int modifiers, int vk, string keys)
    {
        bool functionKey = vk is >= 0x70 and <= 0x87;
        bool numberPad = vk is >= 0x60 and <= 0x6F;
        int count = BitOperations.PopCount((uint)modifiers);

        if (vk is 0x1B or 0x0D or 0x09 or 0x5B or 0x5C)
            return "That key can't be part of a shortcut. Try a letter, a number or an F key.";
        if ((modifiers & (ArrangeHotkey.ModCtrl | ArrangeHotkey.ModAlt)) == 0)
            return "Hold Ctrl or Alt as well — on its own that key is needed for typing.";
        if (count < 2 && !functionKey && !numberPad)
            return $"Hold two of Ctrl, Alt and Shift with that key — for example {ArrangeHotkey.Describe(ArrangeHotkey.ModCtrl | ArrangeHotkey.ModAlt, vk)}.";
        if ((modifiers == (ArrangeHotkey.ModCtrl | ArrangeHotkey.ModAlt) && vk == 0x2E)   // Ctrl+Alt+Delete
            || (modifiers == ArrangeHotkey.ModAlt && vk == 0x73))                           // Alt+F4
            return "Windows keeps that one for itself. Try another.";

        string? mine = _conflict(modifiers, vk);
        if (mine != null) return mine;

        // Our own shortcuts are switched off while this window is open, so if Windows refuses
        // the combination now, some OTHER program has it.
        if (!RegisterHotKey(Handle, ProbeId, 0x4000 | (uint)modifiers, vk))
            return $"Another program is already using {Spaced(keys)}. Try a different one.";
        UnregisterHotKey(Handle, ProbeId);
        return null;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetTitleTheme();
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ShowInFront();
    }
    internal void ShowInFront()
    {
        // Same as the settings window: a tray app can be refused the foreground, so raise
        // the window briefly, then let it behave like any other.
        TopMost = true;
        BringToFront();
        Activate();
        TopMost = false;
    }

    private void PaintTheme(Control control)
    {
        control.BackColor = _dark ? Color.FromArgb(28, 31, 40) : Color.FromArgb(247, 248, 250);
        control.ForeColor = _dark ? Color.FromArgb(235, 237, 242) : Color.FromArgb(30, 35, 45);
        if (control.Name == "hint") control.ForeColor = _dark ? Color.FromArgb(185, 194, 213) : Color.FromArgb(82, 91, 110);
        if (control.Name == "keybox") control.BackColor = _dark ? Color.FromArgb(37, 41, 53) : Color.White;
        if (control == _status)
            control.ForeColor = _error ? (_dark ? Color.FromArgb(255, 150, 150) : Color.FromArgb(176, 32, 32))
                : CanSave ? (_dark ? Color.FromArgb(130, 215, 150) : Color.FromArgb(22, 120, 60))
                : (_dark ? Color.FromArgb(185, 194, 213) : Color.FromArgb(82, 91, 110));
        if (control is Button button) { button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = _dark ? Color.Gray : Color.Silver; }
        // Save only looks like the main button once there is something to save; until then
        // it is visibly dimmed (and pressing it does nothing).
        if (control.Name == "primary")
        {
            if (CanSave)
            {
                control.BackColor = _dark ? Color.FromArgb(110, 174, 250) : Color.FromArgb(24, 94, 184);
                control.ForeColor = _dark ? Color.FromArgb(12, 25, 42) : Color.White;
            }
            else control.ForeColor = _dark ? Color.FromArgb(120, 128, 146) : Color.FromArgb(150, 156, 168);
        }
        foreach (Control child in control.Controls) PaintTheme(child);
    }
    private void SetTitleTheme()
    {
        if (!IsHandleCreated) return;
        int dark = _dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
    }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, int vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
