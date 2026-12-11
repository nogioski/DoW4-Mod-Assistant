using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Dow4Setup
{
    /// <summary>Finds the Dawn of War IV install folder (the one that contains DawnOfWar4.exe).</summary>
    internal static class GameLocator
    {
        public const string ExeName = "DawnOfWar4.exe";

        public static bool IsGameFolder(string dir) =>
            !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, ExeName));

        /// <summary>Accepts the game folder, its parent, or the exe itself and returns the folder with the exe.</summary>
        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            path = path.Trim().Trim('"');
            if (File.Exists(path) && Path.GetFileName(path).Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                path = Path.GetDirectoryName(path);
            if (IsGameFolder(path)) return Path.GetFullPath(path);
            var inner = Path.Combine(path, "DawnOfWar4");
            if (IsGameFolder(inner)) return Path.GetFullPath(inner);
            return null;
        }

        public static string Find()
        {
            foreach (var lib in SteamLibraries())
            {
                var common = Path.Combine(lib, "steamapps", "common");
                var hit = Normalize(Path.Combine(common, "DawnOfWar4"));
                if (hit != null) return hit;

                // Fallback: scan the library for any non-demo folder holding the exe.
                try
                {
                    if (!Directory.Exists(common)) continue;
                    foreach (var d in Directory.GetDirectories(common))
                    {
                        var name = Path.GetFileName(d);
                        if (name.IndexOf("Dawn", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (name.IndexOf("Demo", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        hit = Normalize(d);
                        if (hit != null) return hit;
                    }
                }
                catch { /* unreadable library, skip */ }
            }
            return null;
        }

        /// <summary>
        /// The Steam app id of the install in <paramref name="gameDir"/>, read from the library's appmanifest,
        /// or null when the folder isn't inside a Steam library (then the exe is started directly).
        /// </summary>
        public static string SteamAppId(string gameDir)
        {
            try
            {
                // gameDir is ...\steamapps\common\<installdir>[\DawnOfWar4]; walk up to "common".
                var dir = new DirectoryInfo(gameDir);
                string installDir = null;
                while (dir?.Parent != null && !dir.Parent.Name.Equals("common", StringComparison.OrdinalIgnoreCase))
                    dir = dir.Parent;
                if (dir?.Parent?.Parent == null) return null;
                installDir = dir.Name;
                var steamapps = dir.Parent.Parent.FullName;
                foreach (var acf in Directory.GetFiles(steamapps, "appmanifest_*.acf"))
                {
                    var text = File.ReadAllText(acf);
                    var inst = Regex.Match(text, "\"installdir\"\\s+\"(.+?)\"");
                    var id = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"");
                    if (inst.Success && id.Success &&
                        inst.Groups[1].Value.Equals(installDir, StringComparison.OrdinalIgnoreCase))
                        return id.Groups[1].Value;
                }
            }
            catch { /* unreadable library: fall back to the exe */ }
            return null;
        }

        private static IEnumerable<string> SteamLibraries()
        {
            var roots = new List<string>();
            void Add(string p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                try
                {
                    p = Path.GetFullPath(p.Replace('/', '\\'));
                    if (Directory.Exists(p) && !roots.Any(r => r.Equals(p, StringComparison.OrdinalIgnoreCase)))
                        roots.Add(p);
                }
                catch { }
            }

            // Default locations first: the registry stores SteamPath lower-cased, which looks odd in the UI.
            Add(@"C:\Program Files (x86)\Steam");
            Add(@"C:\Program Files\Steam");
            Add(ReadReg(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"));
            Add(ReadReg(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"));
            Add(ReadReg(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"));

            // Every Steam install lists its extra library folders (other drives) in libraryfolders.vdf.
            foreach (var root in roots.ToList())
            {
                var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                try
                {
                    if (!File.Exists(vdf)) continue;
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"(.+?)\""))
                        Add(m.Groups[1].Value.Replace(@"\\", @"\"));
                }
                catch { }
            }
            return roots;
        }

        private static string ReadReg(RegistryKey hive, string key, string value)
        {
            try { using (var k = hive.OpenSubKey(key)) return k?.GetValue(value) as string; }
            catch { return null; }
        }
    }
}
