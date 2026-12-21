// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Core: where TAL keeps its settings files.

using System.Runtime.InteropServices;

namespace Tal.Core
{
    /// <summary>
    /// Paths of the settings files (tal_settings.json, the MACE window settings).
    /// A normal installation keeps them next to Tal.exe, as before. In the Microsoft Store (MSIX) package
    /// the program folder is read-only, so they go to %LOCALAPPDATA%\Tal; a file shipped next to Tal.exe
    /// is still read the first time, as the default.
    /// </summary>
    public static class AppPaths
    {
        private const int AppModelErrorNoPackage = 15700;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);

        private static readonly Lazy<bool> _isPackaged = new Lazy<bool>(() =>
        {
            try
            {
                int length = 0;
                return GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
            }
            catch
            {
                return false;   // Windows without the API: not packaged
            }
        });

        /// <summary>True when TAL runs from an MSIX package (Microsoft Store).</summary>
        public static bool IsPackaged => _isPackaged.Value;

        /// <summary>Folder of Tal.exe.</summary>
        public static string ProgramFolder => AppDomain.CurrentDomain.BaseDirectory;

        /// <summary>Writable folder of the settings: next to Tal.exe, or %LOCALAPPDATA%\Tal when packaged.</summary>
        public static string SettingsFolder
        {
            get
            {
                if (!IsPackaged) return ProgramFolder;
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tal");
                try { Directory.CreateDirectory(dir); } catch { /* reported on save */ }
                return dir;
            }
        }

        /// <summary>Path to write a settings file to.</summary>
        public static string SettingsFileForWrite(string fileName) => Path.Combine(SettingsFolder, fileName);

        /// <summary>
        /// Path to read a settings file from: the writable copy if it exists, otherwise the file next to
        /// Tal.exe (default shipped with the program).
        /// </summary>
        public static string SettingsFileForRead(string fileName)
        {
            string writable = SettingsFileForWrite(fileName);
            if (File.Exists(writable)) return writable;
            return Path.Combine(ProgramFolder, fileName);
        }
    }
}
