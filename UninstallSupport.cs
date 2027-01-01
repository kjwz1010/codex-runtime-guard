using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Security.Cryptography;
using System.Reflection;
using System.ComponentModel;
using Microsoft.Win32;
using System.Security.Principal;

internal static class UninstallSupport {
    const string Redirector = @"runtime\packages\mitmproxy_windows\windows-redirector.exe";
    const string Driver = @"runtime\packages\mitmproxy_windows\WinDivert64.sys";
    public const int RetryAfterRestart = 3;

    // Elevated redirectors may not expose their process path to the desktop app.
    // Probe our own binaries instead of killing processes by name.
    static string FileDigest(string path) {
        using (var stream = File.OpenRead(path))
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }

    public static void ScheduleTempCleanup(string root, int uninstallPid) {
        // Inno keeps the completion marker open until its second phase exits.
        try {
            using (var process = Process.GetProcessById(uninstallPid)) {
                string image = process.MainModule.FileName;
                if (!string.Equals(Path.GetFileName(image), "_unins.tmp", StringComparison.OrdinalIgnoreCase)) return;
                string folder = Path.GetFileName(Path.GetDirectoryName(image));
                string copy = Path.Combine(Path.GetTempPath(), folder, "_unins.tmp");
                if (!string.Equals(Path.GetFullPath(image), Path.GetFullPath(copy), StringComparison.OrdinalIgnoreCase)) return;
                string digest = FileDigest(copy);
                if (digest != FileDigest(Path.Combine(root, "unins000.exe"))) return;

                string script;
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("CleanupUninstaller.ps1")))
                    script = reader.ReadToEnd();
                var start = new ProcessStartInfo {
                    FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    Arguments = "-NoProfile -NonInteractive -Command \"" + script + "\"",
                    WorkingDirectory = Environment.SystemDirectory,
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                start.EnvironmentVariables["CRG_UNINSTALL_PID"] = uninstallPid.ToString();
                start.EnvironmentVariables["CRG_UNINSTALL_FOLDER"] = folder;
                start.EnvironmentVariables["CRG_UNINSTALL_HASH"] = digest;
                using (Process.Start(start)) {}
            }
        } catch (Exception error) {
            // Keep Inno's deferred cleanup if the system prevents immediate removal.
            Trace.WriteLine(error.Message);
        }
    }

    static bool InUse(string path) {
        try {
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {}
            return false;
        } catch (FileNotFoundException) {
            return false;
        } catch (DirectoryNotFoundException) {
            return false;
        } catch (IOException) {
            return true;
        } catch (UnauthorizedAccessException) {
            return true;
        }
    }

    public static bool WaitForEngine(string root) {
        string python = Path.Combine(root, @"runtime\python.exe");
        string redirector = Path.Combine(root, Redirector);
        var elapsed = Stopwatch.StartNew();
        while (InUse(python) || InUse(redirector)) {
            if (elapsed.ElapsedMilliseconds >= 8000) return false;
            Thread.Sleep(200);
        }
        return true;
    }

    static bool IsOwnDriver(string expected) {
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WinDivert")) {
            if (key == null || !Equals(key.GetValue("Type"), 1)) return false;
            string path = (key.GetValue("ImagePath") as string ?? "").Trim('"');
            if (path.StartsWith(@"\??\", StringComparison.Ordinal)) path = path.Substring(4);
            return string.Equals(path, expected, StringComparison.OrdinalIgnoreCase);
        }
    }

    static bool OtherClientVisible() {
        foreach (var process in Process.GetProcesses()) {
            using (process) {
                try {
                    if (process.ProcessName.Equals("windows-redirector", StringComparison.OrdinalIgnoreCase))
                        return true;
                    foreach (ProcessModule module in process.Modules) {
                        if (module.ModuleName.Equals("WinDivert.dll", StringComparison.OrdinalIgnoreCase) ||
                            module.ModuleName.Equals("WinDivert64.dll", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                } catch (InvalidOperationException) {
                    // Process exited during enumeration.
                } catch (Win32Exception) {
                    // Protected processes are not inspectable. Never force an unload.
                }
            }
        }
        return false;
    }

    public static int CheckDriver(string root, bool silent) {
        string path = Path.Combine(root, Driver);
        if (!InUse(path)) return 0;
        try {
            bool elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            if ((silent && !elevated) || !IsOwnDriver(path) || OtherClientVisible())
                return RetryAfterRestart;
            if (!InUse(path)) return 0;
            if (!IsOwnDriver(path)) return RetryAfterRestart;
            var stop = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), "stop WinDivert") {
                UseShellExecute = true,
                WorkingDirectory = Environment.SystemDirectory,
                WindowStyle = ProcessWindowStyle.Hidden,
                Verb = "runas"
            };
            using (var command = Process.Start(stop)) {
                if (!command.WaitForExit(10000)) return RetryAfterRestart;
            }
            for (int attempt = 0; attempt < 25 && InUse(path); attempt++) Thread.Sleep(200);
        } catch (Win32Exception) {
            // UAC declined or the service has already disappeared.
        } catch (UnauthorizedAccessException) {
            return RetryAfterRestart;
        }
        return InUse(path) ? RetryAfterRestart : 0;
    }
}
