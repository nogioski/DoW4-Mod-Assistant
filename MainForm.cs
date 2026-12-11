using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Dow4Setup
{
    internal sealed class MainForm : Form
    {
        private static readonly Color Good = Color.FromArgb(0, 128, 60);
        private static readonly Color Bad = Color.FromArgb(190, 30, 30);
        private static readonly Color Muted = Color.FromArgb(95, 95, 95);

        // Sizes below are in 96-DPI pixels and scaled with S() so the window looks right on high-DPI screens.
        private static readonly float DpiScale = GetDpiScale();
        private static int S(int px) => (int)Math.Round(px * DpiScale);
        private static float GetDpiScale()
        {
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); }
            catch { return 1f; }
        }

        private ModLoader _loader;
        private bool _busy;

        // Step 1
        private readonly TextBox _pathBox = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, TabStop = false };
        private readonly Button _browseBtn = Btn("Browse…");
        private readonly Label _pathStatus = Lbl("");
        // Step 2
        private readonly Label _loaderStatus = Lbl("");
        private readonly CheckBox _hideConsole = new CheckBox
        {
            Text = "Hide the BepInEx console window (recommended once the first start is done)",
            AutoSize = true, Checked = true, Margin = new Padding(3, 6, 3, 3)
        };
        private readonly Button _installBtn = Btn("Install");
        private readonly Button _toggleBtn = Btn("Turn mods off");
        private readonly Button _uninstallBtn = Btn("Uninstall");
        // Step 3
        // Clicking a row only selects it; a mod is switched on/off with the Enable/Disable button,
        // so a stray click can't turn a mod off by accident.
        private readonly ListView _mods = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
            HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, MinimumSize = new Size(0, S(90))
        };
        private readonly Button _toggleModBtn = Btn("Disable");
        private readonly Button _addBtn = Btn("Add mod…");
        private readonly Button _removeBtn = Btn("Remove");
        private readonly Button _openBtn = Btn("Open mods folder");
        private readonly Button _logBtn = Btn("Open log");
        // Footer
        private readonly ProgressBar _progress = new ProgressBar { Dock = DockStyle.Fill, Visible = false, Height = 16 };
        private readonly Label _status = Lbl("");
        private readonly Button _playBtn = Btn("▶  Start game");
        private bool _launching;

        public MainForm(string initialPath)
        {
            Text = "Dawn of War IV - Mod Assistant" + (IsAdmin() ? " (Administrator)" : "");
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.None; // fonts are in points; pixel sizes go through S()
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(660), S(720));
            MinimumSize = new Size(S(580), S(640));
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = SystemColors.Window;

            BuildLayout();
            WireEvents();
            EnableDragDrop(this);

            var found = GameLocator.Normalize(initialPath) ?? GameLocator.Find();
            SetGame(found);
            if (found == null)
                SetStatus("Couldn't find Dawn of War IV automatically. Click Browse… and pick DawnOfWar4.exe.");
        }

        // ================================================================ layout

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(14, 10, 14, 10),
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var title = new Label
            {
                Text = "Dawn of War IV Mod Assistant", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 15f), Margin = new Padding(0, 0, 0, 2)
            };
            var sub = Lbl("Installs " + ModLoader.PackVersion + " so you can use Dawn of War IV mods. " +
                          "Just follow steps 1 → 3.");
            sub.ForeColor = Muted;
            sub.Margin = new Padding(0, 0, 0, 8);

            // Step 1 — game folder
            var g1 = Group("1.  Find the game");
            var t1 = Table(2);
            t1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t1.Controls.Add(_pathBox, 0, 0);
            t1.Controls.Add(_browseBtn, 1, 0);
            t1.Controls.Add(_pathStatus, 0, 1);
            t1.SetColumnSpan(_pathStatus, 2);
            g1.Controls.Add(t1);

            // Step 2 — loader
            var g2 = Group("2.  Install BepInEx (mod loader)");
            var t2 = Table(1);
            t2.Controls.Add(_loaderStatus);
            t2.Controls.Add(_hideConsole);
            t2.Controls.Add(Flow(_installBtn, _toggleBtn, _uninstallBtn));
            g2.Controls.Add(t2);

            // Step 3 — mods
            var g3 = Group("3.  Add mods");
            g3.AutoSize = false;
            g3.Dock = DockStyle.Fill;
            var t3 = Table(1);
            t3.AutoSize = false;
            t3.Dock = DockStyle.Fill;
            var hint = Lbl("Drag a mod's .zip or .dll file onto this window, or click Add mod…  " +
                           "Select a mod and click Enable or Disable to switch it on or off.");
            hint.ForeColor = Muted;
            t3.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t3.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t3.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t3.Controls.Add(hint, 0, 0);
            t3.Controls.Add(_mods, 0, 1);
            _mods.Columns.Add("Mod");
            _mods.Columns.Add("Status");
            void SizeColumns()
            {
                int status = S(110);
                _mods.Columns[1].Width = status;
                _mods.Columns[0].Width = Math.Max(S(100), _mods.ClientSize.Width - status);
            }
            _mods.Resize += (s, e) => SizeColumns();
            SizeColumns();
            t3.Controls.Add(Flow(_toggleModBtn, _addBtn, _removeBtn, _openBtn, _logBtn), 0, 2);
            g3.Controls.Add(t3);

            var note = Lbl("The first game launch after installing takes a few minutes while BepInEx sets itself up " +
                           "(it needs an internet connection). This is normal and only happens once.\n" +
                           "Mods change the game client. Using them online may be against the game's EULA, so use them at your own risk.");
            note.ForeColor = Muted;
            note.Margin = new Padding(0, 6, 0, 0);

            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // sub
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // g1
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // g2
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // g3
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // progress
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // status
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // note
            root.Controls.Add(title, 0, 0);
            root.Controls.Add(sub, 0, 1);
            root.Controls.Add(g1, 0, 2);
            root.Controls.Add(g2, 0, 3);
            root.Controls.Add(g3, 0, 4);
            root.Controls.Add(_progress, 0, 5);
            var footer = Table(2);
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _status.Anchor = AnchorStyles.Left;
            footer.Controls.Add(_status, 0, 0);
            footer.Controls.Add(_playBtn, 1, 0);
            root.Controls.Add(footer, 0, 6);
            root.Controls.Add(note, 0, 7);
            Controls.Add(root);

            _installBtn.Font = new Font(Font, FontStyle.Bold);
            _installBtn.MinimumSize = new Size(S(140), S(34));
            _playBtn.Font = new Font(Font, FontStyle.Bold);
            _playBtn.MinimumSize = new Size(S(140), S(34));
            new ToolTip().SetToolTip(_playBtn, "Starts Dawn of War IV (through Steam) with the mods that are enabled.");
            new ToolTip().SetToolTip(_hideConsole,
                "Clicking inside the console window can freeze the game until you press Esc.\nLogs are still saved to BepInEx\\LogOutput.log.");
            AcceptButton = _installBtn;

            // Wrap long labels to the window width.
            void Wrap()
            {
                int w = Math.Max(S(200), ClientSize.Width - S(70));
                foreach (var l in new[] { sub, hint, note, _pathStatus, _loaderStatus })
                    l.MaximumSize = new Size(w, 0);
                _status.MaximumSize = new Size(Math.Max(S(120), w - _playBtn.Width - S(10)), 0);
            }
            Resize += (s, e) => Wrap();
            Wrap();
        }

        private static GroupBox Group(string text) => new GroupBox
        {
            Text = text, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 6, 10, 8), Margin = new Padding(0, 4, 0, 6),
            Font = new Font("Segoe UI Semibold", 10f)
        };

        private TableLayoutPanel Table(int cols)
        {
            var t = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = cols, Font = Font
            };
            if (cols == 1) t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return t;
        }

        private static FlowLayoutPanel Flow(params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
            f.Controls.AddRange(cs);
            return f;
        }

        private static Button Btn(string text) => new Button
        {
            Text = text, AutoSize = true, MinimumSize = new Size(S(100), S(30)), Padding = new Padding(6, 0, 6, 0),
            UseVisualStyleBackColor = true
        };

        private static Label Lbl(string text) => new Label { Text = text, AutoSize = true, Margin = new Padding(3, 4, 3, 2) };

        // ================================================================ events

        private void WireEvents()
        {
            _browseBtn.Click += (s, e) => Browse();
            _installBtn.Click += async (s, e) => await Install();
            _toggleBtn.Click += async (s, e) => await ToggleLoader();
            _uninstallBtn.Click += async (s, e) => await Uninstall();
            _hideConsole.CheckedChanged += async (s, e) => await ConsoleChanged();
            _addBtn.Click += async (s, e) => await AddModsDialog();
            _removeBtn.Click += async (s, e) => await RemoveMod();
            _openBtn.Click += (s, e) => OpenFolder();
            _logBtn.Click += (s, e) => OpenLog();
            _playBtn.Click += async (s, e) => await StartGame();
            _toggleModBtn.Click += (s, e) => ToggleSelectedMod();
            _mods.SelectedIndexChanged += (s, e) => UpdateButtons();
            // Coming back to the window after playing: pick up a finished first start.
            Activated += (s, e) => { if (!_busy && !_watching) RefreshAll(); };
            FormClosing += (s, e) =>
            {
                if (_busy) { e.Cancel = true; SetStatus("Please wait until the current task finishes."); }
            };
        }

        private void Browse()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Find DawnOfWar4.exe (in your Steam folder: steamapps\\common\\DawnOfWar4\\DawnOfWar4)",
                Filter = "Dawn of War IV (DawnOfWar4.exe)|DawnOfWar4.exe|All programs (*.exe)|*.exe",
                CheckFileExists = true,
                InitialDirectory = _loader?.Game ?? @"C:\Program Files (x86)\Steam\steamapps\common"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var dir = GameLocator.Normalize(dlg.FileName);
                if (dir == null)
                {
                    Warn("That isn't Dawn of War IV. Please pick the file called DawnOfWar4.exe.\n\n" +
                         "Tip: in Steam, right-click Dawn of War IV → Manage → Browse local files.");
                    return;
                }
                SetGame(dir);
                SetStatus("");
            }
        }

        private void SetGame(string dir)
        {
            _loader = dir == null ? null : new ModLoader(dir);
            _pathBox.Text = dir ?? "";
            _pathBox.Select(_pathBox.Text.Length, 0);
            if (dir == null)
            {
                _pathStatus.Text = "✖  Game not found. Click Browse… and pick DawnOfWar4.exe.";
                _pathStatus.ForeColor = Bad;
            }
            else
            {
                _pathStatus.Text = "✔  Dawn of War IV found.";
                _pathStatus.ForeColor = Good;
                if (_loader.State != LoaderState.NotInstalled)
                    SetCheckSilently(_hideConsole, !_loader.ConsoleEnabled());
                else
                    // Show the console on the first start so the player can see the setup working;
                    // it's hidden automatically once that's done.
                    SetCheckSilently(_hideConsole, false);
            }
            RefreshAll();
        }

        private void RefreshAll()
        {
            var st = _loader?.State ?? LoaderState.NotInstalled;
            switch (st)
            {
                case LoaderState.NotInstalled:
                    _loaderStatus.Text = _loader == null ? "Status: waiting for step 1." : "Status: not installed yet. Click Install.";
                    _loaderStatus.ForeColor = _loader == null ? Muted : SystemColors.ControlText;
                    break;
                case LoaderState.On:
                    ApplyAutoHideConsole();
                    switch (_loader.Setup)
                    {
                        case SetupState.Ready:
                            _loaderStatus.Text = "●  Status: installed, and mods are ON. Ready to play.";
                            _loaderStatus.ForeColor = Good;
                            break;
                        case SetupState.NotStarted:
                            _loaderStatus.Text = "●  Status: installed, and mods are ON. The game hasn't been started with mods yet: " +
                                                 "the first start takes a few minutes while BepInEx sets itself up.";
                            _loaderStatus.ForeColor = Good;
                            break;
                        default:
                            bool running = ModLoader.GameIsRunning();
                            _loaderStatus.Text = running
                                ? "●  Status: first-time setup in progress. Keep the game open until the main menu appears."
                                : "●  Status: the first-time setup didn't finish (the game was probably closed early). " +
                                  "Start the game again and let it finish.";
                            _loaderStatus.ForeColor = Color.FromArgb(170, 110, 0);
                            break;
                    }
                    break;
                case LoaderState.Off:
                    _loaderStatus.Text = "●  Status: installed, but mods are turned OFF (the game runs unmodded).";
                    _loaderStatus.ForeColor = Color.FromArgb(170, 110, 0);
                    break;
            }
            _installBtn.Text = st == LoaderState.NotInstalled ? "Install" : "Repair / Reinstall";
            _toggleBtn.Text = st == LoaderState.Off ? "Turn mods on" : "Turn mods off";

            var keepSelected = SelectedMod?.Name;
            _mods.BeginUpdate();
            _mods.Items.Clear();
            if (_loader != null && st != LoaderState.NotInstalled)
            {
                try
                {
                    foreach (var m in _loader.ListMods())
                    {
                        var row = new ListViewItem(m.ToString()) { Tag = m, UseItemStyleForSubItems = false };
                        row.SubItems.Add("");
                        ShowModState(row);
                        _mods.Items.Add(row);
                        if (m.Name == keepSelected) row.Selected = true;
                    }
                }
                catch (Exception ex) { SetStatus("Couldn't read the mods folder: " + ex.Message); }
            }
            _mods.EndUpdate();
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            var st = _loader?.State ?? LoaderState.NotInstalled;
            bool has = _loader != null, inst = st != LoaderState.NotInstalled;
            _browseBtn.Enabled = !_busy;
            _installBtn.Enabled = !_busy && has;
            _toggleBtn.Enabled = !_busy && inst;
            _uninstallBtn.Enabled = !_busy && inst;
            _hideConsole.Enabled = !_busy && has;
            _mods.Enabled = !_busy && inst;
            _addBtn.Enabled = !_busy && inst;
            var sel = SelectedMod;
            _removeBtn.Enabled = !_busy && inst && sel != null;
            _toggleModBtn.Enabled = !_busy && inst && sel != null;
            _toggleModBtn.Text = sel != null && !sel.Enabled ? "Enable" : "Disable";
            _openBtn.Enabled = !_busy && inst;
            _logBtn.Enabled = !_busy && inst;
            _playBtn.Enabled = !_busy && !_launching && has;
            if (!inst && has && !_busy) _mods.Items.Clear();
        }

        // ================================================================ actions

        private async Task Install()
        {
            bool repair = _loader.State != LoaderState.NotInstalled;
            bool hide = _hideConsole.Checked;
            await Run(repair ? "Repairing…" : "Installing…", true, p =>
            {
                _loader.Install(hide, p);
                // Console shown for a first start that hasn't happened yet: hide it once that's done.
                _loader.SetAutoHideConsole(!hide && _loader.Setup != SetupState.Ready);
            });
            if (_loader.State == LoaderState.On)
            {
                SetStatus(repair ? "✔ Repaired. Your mods and settings were kept."
                                 : "✔ Installed! Now add some mods in step 3, then click Start game.");
                if (!repair)
                    MessageBox.Show(this,
                        "BepInEx (the mod loader) is installed.\n\n" +
                        "Next: add mods in step 3 (drag a mod's .zip onto this window), then click Start game (or start it from Steam as usual).\n\n" +
                        "The FIRST launch takes a few minutes while BepInEx prepares itself. The game may look frozen. Please be patient; it's only once.",
                        "All done", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private async Task ToggleLoader()
        {
            bool turnOn = _loader.State == LoaderState.Off;
            await Run(turnOn ? "Turning mods on…" : "Turning mods off…", false, _ =>
            {
                if (turnOn) _loader.TurnOn(); else _loader.TurnOff();
            });
            SetStatus(_loader.State == LoaderState.On ? "Mods are on." : "Mods are off. The game will start without any mods.");
        }

        private async Task Uninstall()
        {
            var r = MessageBox.Show(this,
                "Remove BepInEx (the mod loader) from Dawn of War IV?\n\n" +
                "Yes: remove everything, including your mods and their settings.\n" +
                "No: remove BepInEx but keep your mods and settings (handy if you'll reinstall later).\n" +
                "Cancel: do nothing.",
                "Uninstall", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r == DialogResult.Cancel) return;
            bool keep = r == DialogResult.No;
            await Run("Uninstalling…", false, _ => _loader.Uninstall(keep));
            if (_loader.State == LoaderState.NotInstalled)
                SetStatus("✔ Uninstalled. The game is back to normal." + (keep ? " (Your mods were kept in the BepInEx folder.)" : ""));
        }

        private async Task ConsoleChanged()
        {
            if (_suppressConsoleEvent) return;
            if (_loader == null || _loader.State == LoaderState.NotInstalled) return; // applied at install time
            bool hide = _hideConsole.Checked;
            await Run("Saving…", false, _ =>
            {
                _loader.SetConsoleEnabled(!hide);
                _loader.SetAutoHideConsole(false); // the player chose; don't change it for them later
            });
            SetStatus(hide ? "The console window will be hidden next time you start the game."
                           : "The console window will be shown next time you start the game. Don't click inside it while playing.");
        }

        private async Task AddModsDialog()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Choose a mod you downloaded",
                Filter = "Mods (*.zip; *.dll)|*.zip;*.dll|All files (*.*)|*.*",
                Multiselect = true,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads"
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) await AddMods(dlg.FileNames);
            }
        }

        private async Task AddMods(string[] files)
        {
            if (_loader == null) { Warn("First do step 1: find the game."); return; }
            if (_loader.State == LoaderState.NotInstalled)
            {
                if (MessageBox.Show(this, "BepInEx (the mod loader) isn't installed yet. Install it now?", "Install first",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                await Install();
                if (_loader.State == LoaderState.NotInstalled) return;
            }
            var added = new System.Collections.Generic.List<string>();
            await Run("Adding mods…", false, _ =>
            {
                foreach (var f in files) added.AddRange(_loader.AddMod(f));
            });
            if (added.Count > 0)
                SetStatus("✔ Added: " + string.Join(", ", added.Distinct()) + ". Start the game to use " +
                          (added.Count == 1 ? "it." : "them."));
        }

        private async Task RemoveMod()
        {
            if (!(SelectedMod is ModEntry m)) return;
            if (MessageBox.Show(this, $"Delete the mod \"{m}\"?\n\n(To keep it but stop using it, click Disable instead.)",
                    "Remove mod", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes) return;
            await Run("Removing…", false, _ => _loader.RemoveMod(m));
            SetStatus($"Removed {m}.");
        }

        private ModEntry SelectedMod =>
            _mods.SelectedItems.Count > 0 ? _mods.SelectedItems[0].Tag as ModEntry : null;

        private static void ShowModState(ListViewItem row)
        {
            var m = (ModEntry)row.Tag;
            var cell = row.SubItems[1];
            cell.Text = m.Enabled ? "●  Enabled" : "○  Disabled";
            cell.ForeColor = m.Enabled ? Good : Muted;
            row.ForeColor = m.Enabled ? SystemColors.WindowText : Muted;
        }

        private void ToggleSelectedMod()
        {
            if (_busy || _mods.SelectedItems.Count == 0) return;
            var row = _mods.SelectedItems[0];
            var m = (ModEntry)row.Tag;
            bool on = !m.Enabled;
            if (!GuardGameClosed()) return;
            try
            {
                _loader.SetModEnabled(m, on);
                RefreshAll(); // the "close the game" prompt may have rebuilt the list, so re-read it
                SetStatus($"{m} is now {(on ? "enabled" : "disabled")}.");
            }
            catch (Exception ex) { HandleError(ex); }
            UpdateButtons();
        }

        private async Task StartGame()
        {
            if (_busy || _launching || _loader == null) return;
            if (ModLoader.GameIsRunning()) { SetStatus("Dawn of War IV is already running."); return; }
            var st = _loader.State;
            bool firstRun = st == LoaderState.On && _loader.Setup != SetupState.Ready;
            try
            {
                bool viaSteam = _loader.StartGame();
                var mods = st == LoaderState.On ? "with mods" : "without mods";
                SetStatus((viaSteam ? $"Starting Dawn of War IV through Steam ({mods})…" : $"Starting Dawn of War IV ({mods})…") +
                          (firstRun ? " The first start with mods takes a few minutes and the game may look frozen. Please wait." : ""));
            }
            catch (Exception ex)
            {
                SetStatus("Couldn't start the game: " + ex.Message);
                Warn("Couldn't start the game:\n\n" + ex.Message + "\n\nYou can start it from Steam as usual instead.");
                return;
            }
            // Steam takes a few seconds to bring the game up; stop a double click from starting it twice.
            _launching = true;
            UpdateButtons();
            await Task.Delay(8000);
            _launching = false;
            UpdateButtons();
            if (firstRun) await WatchFirstStart();
        }

        private bool _watching;

        /// <summary>While the game is open after a first modded start, keep the step 2 status up to date,
        /// so the player sees when setup has finished (and the console gets hidden for next time).</summary>
        private async Task WatchFirstStart()
        {
            if (_watching) return;
            _watching = true;
            try
            {
                // Steam can take a while to bring the game up; then follow it until it closes.
                for (int i = 0; i < 20 && !ModLoader.GameIsRunning(); i++) await Task.Delay(3000);
                while (ModLoader.GameIsRunning())
                {
                    if (!_busy) RefreshStatusOnly();
                    await Task.Delay(3000);
                }
                if (!_busy) RefreshAll();
            }
            finally { _watching = false; }
        }

        private string _lastSeen;

        /// <summary>Refreshes only when the setup state or "game running" changed, so the mod list isn't rebuilt every few seconds.</summary>
        private void RefreshStatusOnly()
        {
            if (_loader == null) return;
            var seen = _loader.Setup + "/" + ModLoader.GameIsRunning();
            if (seen == _lastSeen) return;
            _lastSeen = seen;
            RefreshAll();
        }

        /// <summary>Hides the console once the first start has finished, if it was shown only for that start.</summary>
        private void ApplyAutoHideConsole()
        {
            if (_busy || _loader.Setup != SetupState.Ready || !_loader.AutoHideConsolePending) return;
            try
            {
                _loader.SetConsoleEnabled(false);
                _loader.SetAutoHideConsole(false);
                SetCheckSilently(_hideConsole, true);
                SetStatus("✔ First start finished. The BepInEx console will be hidden from now on (untick the box to show it again).");
            }
            catch { /* game folder not writable right now; try again on the next refresh */ }
        }

        private void OpenFolder()
        {
            Directory.CreateDirectory(_loader.PluginsDir);
            Process.Start("explorer.exe", "\"" + _loader.PluginsDir + "\"");
        }

        private void OpenLog()
        {
            if (!File.Exists(_loader.LogPath))
            {
                Warn("There's no log yet. It's created the first time you start the game with mods on.");
                return;
            }
            Process.Start("notepad.exe", "\"" + _loader.LogPath + "\"");
        }

        // ================================================================ plumbing

        /// <summary>Runs a file operation off the UI thread with a busy state, then refreshes.</summary>
        private async Task Run(string what, bool showProgress, Action<Action<int>> work)
        {
            if (_busy || _loader == null) return;
            if (!GuardGameClosed()) return;
            _busy = true;
            UseWaitCursor = true;
            UpdateButtons();
            SetStatus(what);
            _progress.Value = 0;
            _progress.Visible = showProgress;
            Action<int> report = p => BeginInvoke((Action)(() => _progress.Value = Math.Max(0, Math.Min(100, p))));
            try
            {
                await Task.Run(() => work(report));
            }
            catch (Exception ex)
            {
                HandleError(ex);
            }
            finally
            {
                _busy = false;
                UseWaitCursor = false;
                _progress.Visible = false;
                RefreshAll();
            }
        }

        private bool GuardGameClosed()
        {
            while (ModLoader.GameIsRunning())
            {
                if (MessageBox.Show(this, "Dawn of War IV is running. Please close the game first, then click Retry.",
                        "Close the game", MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry)
                    return false;
            }
            return true;
        }

        private void HandleError(Exception ex)
        {
            if (ex is UserMessageException) { SetStatus(""); Warn(ex.Message); return; }
            if (ex is UnauthorizedAccessException && !IsAdmin())
            {
                SetStatus("Windows didn't allow changes to the game folder.");
                if (MessageBox.Show(this,
                        "Windows didn't allow Mod Assistant to change files in the game folder.\n\n" +
                        "Restart Mod Assistant with administrator rights and try again?",
                        "Permission needed", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    RestartAsAdmin();
                return;
            }
            SetStatus("Something went wrong: " + ex.Message);
            MessageBox.Show(this,
                "Something went wrong:\n\n" + ex.Message +
                "\n\nIf a file is in use, close the game (and any open BepInEx folders or log files), then try again.",
                "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void RestartAsAdmin()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "\"" + (_loader?.Game ?? "") + "\"")
                {
                    UseShellExecute = true, Verb = "runas"
                });
                _busy = false;
                Close();
            }
            catch { /* user clicked No on the UAC prompt */ }
        }

        private static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private void EnableDragDrop(Control c)
        {
            c.AllowDrop = true;
            c.DragEnter += (s, e) =>
            {
                bool ok = !_busy && e.Data.GetDataPresent(DataFormats.FileDrop);
                e.Effect = ok ? DragDropEffects.Copy : DragDropEffects.None;
            };
            c.DragDrop += async (s, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    // Dropping the game exe = choose the game folder.
                    var game = files.Length == 1 ? GameLocator.Normalize(files[0]) : null;
                    if (game != null) { SetGame(game); return; }
                    await AddMods(files);
                }
            };
            foreach (Control child in c.Controls) EnableDragDrop(child);
        }

        private bool _suppressConsoleEvent;

        /// <summary>Sets the checkbox from the config file without writing the config back.</summary>
        private void SetCheckSilently(CheckBox cb, bool value)
        {
            _suppressConsoleEvent = true;
            try { cb.Checked = value; } finally { _suppressConsoleEvent = false; }
        }

        private void SetStatus(string s) => _status.Text = s;
        private void Warn(string msg) => MessageBox.Show(this, msg, "Dawn of War IV Mod Assistant", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}

