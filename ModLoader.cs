using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Dow4Setup
{
    internal enum LoaderState { NotInstalled, On, Off }

    /// <summary>How far BepInEx's one-time setup (generating the interop assemblies on the first
    /// modded start, and again after a game update) has got.</summary>
    internal enum SetupState { NotStarted, Incomplete, Ready }

    internal sealed class ModEntry
    {
        public string Name;      // top-level file or folder name inside plugins / plugins-disabled
        public bool IsFolder;
        public bool Enabled;
        public override string ToString() =>
            IsFolder ? Name : Path.GetFileNameWithoutExtension(Name);
    }

    /// <summary>Everything that touches the game folder. All methods may throw IOException /
    /// UnauthorizedAccessException; the UI turns those into friendly messages.</summary>
    internal sealed class ModLoader
    {
        public const string PackResource = "BepInExPack.zip";
        public const string PackVersion = "BepInEx 6.0.0-be.793 (IL2CPP)";

        // Files the pack puts directly into the game folder (besides the BepInEx\ and dotnet\ folders).
        private static readonly string[] RootFiles = { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt" };

        public string Game { get; }
        public ModLoader(string gameDir) { Game = gameDir; }

        private string BepDir => Path.Combine(Game, "BepInEx");
        private string Proxy => Path.Combine(Game, "winhttp.dll");
        private string ProxyOff => Proxy + ".disabled";
        private string CfgPath => Path.Combine(BepDir, "config", "BepInEx.cfg");
        public string PluginsDir => Path.Combine(BepDir, "plugins");
        public string DisabledDir => Path.Combine(BepDir, "plugins-disabled");
        public string LogPath => Path.Combine(BepDir, "LogOutput.log");
        // BepInEx writes assembly-hash.txt last, once the interop assemblies are all generated.
        private string InteropDoneFile => Path.Combine(BepDir, "interop", "assembly-hash.txt");
        // Present while the console is shown for the first start and should be hidden once it's done.
        private string AutoHideMarker => Path.Combine(BepDir, "config", "dow4-loader.autohide-console");

        /// <summary>NotStarted: the game hasn't run with BepInEx yet. Incomplete: it started, but the
        /// first-time setup hasn't finished (still running, or the game was closed early). Ready: done.</summary>
        public SetupState Setup =>
            File.Exists(InteropDoneFile) ? SetupState.Ready
            : File.Exists(LogPath) ? SetupState.Incomplete
            : SetupState.NotStarted;

        public bool AutoHideConsolePending => File.Exists(AutoHideMarker);

        public void SetAutoHideConsole(bool pending)
        {
            if (pending)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AutoHideMarker));
                File.WriteAllText(AutoHideMarker,
                    "DoW4 Mod Assistant hides the BepInEx console once the first start has finished, then deletes this file.\r\n");
            }
            else if (File.Exists(AutoHideMarker)) File.Delete(AutoHideMarker);
        }

        public static bool GameIsRunning()
        {
            var procs = Process.GetProcessesByName("DawnOfWar4");
            foreach (var p in procs) p.Dispose();
            return procs.Length > 0;
        }

        /// <summary>
        /// Starts the game, through Steam when this install belongs to a Steam library (so Steam's
        /// launch options and overlay apply), otherwise by running the exe. Returns true if Steam was used.
        /// </summary>
        public bool StartGame()
        {
            var appId = GameLocator.SteamAppId(Game);
            if (appId != null)
            {
                Process.Start(new ProcessStartInfo("steam://rungameid/" + appId) { UseShellExecute = true })?.Dispose();
                return true;
            }
            Process.Start(new ProcessStartInfo(Path.Combine(Game, GameLocator.ExeName))
            {
                UseShellExecute = true, WorkingDirectory = Game
            })?.Dispose();
            return false;
        }

        // ---------------------------------------------------------------- loader

        public LoaderState State
        {
            get
            {
                if (!File.Exists(Path.Combine(BepDir, "core", "BepInEx.Unity.IL2CPP.dll"))) return LoaderState.NotInstalled;
                return File.Exists(Proxy) ? LoaderState.On : LoaderState.Off;
            }
        }

        private static ZipArchive OpenPack()
        {
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(PackResource)
                    ?? throw new InvalidOperationException("The BepInEx files are missing from this installer.");
            return new ZipArchive(s, ZipArchiveMode.Read);
        }

        /// <summary>Installs or repairs BepInEx. Keeps existing settings files and mods.</summary>
        public void Install(bool hideConsole, Action<int> progress)
        {
            if (File.Exists(ProxyOff)) File.Delete(ProxyOff); // a fresh install turns mods back on

            using (var zip = OpenPack())
            {
                var files = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
                for (int i = 0; i < files.Count; i++)
                {
                    var e = files[i];
                    var dest = SafeCombine(Game, e.FullName);
                    bool isConfig = e.FullName.StartsWith("BepInEx/config/", StringComparison.OrdinalIgnoreCase);
                    if (!(isConfig && File.Exists(dest)))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        ExtractOver(e, dest);
                    }
                    progress?.Invoke((i + 1) * 100 / files.Count);
                }
            }
            Directory.CreateDirectory(PluginsDir);
            SetConsoleEnabled(!hideConsole);
        }

        public void TurnOff()
        {
            if (!File.Exists(Proxy)) return;
            if (File.Exists(ProxyOff)) File.Delete(ProxyOff);
            File.Move(Proxy, ProxyOff);
        }

        public void TurnOn()
        {
            if (File.Exists(Proxy)) return;
            if (File.Exists(ProxyOff)) { File.Move(ProxyOff, Proxy); return; }
            using (var zip = OpenPack()) ExtractOver(zip.GetEntry("winhttp.dll"), Proxy);
        }

        /// <summary>Removes BepInEx. If keepMods, BepInEx\plugins, plugins-disabled and config stay behind
        /// so a later reinstall picks them up again.</summary>
        public void Uninstall(bool keepMods)
        {
            foreach (var f in RootFiles.Concat(new[] { "winhttp.dll.disabled" }))
            {
                var p = Path.Combine(Game, f);
                if (File.Exists(p)) File.Delete(p);
            }
            DeleteDir(Path.Combine(Game, "dotnet"));

            if (!Directory.Exists(BepDir)) return;
            if (!keepMods) { DeleteDir(BepDir); return; }

            var keep = new[] { "plugins", "plugins-disabled", "config" };
            foreach (var d in Directory.GetDirectories(BepDir))
                if (!keep.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) DeleteDir(d);
            foreach (var f in Directory.GetFiles(BepDir)) File.Delete(f);
        }

        // ---------------------------------------------------------------- console setting

        public bool ConsoleEnabled()
        {
            if (!File.Exists(CfgPath)) return true;
            string section = null;
            foreach (var raw in File.ReadAllLines(CfgPath))
            {
                var line = raw.Trim();
                if (line.StartsWith("[")) { section = line; continue; }
                if (section == "[Logging.Console]" && Regex.IsMatch(line, @"^Enabled\s*="))
                    return line.EndsWith("true", StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }

        /// <summary>The BepInEx console freezes the game if you click inside it (Windows "Select" mode),
        /// so the installer turns it off by default. Logs still go to BepInEx\LogOutput.log.</summary>
        public void SetConsoleEnabled(bool enabled)
        {
            if (!File.Exists(CfgPath)) return;
            var lines = File.ReadAllLines(CfgPath).ToList();
            string section = null;
            bool done = false;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i].Trim();
                if (line.StartsWith("["))
                {
                    if (section == "[Logging.Console]" && !done) { lines.Insert(i, Val()); done = true; break; }
                    section = line; continue;
                }
                if (section == "[Logging.Console]" && Regex.IsMatch(line, @"^Enabled\s*="))
                { lines[i] = Val(); done = true; break; }
            }
            if (!done)
            {
                if (section != "[Logging.Console]") { lines.Add(""); lines.Add("[Logging.Console]"); }
                lines.Add(Val());
            }
            File.WriteAllLines(CfgPath, lines);

            string Val() => "Enabled = " + (enabled ? "true" : "false");
        }

        // ---------------------------------------------------------------- mods

        public List<ModEntry> ListMods()
        {
            var list = new List<ModEntry>();
            void Scan(string dir, bool enabled)
            {
                if (!Directory.Exists(dir)) return;
                foreach (var d in Directory.GetDirectories(dir))
                    if (Directory.EnumerateFiles(d, "*.dll", SearchOption.AllDirectories).Any())
                        list.Add(new ModEntry { Name = Path.GetFileName(d), IsFolder = true, Enabled = enabled });
                foreach (var f in Directory.GetFiles(dir, "*.dll"))
                    list.Add(new ModEntry { Name = Path.GetFileName(f), IsFolder = false, Enabled = enabled });
            }
            Scan(PluginsDir, true);
            Scan(DisabledDir, false);
            return list.OrderBy(m => m.ToString(), StringComparer.OrdinalIgnoreCase).ToList();
        }

        public void SetModEnabled(ModEntry m, bool enabled)
        {
            if (m.Enabled == enabled) return;
            var from = Path.Combine(m.Enabled ? PluginsDir : DisabledDir, m.Name);
            var to = Path.Combine(enabled ? PluginsDir : DisabledDir, m.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            DeletePath(to);
            if (m.IsFolder) Directory.Move(from, to); else File.Move(from, to);
            m.Enabled = enabled;
        }

        public void RemoveMod(ModEntry m) =>
            DeletePath(Path.Combine(m.Enabled ? PluginsDir : DisabledDir, m.Name));

        /// <summary>Installs a mod from a .dll or .zip. Returns the names of what was added.</summary>
        public List<string> AddMod(string file)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".dll")
            {
                var name = Path.GetFileName(file);
                Directory.CreateDirectory(PluginsDir);
                DeletePath(Path.Combine(DisabledDir, name));
                File.Copy(file, Path.Combine(PluginsDir, name), true);
                return new List<string> { Path.GetFileNameWithoutExtension(name) };
            }
            if (ext != ".zip")
                throw new UserMessageException(
                    $"\"{Path.GetFileName(file)}\" isn't a .zip or .dll file.\n\n" +
                    "If it's a .7z or .rar, extract it first (right-click → Extract All / 7-Zip), " +
                    "then drop the .dll inside onto this window.");

            using (var zip = ZipFile.OpenRead(file))
            {
                var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
                if (!entries.Any(e => e.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                    throw new UserMessageException(
                        $"\"{Path.GetFileName(file)}\" doesn't contain any mod files (.dll).\n\n" +
                        "Make sure you downloaded a BepInEx mod for Dawn of War IV.");

                if (entries.Any(e => Regex.IsMatch(e.FullName.Replace('\\', '/'), @"(^|/)BepInEx/core/", RegexOptions.IgnoreCase)))
                    throw new UserMessageException(
                        "That file is the BepInEx mod loader itself, not a mod.\n\n" +
                        "You don't need it: use the Install button above instead.");

                var added = new List<string>();

                // Case 1: the zip mirrors the game folder (…/BepInEx/plugins/X.dll). Extract the BepInEx part.
                var bep = new Regex(@"^(.*?/)?(BepInEx/.+)$", RegexOptions.IgnoreCase);
                var mapped = entries.Select(e => new { e, m = bep.Match(e.FullName.Replace('\\', '/')) })
                                    .Where(x => x.m.Success).ToList();
                if (mapped.Count > 0)
                {
                    foreach (var x in mapped)
                    {
                        var rel = x.m.Groups[2].Value;
                        var dest = SafeCombine(Game, rel);
                        // Don't overwrite settings the player already has.
                        if (rel.StartsWith("BepInEx/config/", StringComparison.OrdinalIgnoreCase) && File.Exists(dest)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        ExtractOver(x.e, dest);
                        var pm = Regex.Match(rel, @"^BepInEx/plugins/([^/]+)", RegexOptions.IgnoreCase);
                        if (pm.Success) added.Add(pm.Groups[1].Value);
                    }
                    // If the zip only had a "plugins" folder structure, also clear a same-named disabled copy.
                    foreach (var a in added.Distinct()) DeletePath(Path.Combine(DisabledDir, a));
                    return added.Distinct().Select(a => a.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        ? Path.GetFileNameWithoutExtension(a) : a).ToList();
                }

                // Case 2: loose files. Put them in plugins\<ModName>\ (dropping a single wrapping folder).
                var paths = entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
                var firstSeg = paths.Select(p => p.Contains("/") ? p.Substring(0, p.IndexOf('/')) : null).Distinct().ToList();
                string strip = firstSeg.Count == 1 && firstSeg[0] != null ? firstSeg[0] + "/" : "";

                // A zip whose only top folder is "plugins/" goes straight into BepInEx\plugins.
                if (strip.Equals("plugins/", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var e in entries)
                    {
                        var rel = e.FullName.Replace('\\', '/').Substring(strip.Length);
                        var top = rel.Contains("/") ? rel.Substring(0, rel.IndexOf('/')) : rel;
                        if (!added.Contains(top)) { added.Add(top); DeletePath(Path.Combine(DisabledDir, top)); }
                        var dest = SafeCombine(PluginsDir, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        ExtractOver(e, dest);
                    }
                    return added.Select(a => a.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        ? Path.GetFileNameWithoutExtension(a) : a).ToList();
                }

                var modName = strip.Length > 0 ? strip.TrimEnd('/') : CleanZipName(Path.GetFileNameWithoutExtension(file));
                var target = Path.Combine(PluginsDir, modName);
                DeletePath(Path.Combine(DisabledDir, modName));
                foreach (var e in entries)
                {
                    var rel = e.FullName.Replace('\\', '/').Substring(strip.Length);
                    var dest = SafeCombine(target, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    ExtractOver(e, dest);
                }
                added.Add(modName);
                return added;
            }
        }

        /// <summary>Nexus names downloads like "InstantSelection 1.0.0 36 1 2026-12-05T06-53Z VJ6NRA929".
        /// Keep just the readable part.</summary>
        private static string CleanZipName(string n)
        {
            var m = Regex.Match(n, @"^(.*?)[\s_-]+v?\d");
            var s = (m.Success && m.Groups[1].Value.Trim().Length > 0 ? m.Groups[1].Value : n).Trim();
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Length == 0 ? "Mod" : s;
        }

        // ---------------------------------------------------------------- helpers

        private static string SafeCombine(string root, string rel)
        {
            var full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));
            var rootFull = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                throw new UserMessageException("The archive contains an unsafe file path and was not installed:\n" + rel);
            return full;
        }

        private static void ExtractOver(ZipArchiveEntry e, string dest)
        {
            if (File.Exists(dest)) File.SetAttributes(dest, FileAttributes.Normal);
            e.ExtractToFile(dest, true);
        }

        private static void DeletePath(string p)
        {
            if (File.Exists(p)) { File.SetAttributes(p, FileAttributes.Normal); File.Delete(p); }
            else DeleteDir(p);
        }

        private static void DeleteDir(string d)
        {
            if (!Directory.Exists(d)) return;
            foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(d, true);
        }
    }

    /// <summary>An error whose message is already written for the player.</summary>
    internal sealed class UserMessageException : Exception
    {
        public UserMessageException(string msg) : base(msg) { }
    }
}
