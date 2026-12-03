using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AI.Assistant.Setup
{
    internal sealed class Installation
    {
        internal string Name, Sdk, Extensions;
    }

    internal static class LocalInstaller
    {
        private static readonly string[] RequiredSdk = { "Altium.SDK.Interfaces.dll", "Altium.Dxp.Classes.dll", "Altium.Dxp.Interfaces.dll" };

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length < 1) throw new ArgumentException("The repository path is required.");
                string root = Path.GetFullPath(args[0]);
                bool listOnly = args.Any(a => string.Equals(a, "-ListOnly", StringComparison.OrdinalIgnoreCase));
                bool buildOnly = args.Any(a => string.Equals(a, "-BuildOnly", StringComparison.OrdinalIgnoreCase));
                if (!listOnly && !buildOnly && !IsAdministrator())
                {
                    string arguments = "\"" + root.TrimEnd('\\') + "\"";
                    using (var process = Process.Start(new ProcessStartInfo(Application.ExecutablePath, arguments) { UseShellExecute = true, Verb = "runas", WorkingDirectory = root }))
                    {
                        if (process == null) throw new InvalidOperationException("Unable to start the elevated installer.");
                        process.WaitForExit();
                        return process.ExitCode;
                    }
                }
                var installations = Discover();
                if (installations.Count == 0) throw new InvalidOperationException("No installed Altium Designer versions found.");
                if (listOnly)
                {
                    MessageBox.Show(string.Join(Environment.NewLine, installations.Select(i => i.Name + ": " + i.Extensions)), "Altium installations");
                    return 0;
                }
                EnsureClosed();
                foreach (var installation in installations)
                {
                    foreach (string file in RequiredSdk)
                        if (!File.Exists(Path.Combine(installation.Sdk, file))) throw new FileNotFoundException("Altium SDK reference is missing for " + installation.Name + ": " + file);
                    string registry = Path.Combine(installation.Extensions, "ExtensionsRegistry.xml");
                    if (!File.Exists(registry)) throw new FileNotFoundException("Start Altium once to create its extension registry: " + registry);
                    AltiumExtensionRegistry.Validate(registry);
                }
                string stage = Path.Combine(root, "obj", "install-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                for (int i = 0; i < installations.Count; i++) Build(root, installations[i], Path.Combine(stage, i.ToString()));
                if (buildOnly) return 0;
                EnsureClosed();
                for (int i = 0; i < installations.Count; i++)
                {
                    var installation = installations[i];
                    string output = Path.Combine(stage, i.ToString());
                    string destination = Path.Combine(installation.Extensions, "AI.Assistant");
                    CopyFiles(output, destination);
                    string version = FileVersionInfo.GetVersionInfo(Path.Combine(output, "AI.Assistant.dll")).FileVersion;
                    AltiumExtensionRegistry.Update(Path.Combine(installation.Extensions, "ExtensionsRegistry.xml"), destination, version, false);
                }
                MessageBox.Show("Installation complete. Restart Altium Designer.", "AI Assistant", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "AI Assistant installation", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static bool IsAdministrator()
        {
            using (var identity = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static List<Installation> Discover()
        {
            var result = new List<Installation>();
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
            using (var builds = hive.OpenSubKey(@"SOFTWARE\Altium\Builds"))
            {
                if (builds == null) continue;
                foreach (string name in builds.GetSubKeyNames())
                using (var key = builds.OpenSubKey(name))
                {
                    if (key == null || !string.Equals(Convert.ToString(key.GetValue("Installed")), "True", StringComparison.OrdinalIgnoreCase)) continue;
                    string app = Convert.ToString(key.GetValue("Application"));
                    string programs = Convert.ToString(key.GetValue("ProgramsInstallPath"));
                    if (string.IsNullOrWhiteSpace(app) || Path.IsPathRooted(app) || app.Contains(":") || app.Contains("..")) throw new InvalidDataException("Invalid Altium application path: " + name);
                    if (string.IsNullOrWhiteSpace(programs)) throw new InvalidDataException("Missing Altium installation path: " + name);
                    string extensions = Path.Combine(common, app, "Extensions");
                    if (result.Any(i => string.Equals(i.Extensions, extensions, StringComparison.OrdinalIgnoreCase))) continue;
                    result.Add(new Installation { Name = name, Sdk = Path.Combine(programs, "System"), Extensions = extensions });
                }
            }
            return result;
        }

        private static void EnsureClosed()
        {
            var processes = Process.GetProcessesByName("X2");
            try { if (processes.Length > 0) throw new InvalidOperationException("Close all Altium Designer instances before installation."); }
            finally { foreach (var process in processes) process.Dispose(); }
        }

        private static void Build(string root, Installation installation, string output)
        {
            string solution = Path.Combine(root, "AI.Assistant.sln");
            string arguments = "build \"" + solution + "\" -c Release -t:Rebuild -p:InstallAllAltium=false -p:BuildInstaller=false \"-p:AltiumSDKPath=" + installation.Sdk + "\" \"-p:OutputPath=" + output + "\" -nologo";
            var info = new ProcessStartInfo("dotnet", arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root };
            using (var process = Process.Start(info))
            {
                var stderr = process.StandardError.ReadToEndAsync();
                string stdout = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidOperationException("Build failed for " + installation.Name + ". No installations were changed.\n" + stdout + "\n" + stderr.Result);
            }
            if (!File.Exists(Path.Combine(output, "AI.Assistant.dll"))) throw new FileNotFoundException("Build output is missing for " + installation.Name);
        }

        private static void CopyFiles(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
            foreach (string directory in Directory.GetDirectories(source)) CopyFiles(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }
}
