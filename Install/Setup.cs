using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using Application = System.Windows.Forms.Application;
using System.Xml.Linq;
using Microsoft.Win32;

[assembly: AssemblyTitle("AI Assistant Setup")]
[assembly: AssemblyVersion("PACKAGE_VERSION")]
[assembly: AssemblyFileVersion("PACKAGE_VERSION")]

namespace AI.Assistant.Setup
{
    internal sealed class Target
    {
        internal string Name;
        internal string Directory;
        public override string ToString() { return Name; }
    }

    internal static class Program
    {
        private const string ExtensionId = "F1E2D3C4-B5A6-7890-ABCD-EF1234567890";
        private const string ProductKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AI.Assistant";
        private static readonly string StateDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AI.Assistant", "Installer");
        private static readonly string StateFile = Path.Combine(StateDirectory, "installed.xml");

        [STAThread]
        private static int Main(string[] args)
        {
            bool verify = args.Contains("/verify");
            try
            {
                using (var payload = OpenPayload())
                {
                    VerifyPayload(payload);
                    if (verify) { VerifyRegistryOperations(); SetupWindow.Verify(); return 0; }
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool uninstall = args.Contains("/uninstall");
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                    {
                        Process.Start(new ProcessStartInfo(Application.ExecutablePath, uninstall ? "/uninstall" : "") { UseShellExecute = true, Verb = "runas" });
                        return 0;
                    }
                }
                if (uninstall)
                {
                    EnsureAltiumClosed();
                    if (SetupWindow.ShowMessage("Remove AI Assistant from its registered Altium installations? User data will be preserved.", question: true))
                    {
                        Uninstall();
                        SetupWindow.ShowMessage("AI Assistant removed. User data has been preserved.");
                    }
                }
                else ShowInstaller();
                return 0;
            }
            catch (Exception ex)
            {
                if (verify && args.Length > 1) File.WriteAllText(args[1], ex.ToString());
                if (!verify) SetupWindow.ShowMessage(ex.Message, error: true);
                return 1;
            }
        }

        private static ZipArchive OpenPayload()
        {
            return new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload"), ZipArchiveMode.Read);
        }

        private static void VerifyPayload(ZipArchive payload)
        {
            foreach (var name in new[] { "AI.Assistant.dll", "AI.Assistant.ins", "AI.Assistant.rcs", "AI.Assistant.bmp", "icon.png", ".SmallImage.png", ".LargeImage.png", "Newtonsoft.Json.dll", "package.txt", "LICENSE", "THIRD-PARTY-NOTICES.txt" })
                if (payload.GetEntry(name) == null) throw new InvalidDataException("Missing package entry: " + name);
            foreach (var entry in payload.Entries)
            {
                SafePath(StateDirectory, entry.FullName);
                using (var input = entry.Open()) input.CopyTo(Stream.Null);
            }
        }

        private static string SafePath(string root, string relative)
        {
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(prefix, relative));
            if (Path.IsPathRooted(relative) || relative.Contains(":") || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid package path: " + relative);
            return path;
        }

        private static void VerifyRegistryOperations()
        {
            string temporary = Path.Combine(Path.GetTempPath(), "AI.Assistant.Setup.Test-" + Guid.NewGuid().ToString("N"));
            try
            {
                string destination = Path.Combine(temporary, "Extensions", "AI.Assistant");
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                string registry = RegistryPath(destination);
                new XDocument(new XElement("Extensions", new XElement("Item", new XAttribute("HRID", "Other extension"),
                    new XElement("Path", "other")))).Save(registry);
                UpdateRegistry(destination, false);
                UpdateRegistry(destination, false);
                var registered = ReadRegistry(destination);
                if (registered.Root.Elements("Item").Count() != 2 ||
                    registered.Root.Elements("Item").Single(e => (string)e.Attribute("HRID") == "AI Assistant").Element("Path").Value != destination)
                    throw new InvalidDataException("Extension registration verification failed.");
                UpdateRegistry(destination, true);
                UpdateRegistry(destination, true);
                if (ReadRegistry(destination).Root.Elements("Item").Single().Attribute("HRID").Value != "Other extension")
                    throw new InvalidDataException("Extension removal verification failed.");
                bool rejected = false;
                try { SafePath(temporary, @"..\outside"); }
                catch (InvalidDataException) { rejected = true; }
                if (!rejected) throw new InvalidDataException("Package path verification failed.");
            }
            finally
            {
                // Windows may briefly retain deleted entries (for example during scanning).
                // Cleanup must not hide a successful registry verification.
                try { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static List<Target> Discover(int minimum)
        {
            var targets = new List<Target>();
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
            using (var builds = hive.OpenSubKey(@"SOFTWARE\Altium\Builds"))
            {
                if (builds == null) continue;
                foreach (string name in builds.GetSubKeyNames())
                using (var key = builds.OpenSubKey(name))
                {
                    if (key == null || !string.Equals(Convert.ToString(key.GetValue("Installed")), "True", StringComparison.OrdinalIgnoreCase)) continue;
                    string app = Convert.ToString(key.GetValue("Application"));
                    Version version;
                    if (string.IsNullOrWhiteSpace(app) || Path.IsPathRooted(app) || app.Contains("..") || app.Contains(":")) continue;
                    if (!Version.TryParse(Convert.ToString(key.GetValue("Version")), out version) || version.Major < minimum) continue;
                    string directory = SafePath(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Path.Combine(app, "Extensions", "AI.Assistant"));
                    if (!File.Exists(Path.Combine(Path.GetDirectoryName(directory), "ExtensionsRegistry.xml"))) continue;
                    if (targets.Any(t => string.Equals(t.Directory, directory, StringComparison.OrdinalIgnoreCase))) continue;
                    targets.Add(new Target { Name = name + " (" + version + ")", Directory = directory });
                }
            }
            return targets;
        }

        private static void ShowInstaller()
        {
            int minimum;
            using (var payload = OpenPayload())
            using (var reader = new StreamReader(payload.GetEntry("package.txt").Open()))
            {
                reader.ReadLine();
                minimum = int.Parse(reader.ReadLine(), CultureInfo.InvariantCulture);
            }
            var targets = Discover(minimum);
            if (targets.Count == 0) throw new InvalidOperationException("No compatible Altium installations found. Start Altium once before running Setup. Minimum Altium major version: " + minimum);
            var window = SetupWindow.Create();
            var list = (StackPanel)window.FindName("Targets");
            var install = (Button)window.FindName("InstallButton");
            var cancel = (Button)window.FindName("CancelButton");
            var status = (TextBlock)window.FindName("StatusLabel");
            foreach (var target in targets)
            {
                string label = System.Text.RegularExpressions.Regex.Replace(target.Name,
                    @"\s*\{[0-9A-Fa-f-]{36}\}", "");
                list.Children.Add(new CheckBox { Content = label, ToolTip = target.Name + "\n" + target.Directory,
                    Tag = target, IsChecked = true });
            }
            cancel.Click += delegate { window.Close(); };
            install.Click += async delegate
            {
                try
                {
                    EnsureAltiumClosed();
                    var selected = list.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (Target)c.Tag).ToArray();
                    if (selected.Length == 0) throw new InvalidOperationException("Select at least one Altium installation.");
                    install.IsEnabled = false;
                    cancel.IsEnabled = false;
                    list.IsEnabled = false;
                    status.Foreground = SetupWindow.Brush("#D8D8D8");
                    status.Text = "Installing...";
                    await System.Threading.Tasks.Task.Run(() => Install(selected));
                    status.Foreground = SetupWindow.Brush("#6FC06F");
                    status.Text = "Installed. Restart Altium Designer and open View > Panels > Client > AI.";
                    install.Visibility = Visibility.Collapsed;
                    cancel.Content = "Close";
                }
                catch (Exception ex)
                {
                    status.Foreground = SetupWindow.Brush("#E56E6E");
                    status.Text = ex.Message;
                }
                finally
                {
                    install.IsEnabled = true;
                    cancel.IsEnabled = true;
                    list.IsEnabled = true;
                }
            };
            window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (!install.IsEnabled) e.Cancel = true;
            };
            window.ShowDialog();
        }
        private static void EnsureAltiumClosed()
        {
            var processes = Process.GetProcessesByName("X2");
            try { if (processes.Length != 0) throw new InvalidOperationException("Close all Altium Designer instances before continuing."); }
            finally { foreach (var process in processes) process.Dispose(); }
        }

        private static XDocument LoadState()
        {
            return File.Exists(StateFile) ? XDocument.Load(StateFile) : new XDocument(new XElement("Installations"));
        }

        private static void SaveXml(XDocument document, string path)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                document.Save(temporary);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static void Install(Target[] targets)
        {
            // Validate every registry before copying into any installation.
            foreach (var target in targets) ReadRegistry(target.Directory);
            Directory.CreateDirectory(StateDirectory);
            string uninstaller = Path.Combine(StateDirectory, "AI.Assistant.Setup.exe");
            if (!string.Equals(Application.ExecutablePath, uninstaller, StringComparison.OrdinalIgnoreCase))
                File.Copy(Application.ExecutablePath, uninstaller, true);
            var state = LoadState();
            using (var key = Registry.LocalMachine.CreateSubKey(ProductKey))
            {
                key.SetValue("DisplayName", "AI Assistant for Altium Designer");
                key.SetValue("DisplayVersion", "PACKAGE_VERSION");
                key.SetValue("Publisher", "Levin Ilya");
                key.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            using (var payload = OpenPayload())
            foreach (var target in targets)
            {
                var record = state.Root.Elements("Installation").FirstOrDefault(e => string.Equals((string)e.Attribute("Path"), target.Directory, StringComparison.OrdinalIgnoreCase));
                if (record == null) { record = new XElement("Installation", new XAttribute("Path", target.Directory)); state.Root.Add(record); }
                foreach (var entry in payload.Entries.Where(e => e.FullName != "package.txt"))
                    if (!record.Elements("File").Any(e => e.Value == entry.FullName)) record.Add(new XElement("File", entry.FullName));
                // Record ownership before copying so a failed installation can be uninstalled.
                SaveXml(state, StateFile);
                foreach (var entry in payload.Entries.Where(e => e.FullName != "package.txt"))
                {
                    string destination = SafePath(target.Directory, entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    entry.ExtractToFile(destination, true);
                }
                UpdateRegistry(target.Directory, false);
            }
        }

        private static string RegistryPath(string destination)
        {
            return Path.Combine(Path.GetDirectoryName(destination), "ExtensionsRegistry.xml");
        }

        private static XDocument ReadRegistry(string destination)
        {
            AltiumExtensionRegistry.Validate(RegistryPath(destination));
            return XDocument.Load(RegistryPath(destination), LoadOptions.PreserveWhitespace);
        }

        private static void UpdateRegistry(string destination, bool remove)
        {
            if (remove && !File.Exists(RegistryPath(destination))) return;
            AltiumExtensionRegistry.Update(RegistryPath(destination), destination, "PACKAGE_VERSION", remove);
        }
        private static void Uninstall()
        {
            var state = LoadState();
            foreach (var record in state.Root.Elements("Installation"))
            {
                string destination = (string)record.Attribute("Path");
                UpdateRegistry(destination, true);
                foreach (var file in record.Elements("File"))
                {
                    string path = SafePath(destination, file.Value);
                    if (File.Exists(path)) File.Delete(path);
                    string parent = Path.GetDirectoryName(path);
                    while (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
                    {
                        Directory.Delete(parent);
                        if (string.Equals(parent, destination, StringComparison.OrdinalIgnoreCase)) break;
                        parent = Path.GetDirectoryName(parent);
                    }
                }
            }
            if (File.Exists(StateFile)) File.Delete(StateFile);
            Registry.LocalMachine.DeleteSubKeyTree(ProductKey, false);
            // The running setup executable is removed at reboot.
            string uninstaller = Path.Combine(StateDirectory, "AI.Assistant.Setup.exe");
            if (File.Exists(uninstaller) && !MoveFileEx(uninstaller, null, 4))
                throw new IOException("Could not schedule removal of the setup executable.");
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string replacement, int flags);
    }
}
