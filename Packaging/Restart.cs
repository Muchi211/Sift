// Runs from a fresh update directory after Sift has verified a signed release.
// Uses the .NET Framework that ships with Windows, so Setup can replace Sift's runtime.
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

internal static class Restart
{
    [STAThread]
    static int Main(string[] args)
    {
        bool inspect = args.Length == 2 && args[0] == "--verify-only";
        int id;
        if (args.Length != 2 || args[1].Length != 64) return 2;
        try
        {
            string folder = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string installer = Path.Combine(folder, "Sift-Windows-x64.msi");
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string browser = Path.Combine(local, "SiftBrowserApp", "Sift.exe");
            if (!inspect)
            {
                Guid guid;
                if (!int.TryParse(args[0], out id) || id <= 0 || !Guid.TryParseExact(Path.GetFileName(folder), "N", out guid) ||
                    !string.Equals(Path.GetDirectoryName(folder), Path.Combine(local, "SiftBrowser", "Updates"), StringComparison.OrdinalIgnoreCase))
                    return 3;
                using (var parent = Process.GetProcessById(id))
                using (var ready = EventWaitHandle.OpenExisting(@"Local\SiftUpdate-" + guid.ToString("N")))
                {
                    if (!string.Equals(parent.ProcessName, "Sift", StringComparison.OrdinalIgnoreCase))
                        return 4;
                    ready.Set();
                    if (!parent.WaitForExit(60000))
                        throw new IOException();
                }
            }

            // Lock the staged MSI against writes for the entire handoff to Windows Installer.
            using (var input = new FileStream(installer, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-", ""), args[1], StringComparison.Ordinal))
                {
                    if (inspect) return 5;
                    throw new InvalidDataException();
                }
                if (inspect) return 0;
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                    "/i \"" + installer + "\" /passive /norestart") { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory };
                using (var setup = Process.Start(start))
                {
                    setup.WaitForExit();
                    if (setup.ExitCode == 3010)
                    {
                        MessageBox.Show("The update needs a Windows restart. Reopen Sift after restarting Windows.", "Sift");
                        return 0;
                    }
                    if (setup.ExitCode != 0)
                        throw new IOException();
                }
            }
            try { File.Delete(installer); } catch { }
            using (var launched = Process.Start(new ProcessStartInfo(browser)
            {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(browser)
            })) { }
            return 0;
        }
        catch
        {
            if (!inspect)
                MessageBox.Show("Sift could not finish the update or reopen the browser. Open Sift from Start and check the installed version.", "Sift");
            return 1;
        }
    }
}
