using FancySchmancyZones;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;

/// <summary>
/// Checks for "right-click a shape to set a keyboard shortcut". Runs the app's REAL handlers
/// against a sandboxed data folder. No windows are arranged and no keys are typed: shortcut
/// delivery is checked by handing the app the same message Windows sends for a hotkey.
/// The test combinations use F21-F24, which no physical keyboard has.
/// </summary>
internal static class HotkeyChecks
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const Keys TestKeys = Keys.Control | Keys.Alt | Keys.Shift | Keys.F22;      // mods 7, vk 0x85
    const Keys OtherKeys = Keys.Control | Keys.Alt | Keys.Shift | Keys.F23;     // mods 7, vk 0x86
    static readonly Assembly App = typeof(Arrange).Assembly;
    static void Require(bool passed, string name) => Check.Require(passed, name);

    internal static void Run(string sandbox)
    {
        Model();
        CaptureRules();
        Registration();
        RealMenuFlow(sandbox);
        KeyRouting();
        Previews();
        MenuPictures();
        Console.WriteLine("PASS: shortcut naming, saving, capture rules, registration, suspend/resume, right-click flow (add, change, clash, remove).");
    }

    static void Model()
    {
        Require(ArrangeHotkey.Describe(3, 0x31) == "Ctrl+Alt+1", "names Ctrl+Alt+1");
        Require(ArrangeHotkey.Describe(7, 0x4C) == "Ctrl+Alt+Shift+L", "names Ctrl+Alt+Shift+L");
        Require(ArrangeHotkey.Describe(2, 0x74) == "Ctrl+F5", "names Ctrl+F5");
        Require(ArrangeHotkey.ShapeName(Arrange.Shape.SideBySide) == "Side by side", "shape wording");
        var h = new ArrangeHotkey { Process = "WindowsTerminal", Shape = Arrange.Shape.SideBySide, Modifiers = 3, Vk = 0x31 };
        Require(h.IsFor("windowsterminal", null, Arrange.Shape.SideBySide), "matches its app, any letter case");
        Require(!h.IsFor("WindowsTerminal", null, Arrange.Shape.Grid), "a different shape is a different shortcut");
        Require(!h.IsFor("WindowsTerminal", "Chrome.Profile1", Arrange.Shape.SideBySide), "a profile is a different shortcut");
        Require(!h.IsFor(null, null, Arrange.Shape.SideBySide), "all-windows is a different shortcut");

        // Same options the app saves with.
        var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        var state = new AppState();
        state.Settings.ArrangeHotkeys.Add(h);
        string json = JsonSerializer.Serialize(state, options);
        Require(json.Contains("\"SideBySide\"") && !json.Contains("KeysText"), "saved readably, no derived fields");
        var back = JsonSerializer.Deserialize<AppState>(json, options)!.Settings.ArrangeHotkeys.Single();
        Require(back.IsFor("WindowsTerminal", null, Arrange.Shape.SideBySide) && back.KeysText == "Ctrl+Alt+1", "shortcut survives save and load");
        // A settings file written before this feature has no such list.
        var old = JsonSerializer.Deserialize<AppState>("{\"Layouts\":[],\"Settings\":{\"ArrangeTarget\":\"all\"}}", options)!;
        Require(old.Settings.ArrangeHotkeys.Count == 0, "older settings file loads with no shortcuts");
    }

    static Form NewDialog(string target, string shape, int modifiers, int vk, Func<int, int, string?> conflict)
    {
        var type = App.GetType("FancySchmancyZones.HotkeyForm")!;
        return (Form)Activator.CreateInstance(type, Private, null, new object[] { target, shape, modifiers, vk, conflict }, null)!;
    }
    static string? Capture(Form dialog, Keys keys) =>
        (string?)dialog.GetType().GetMethod("TryCapture", Private)!.Invoke(dialog, new object[] { keys });
    static T Get<T>(object target, string property) =>
        (T)target.GetType().GetProperty(property, Private)!.GetValue(target)!;
    static Button SaveButton(Form dialog) => (Button)dialog.AcceptButton!;

    static void CaptureRules()
    {
        using var dialog = NewDialog("Windows Terminal Host", "Side by side", 0, 0,
            (m, vk) => m == 7 && vk == 0x87 ? "taken by this app" : null);   // pretend F24 is ours
        Require(!Get<bool>(dialog, "CanSave"), "nothing to save until keys are pressed");
        dialog.Show(); SaveButton(dialog).PerformClick(); Application.DoEvents();
        Require(dialog.Visible && dialog.DialogResult == DialogResult.None, "pressing Save with no keys does nothing");
        dialog.Hide();
        Require(Capture(dialog, Keys.A) != null, "a bare letter is refused");
        Require(Capture(dialog, Keys.Shift | Keys.A) != null, "Shift+letter is refused");
        Require(Capture(dialog, Keys.Control | Keys.C) != null, "Ctrl+C is refused (would break copy everywhere)");
        Require(Capture(dialog, Keys.Alt | Keys.F4) != null, "Alt+F4 is refused");
        Require(Capture(dialog, Keys.Control | Keys.Alt | Keys.Delete) != null, "Ctrl+Alt+Delete is refused");
        Require(Capture(dialog, Keys.Control | Keys.Alt | Keys.Shift | Keys.F24) == "taken by this app", "a clash inside the app is reported in its own words");
        Require(!Get<bool>(dialog, "CanSave") && Get<int>(dialog, "Vk") == 0, "a refused combination can't be saved");

        Require(Capture(dialog, TestKeys) == null, "a free combination is accepted");
        Require(Get<bool>(dialog, "CanSave") && Get<int>(dialog, "Modifiers") == 7 && Get<int>(dialog, "Vk") == 0x85, "accepted combination is ready to save");
        Require(Capture(dialog, Keys.Control | Keys.F21) == null, "one of Ctrl/Alt is enough with an F key");

        // Something else on the PC already holds a combination.
        using var other = new Form();
        Require(RegisterHotKey(other.Handle, 1, 7, 0x86), "test could reserve a combination");
        try
        {
            string? problem = Capture(dialog, OtherKeys);
            Require(problem != null && problem.Contains("Another program"), "a combination another program holds is refused");
            Require(!Get<bool>(dialog, "CanSave"), "…and can't be saved");
        }
        finally { UnregisterHotKey(other.Handle, 1); }
        Require(Capture(dialog, OtherKeys) == null, "…and is accepted once that program lets go");
        Require(IsFree(7, 0x86) && IsFree(7, 0x85), "checking a combination doesn't leave it reserved");
    }

    /// <summary>True if nothing on the PC currently holds this combination.</summary>
    static bool IsFree(int modifiers, int vk)
    {
        using var probe = new Form();
        if (!RegisterHotKey(probe.Handle, 9, (uint)modifiers, vk)) return false;
        UnregisterHotKey(probe.Handle, 9);
        return true;
    }

    static object NewShortcuts(Action<string> fixedHit, Action<ArrangeHotkey> customHit) =>
        Activator.CreateInstance(App.GetType("FancySchmancyZones.ArrangeShortcuts")!, Private, null,
            new object[] { fixedHit, customHit }, null)!;
    static List<string> Apply(object shortcuts, IEnumerable<string> enabled, IEnumerable<ArrangeHotkey> custom) =>
        (List<string>)shortcuts.GetType().GetMethod("Apply", Private)!.Invoke(shortcuts, new object[] { enabled, custom })!;
    static void PressHotkeyId(object shortcuts, int id) =>
        SendMessage(((NativeWindow)shortcuts).Handle, 0x0312, (IntPtr)id, IntPtr.Zero);

    static void Registration()
    {
        ArrangeHotkey? hit = null;
        var shortcuts = NewShortcuts(_ => { }, h => hit = h);
        try
        {
            var mine = new ArrangeHotkey { Process = "WindowsTerminal", Label = "Windows Terminal Host", Shape = Arrange.Shape.SideBySide, Modifiers = 7, Vk = 0x85 };
            Require(Apply(shortcuts, Array.Empty<string>(), new[] { mine }).Count == 0, "a free shortcut registers");
            Require(!IsFree(7, 0x85), "Windows now holds the shortcut for the app");
            PressHotkeyId(shortcuts, 100);
            Require(ReferenceEquals(hit, mine), "pressing it reaches the right arrangement");

            // Another program already has the keys: reported, not silently dropped.
            using var other = new Form();
            Require(RegisterHotKey(other.Handle, 1, 7, 0x86), "test could reserve a combination");
            var blocked = new ArrangeHotkey { Label = "All windows", Shape = Arrange.Shape.Grid, Modifiers = 7, Vk = 0x86 };
            var failed = Apply(shortcuts, Array.Empty<string>(), new[] { mine, blocked });
            UnregisterHotKey(other.Handle, 1);
            Require(failed.Count == 1 && failed[0] == "Ctrl+Alt+Shift+F23 — All windows: Grid", "a blocked shortcut is named in the report");
            Require(!IsFree(7, 0x85), "the others still work");

            shortcuts.GetType().GetMethod("Suspend", Private)!.Invoke(shortcuts, null);
            Require(IsFree(7, 0x85), "suspending lets go of every shortcut");
            hit = null; PressHotkeyId(shortcuts, 100);
            Require(hit == null, "nothing fires while suspended");
            Require(Apply(shortcuts, Array.Empty<string>(), Array.Empty<ArrangeHotkey>()).Count == 0 && IsFree(7, 0x85), "removing a shortcut frees its keys");
        }
        finally { ((IDisposable)shortcuts).Dispose(); }

        var type = App.GetType("FancySchmancyZones.ArrangeShortcuts")!;
        string? Using(string[] enabled, int m, int vk) => (string?)type.GetMethod("EnabledChoiceUsing", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { enabled, m, vk });
        Require(Using(new[] { "side" }, 3, 0x53)!.Contains("Side by side"), "an enabled built-in shortcut is recognised");
        Require(Using(Array.Empty<string>(), 3, 0x53) == null, "a switched-off built-in doesn't block its keys");
        Require(Using(new[] { "side" }, 7, 0x53) == null, "different modifier keys don't clash");
    }

    /// <summary>
    /// The real tray handlers, on an isolated app object: right-click a shape -> the shortcut
    /// window opens -> keys accepted -> saved, registered, shown in the menu; then clash,
    /// change and remove. The right-click is replayed as the same three events the menu raises.
    /// </summary>
    static void RealMenuFlow(string sandbox)
    {
        var trayType = App.GetType("FancySchmancyZones.TrayContext")!;
        object tray = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(trayType);
        using var sync = new Form { ShowInTaskbar = false };
        _ = sync.Handle;
        using var menu = new ContextMenuStrip();
        var state = new AppState();
        ArrangeHotkey? fired = null;
        var shortcuts = NewShortcuts(_ => { }, h => fired = h);
        trayType.GetField("_sync", Private)!.SetValue(tray, sync);
        trayType.GetField("_menu", Private)!.SetValue(tray, menu);
        trayType.GetField("_state", Private)!.SetValue(tray, state);
        trayType.GetField("_arrangeShortcuts", Private)!.SetValue(tray, shortcuts);
        var dialogField = trayType.GetField("_hotkeyDialog", Private)!;

        ToolStripMenuItem Shape(string name, string? process, Arrange.Shape shape) =>
            (ToolStripMenuItem)trayType.GetMethod("ShapeItem", Private)!.Invoke(tray,
                new object?[] { ArrangeHotkey.ShapeName(shape), name, process, null, shape })!;

        // Opens the window by right-clicking "item", runs "inside" while it is up, then returns.
        void RightClick(ToolStripMenuItem item, Action<Form> inside, string step)
        {
            var root = new ToolStripMenuItem("Arrange windows");
            root.DropDownItems.Add(item);
            menu.Items.Clear(); menu.Items.Add(root);
            menu.Show(new Point(-20000, -20000));
            root.ShowDropDown();
            Application.DoEvents();
            Require(item.GetCurrentParent() is { Visible: true }, step + ": shape is showing in the open submenu");

            Exception? failure = null; bool ran = false;
            using var inspect = new System.Windows.Forms.Timer { Interval = 80 };
            inspect.Tick += (_, _) =>
            {
                inspect.Stop();
                Form? dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.GetType().Name == "HotkeyForm");
                try
                {
                    Require(dialog is { Visible: true }, step + ": right-click opens the shortcut window");
                    Require(!menu.Visible, step + ": menu closed first");
                    Require(GetWindow(dialog!.Handle, 4) == sync.Handle, step + ": owned by the permanent window");
                    Require(ReferenceEquals(dialogField.GetValue(tray), dialog), step + ": app knows the window is open");
                    inside(dialog);
                    ran = true;
                }
                catch (Exception ex) { failure = ex; }
                finally { if (dialog is { IsDisposed: false, DialogResult: DialogResult.None }) { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); } }
            };

            // A right-click, fed in at the exact point the menu hands a real one to the item — so
            // WinForms itself decides what follows (including the Click it raises for the right
            // button). If that Click were NOT skipped it would start a real arrange — which, on
            // this bare app object, throws before touching any window. So getting past these
            // lines is itself the proof that a right-click never arranges.
            var right = new MouseEventArgs(MouseButtons.Right, 1, 0, 0, 0);
            bool clickRaised = false;
            item.Click += (_, _) => clickRaised = true;
            Fire(item, "MouseDown", right);
            Fire(item, "MouseUp", right);
            Console.WriteLine($"  {step}: right-click raised Click = {clickRaised}");
            Fire(item, "MouseDown", right);
            Fire(item, "MouseUp", right);   // a second right-click before it opens must not open two
            Require(!Application.OpenForms.Cast<Form>().Any(f => f.GetType().Name == "HotkeyForm"), step + ": opening waits for the click to finish");
            inspect.Start();
            Application.DoEvents();
            if (failure != null) throw failure;
            Require(ran, step + ": window was inspected");
            Require(dialogField.GetValue(tray) == null, step + ": closed window is forgotten");
        }

        try
        {
            // 1. Add: Windows Terminal -> Side by side.
            var side = Shape("Windows Terminal Host", "WindowsTerminal", Arrange.Shape.SideBySide);
            Require(string.IsNullOrEmpty(side.ShortcutKeyDisplayString), "no keys shown before a shortcut exists");
            RightClick(side, dialog =>
            {
                Require(!AllButtons(dialog).Any(b => b.Text == "Remove shortcut"), "no Remove button on a new shortcut");
                Require(Capture(dialog, TestKeys) == null, "keys accepted");
                SaveButton(dialog).PerformClick();
            }, "add");
            var saved = state.Settings.ArrangeHotkeys.Single();
            Require(saved.IsFor("WindowsTerminal", null, Arrange.Shape.SideBySide) && saved.Label == "Windows Terminal Host" && saved.KeysText == "Ctrl+Alt+Shift+F22", "shortcut stored against the right app and shape");
            Require(File.ReadAllText(Path.Combine(sandbox, "layouts.json")).Contains("ArrangeHotkeys"), "written to the settings file (sandbox copy)");
            Require(!IsFree(7, 0x85), "live straight away, no restart");
            PressHotkeyId(shortcuts, 100);
            Require(ReferenceEquals(fired, saved), "pressing the keys runs that arrangement");
            Require(Shape("Windows Terminal Host", "WindowsTerminal", Arrange.Shape.SideBySide).ShortcutKeyDisplayString == "Ctrl+Alt+Shift+F22", "menu now shows the keys beside the shape");
            Require(string.IsNullOrEmpty(Shape("Windows Terminal Host", "WindowsTerminal", Arrange.Shape.Grid).ShortcutKeyDisplayString), "other shapes are unaffected");

            // 2. Cancel leaves everything as it was — including the shortcut being switched back on.
            RightClick(Shape("Windows Terminal Host", "WindowsTerminal", Arrange.Shape.SideBySide), dialog =>
            {
                Require(IsFree(7, 0x85), "shortcuts are off while the window is open");
                Require(Capture(dialog, TestKeys) == null, "its own current keys are still accepted");
                Require(Capture(dialog, OtherKeys) == null, "new keys accepted");
            }, "cancel");
            Require(state.Settings.ArrangeHotkeys.Single().Vk == 0x85 && !IsFree(7, 0x85) && IsFree(7, 0x86), "cancel changes nothing and the shortcut works again");

            // 3. A second target can't take keys that are already used.
            state.Settings.ArrangeShortcuts.Add("side");
            RightClick(Shape("All windows", null, Arrange.Shape.Grid), dialog =>
            {
                string? clash = Capture(dialog, TestKeys);
                Require(clash != null && clash.Contains("Windows Terminal Host: Side by side"), "told which shortcut already has those keys");
                clash = Capture(dialog, Keys.Control | Keys.Alt | Keys.S);
                Require(clash != null && clash.Contains("Side by side current app"), "told when a built-in shortcut has those keys");
                clash = Capture(dialog, Keys.Control | Keys.Alt | Keys.Shift | Keys.L);
                Require(clash != null && clash.Contains("lock or flip"), "told when it is the app's lock/flip shortcut");
                Require(!Get<bool>(dialog, "CanSave"), "none of those can be saved");
            }, "clash");
            state.Settings.ArrangeShortcuts.Clear();
            Require(state.Settings.ArrangeHotkeys.Count == 1, "clashes saved nothing");

            // 4. Change the keys.
            RightClick(Shape("Windows Terminal Host", "WindowsTerminal", Arrange.Shape.SideBySide), dialog =>
            {
                Require(Capture(dialog, OtherKeys) == null, "new keys accepted");
                SaveButton(dialog).PerformClick();
            }, "change");
            Require(state.Settings.ArrangeHotkeys.Single().Vk == 0x86 && IsFree(7, 0x85) && !IsFree(7, 0x86), "changed: old keys freed, new keys live, still one shortcut");

            // 5. Remove it.
            RightClick(Shape("Windows Terminal Host", "WindowsTerminal", Arrange.Shape.SideBySide), dialog =>
            {
                var remove = AllButtons(dialog).FirstOrDefault(b => b.Text == "Remove shortcut");
                Require(remove != null, "existing shortcut offers Remove");
                remove!.PerformClick();
            }, "remove");
            Require(state.Settings.ArrangeHotkeys.Count == 0 && IsFree(7, 0x86), "removed: gone from settings and keys freed");
            Require(!File.ReadAllText(Path.Combine(sandbox, "layouts.json")).Contains("WindowsTerminal"), "removed from the settings file");
        }
        finally { ((IDisposable)shortcuts).Dispose(); }
    }

    /// <summary>Keys arrive at the window through ProcessCmdKey; check what it does with each kind.</summary>
    static void KeyRouting()
    {
        using var dialog = NewDialog("Windows Terminal Host", "Side by side", 0, 0, (_, _) => null);
        dialog.StartPosition = FormStartPosition.Manual; dialog.Location = new Point(-20000, -20000);
        dialog.Show(); Application.DoEvents();
        var route = dialog.GetType().GetMethod("ProcessCmdKey", Private)!;
        bool Press(Keys keys) => (bool)route.Invoke(dialog, new object[] { new Message(), keys })!;
        string Shown() => ((Label)dialog.Controls.Find("keybox", true).Single()).Text;

        Require(Press(Keys.ControlKey | Keys.Control) && Shown() == "Ctrl + …", "holding Ctrl shows progress and is swallowed");
        Require(Press(Keys.Menu | Keys.Control | Keys.Alt) && Shown() == "Ctrl + Alt + …", "adding Alt shows progress (and doesn't open the window menu)");
        Require(!Get<bool>(dialog, "CanSave"), "modifier keys alone are not a shortcut");
        Require(Press(TestKeys) && Get<bool>(dialog, "CanSave") && Shown() == "Ctrl + Alt + Shift + F22", "a full combination typed at the window is captured");
        Require(Press(Keys.ShiftKey | Keys.Shift) && Shown() == "Ctrl + Alt + Shift + F22", "touching a modifier afterwards keeps the captured keys");
        // Esc and Enter must be left alone here so the window's own handling (the step WinForms
        // runs next for a real key press) still cancels and saves.
        var dialogKey = typeof(Form).GetMethod("ProcessDialogKey", Private)!;
        Require(!Press(Keys.Enter) && !Press(Keys.Escape) && !Press(Keys.Tab), "Enter, Esc and Tab are left to the window");
        Require(dialog.DialogResult == DialogResult.None, "…and nothing has closed it yet");
        dialogKey.Invoke(dialog, new object[] { Keys.Enter });
        Require(dialog.DialogResult == DialogResult.OK, "Enter saves once keys are captured");
        dialog.DialogResult = DialogResult.None;
        dialogKey.Invoke(dialog, new object[] { Keys.Escape });
        Require(dialog.DialogResult == DialogResult.Cancel, "Esc cancels");
        dialog.Hide();
    }

    /// <summary>Pictures of the REAL Arrange windows menu, built by the real code from whatever
    /// is open right now, with two sample shortcuts so the keys column and "Your shortcuts" show.
    /// Read-only: nothing is registered, saved or arranged.</summary>
    static void MenuPictures()
    {
        var trayType = App.GetType("FancySchmancyZones.TrayContext")!;
        object tray = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(trayType);
        var state = new AppState();
        state.Settings.ArrangeHotkeys.Add(new ArrangeHotkey { Process = "WindowsTerminal", Label = "Windows Terminal Host", Shape = Arrange.Shape.SideBySide, Modifiers = 3, Vk = 0x31 });
        state.Settings.ArrangeHotkeys.Add(new ArrangeHotkey { Label = "All windows", Shape = Arrange.Shape.Grid, Modifiers = 7, Vk = 0x47 });
        trayType.GetField("_state", Private)!.SetValue(tray, state);
        using var menu = new ContextMenuStrip();
        var root = new ToolStripMenuItem("Arrange windows");
        menu.Items.Add(root);
        trayType.GetMethod("PopulateArrangeMenu", Private)!.Invoke(tray, new object[] { root });

        var items = root.DropDownItems.OfType<ToolStripMenuItem>().ToList();
        Console.WriteLine("  Arrange menu: " + string.Join(" | ", items.Select(i => i.Text)));
        var mine = items.Single(i => i.Text == "Your shortcuts");
        Require(mine.DropDownItems.OfType<ToolStripMenuItem>().Count(i => i.Enabled) == 2, "Your shortcuts lists both");
        var allGrid = items.First(i => i.Text!.StartsWith("All windows")).DropDownItems.OfType<ToolStripMenuItem>().First(i => i.Text == "Grid");
        Require(allGrid.ShortcutKeyDisplayString == "Ctrl+Alt+Shift+G", "All windows -> Grid shows its keys");
        var app = items.FirstOrDefault(i => i.Text!.StartsWith("Windows Terminal")) ?? items[0];
        Console.WriteLine($"  Pictured app entry: {app.Text} -> " + string.Join(" | ", app.DropDownItems.OfType<ToolStripMenuItem>().Select(i => $"{i.Text} [{i.ShortcutKeyDisplayString}]")));

        menu.Show(new Point(40, 40));
        root.ShowDropDown();
        foreach (var (item, name) in new[] { (app, "menu-app"), (mine, "menu-yours") })
        {
            item.ShowDropDown();
            Application.DoEvents();
            Snap(root.DropDown, "menu-arrange-" + name);
            Snap(item.DropDown, name);
            item.HideDropDown();
        }
        menu.Close();
    }

    static void Snap(Control control, string name)
    {
        using var bitmap = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        bitmap.Save(Path.Combine(AppContext.BaseDirectory, name + ".png"));
    }

    static IEnumerable<Button> AllButtons(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(c => c is Button b ? new[] { b } : AllButtons(c));

    static void Fire(ToolStripItem item, string what, EventArgs args)
    {
        var kind = typeof(ToolStripItem).Assembly.GetType("System.Windows.Forms.ToolStripItemEventType")!;
        var fire = typeof(ToolStripItem).GetMethod("FireEvent", Private, null, new[] { typeof(EventArgs), kind }, null)!;
        fire.Invoke(item, new object[] { args, Enum.Parse(kind, what) });
    }

    /// <summary>Pictures of each state in both themes, plus a nothing-is-clipped check.</summary>
    static void Previews()
    {
        var states = new (string Name, int Mods, int Vk, Keys? Press)[]
        {
            ("new", 0, 0, null),
            ("accepted", 0, 0, TestKeys),
            ("refused", 0, 0, Keys.Control | Keys.C),
            ("existing", 3, 0x31, null),
        };
        foreach (bool dark in new[] { false, true })
        foreach (var s in states)
        {
            using var dialog = NewDialog("Windows Terminal Host", "Side by side", s.Mods, s.Vk, (_, _) => null);
            dialog.GetType().GetField("_dark", Private)!.SetValue(dialog, dark);
            dialog.StartPosition = FormStartPosition.Manual;
            dialog.Location = new Point(-20000, -20000);
            dialog.Show();
            if (s.Press is Keys press) Capture(dialog, press);
            dialog.GetType().GetMethod("PaintTheme", Private)!.Invoke(dialog, new object[] { dialog });
            Application.DoEvents();
            Bounds(dialog);
            using var bitmap = new Bitmap(dialog.Width, dialog.Height);
            dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            bitmap.Save(Path.Combine(AppContext.BaseDirectory, $"hotkey-{s.Name}-{(dark ? "dark" : "light")}.png"));
            dialog.Hide();
        }
        // A long browser-profile name must wrap, not push the window wide or get cut off.
        using var longName = NewDialog("Google Chrome — a.very.long.profile.name@example-company.com", "Side by side", 0, 0, (_, _) => null);
        longName.StartPosition = FormStartPosition.Manual; longName.Location = new Point(-20000, -20000);
        longName.Show(); Application.DoEvents();
        Bounds(longName);
        using (var bitmap = new Bitmap(longName.Width, longName.Height))
        {
            longName.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            bitmap.Save(Path.Combine(AppContext.BaseDirectory, "hotkey-longname-light.png"));
        }
        longName.Hide();
    }

    static void Bounds(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            Require(parent.ClientRectangle.Contains(child.Bounds), $"clipped {child.GetType().Name}: {child.Text} {child.Bounds} inside {parent.ClientRectangle}");
            Bounds(child);
        }
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, int vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
}
