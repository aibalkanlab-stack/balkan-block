using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

internal static class UninstallerHelperRegression
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string name,
        uint access,
        uint share,
        IntPtr securityAttributes,
        uint disposition,
        uint flags,
        IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetEvent(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint milliseconds);

    private static void Main(string[] args)
    {
        if (args.Length == 7 && args[0] == "--parent")
        {
            RunParent(args[1], args[2], args[3], args[4], args[5], args[6]);
            return;
        }

        if (args.Length == 7 && args[0] == "--registry-parent")
        {
            RunRegistryParent(args[1], args[2], args[3], args[4], args[5], args[6]);
            return;
        }

        if (args.Length != 1)
        {
            throw new ArgumentException("Očekivan je put do uninstaller-a.");
        }

        string root = Path.Combine(Path.GetTempPath(), "BalkanBlock-Helper-" + Guid.NewGuid().ToString("N"));
        string install = Path.Combine(root, "install");
        string renamed = Path.Combine(install, "renamed-uninstaller.exe");
        string decoy = Path.Combine(install, "BalkanBlock-Uninstaller.exe");
        Directory.CreateDirectory(install);
        File.WriteAllText(decoy, "original");
        const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock";
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
        {
            key.SetValue("DisplayName", "Balkan Block");
            key.SetValue("InstallLocation", install);
            key.SetValue("DisplayVersion", "test");
        }

        try
        {
            using (EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset))
            using (EventWaitHandle commit = new EventWaitHandle(false, EventResetMode.ManualReset))
            using (EventWaitHandle abort = new EventWaitHandle(false, EventResetMode.ManualReset))
            using (EventWaitHandle done = new EventWaitHandle(false, EventResetMode.ManualReset))
            {
                if (!SetHandleInformation(ready.SafeWaitHandle.DangerousGetHandle(), 1, 1)
                    || !SetHandleInformation(commit.SafeWaitHandle.DangerousGetHandle(), 1, 1)
                    || !SetHandleInformation(abort.SafeWaitHandle.DangerousGetHandle(), 1, 1)
                    || !SetHandleInformation(done.SafeWaitHandle.DangerousGetHandle(), 1, 1))
                {
                    throw new InvalidOperationException("Označavanje event handle-a za nasljeđivanje nije uspjelo: " + Marshal.GetLastWin32Error());
                }

                using (Process parent = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName)
                {
                    Arguments = "--parent \"" + args[0] + "\" \"" + root + "\" " + ready.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + commit.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + abort.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + done.SafeWaitHandle.DangerousGetHandle().ToInt64(),
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    if (!parent.WaitForExit(15000))
                    {
                        parent.Kill();
                        parent.WaitForExit();
                        throw new InvalidOperationException("Test parent nije završio na vrijeme.");
                    }

                    if (parent.ExitCode != 0)
                    {
                        throw new InvalidOperationException("Test parent je vratio grešku: " + parent.ExitCode);
                    }
                }
            }

            DateTime deadline = DateTime.UtcNow.AddSeconds(15);
            while (File.Exists(renamed) && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(100);
            }

            if (File.Exists(renamed))
            {
                throw new InvalidOperationException("Helper nije obrisao originalni uninstaller.");
            }

            if (!File.Exists(decoy) || File.ReadAllText(decoy) != "decoy")
            {
                throw new InvalidOperationException("Helper je obrisao ili promijenio zamjenski fajl.");
            }

            Console.WriteLine("PASS");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, false);
            TryDeleteTree(root);
        }

        RunRegistryRestoreRegression(args[0]);
    }

    private static void RunRegistryRestoreRegression(string uninstaller)
    {
        const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock";
        string root = Path.Combine(Path.GetTempPath(), "BalkanBlock-HelperRegistry-" + Guid.NewGuid().ToString("N"));
        string install = Path.Combine(root, "install");
        string original = Path.Combine(install, "BalkanBlock-Uninstaller.exe");
        string registeredInstall = install.ToUpperInvariant();
        Directory.CreateDirectory(install);
        File.WriteAllText(original, "original");
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
        {
            key.SetValue("DisplayName", "Balkan Block");
            key.SetValue("InstallLocation", registeredInstall);
            key.SetValue("DisplayVersion", "test");
        }

        try
        {
            using (EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset))
            using (EventWaitHandle commit = new EventWaitHandle(false, EventResetMode.ManualReset))
            using (EventWaitHandle abort = new EventWaitHandle(false, EventResetMode.ManualReset))
            using (EventWaitHandle done = new EventWaitHandle(false, EventResetMode.ManualReset))
            {
                if (!SetHandleInformation(ready.SafeWaitHandle.DangerousGetHandle(), 1, 1)
                    || !SetHandleInformation(commit.SafeWaitHandle.DangerousGetHandle(), 1, 1)
                    || !SetHandleInformation(abort.SafeWaitHandle.DangerousGetHandle(), 1, 1)
                    || !SetHandleInformation(done.SafeWaitHandle.DangerousGetHandle(), 1, 1))
                {
                    throw new InvalidOperationException("Označavanje event handle-a za nasljeđivanje nije uspjelo: " + Marshal.GetLastWin32Error());
                }

                using (Process parent = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName)
                {
                    Arguments = "--registry-parent \"" + uninstaller + "\" \"" + root + "\" " + ready.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + commit.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + abort.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + done.SafeWaitHandle.DangerousGetHandle().ToInt64(),
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    if (!parent.WaitForExit(15000))
                    {
                        parent.Kill();
                        parent.WaitForExit();
                        throw new InvalidOperationException("Registry test parent nije završio na vrijeme.");
                    }

                    if (parent.ExitCode != 0)
                    {
                        throw new InvalidOperationException("Registry test parent je vratio grešku: " + parent.ExitCode);
                    }
                }
            }

            DateTime deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline)
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath, false))
                {
                    if (key != null
                        && string.Equals(key.GetValue("InstallLocation") as string, registeredInstall, StringComparison.Ordinal)
                        && string.Equals(key.GetValue("DisplayName") as string, "Balkan Block", StringComparison.Ordinal))
                    {
                        Console.WriteLine("REGISTRY_RESTORE_PASS");
                        return;
                    }
                }

                Thread.Sleep(100);
            }

            throw new InvalidOperationException("Helper nije vratio registry zapis nakon neuspješnog samobrisanja.");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, false);
            using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall", true))
            {
                if (parent != null)
                {
                    foreach (string name in parent.GetSubKeyNames())
                    {
                        if (name.StartsWith("BalkanBlock-Uninstaller-Backup-", StringComparison.Ordinal))
                        {
                            parent.DeleteSubKeyTree(name, false);
                        }
                    }
                }
            }

            if (File.Exists(original))
            {
                File.SetAttributes(original, FileAttributes.Normal);
            }

            TryDeleteTree(root);
        }
    }

    private static void RunParent(string uninstaller, string root, string readyHandleValue, string commitHandleValue, string abortHandleValue, string doneHandleValue)
    {
        string install = Path.Combine(root, "install");
        string original = Path.Combine(install, "BalkanBlock-Uninstaller.exe");
        string renamed = Path.Combine(install, "renamed-uninstaller.exe");
        string decoy = Path.Combine(install, "BalkanBlock-Uninstaller.exe");
        long readyValue;
        long commitValue;
        long abortValue;
        long doneValue;
        if (!long.TryParse(readyHandleValue, out readyValue)
            || !long.TryParse(commitHandleValue, out commitValue)
            || !long.TryParse(abortHandleValue, out abortValue)
            || !long.TryParse(doneHandleValue, out doneValue))
        {
            throw new ArgumentException("Neispravan event handle.");
        }

        IntPtr parentProcessHandle = OpenProcess(0x00100000, true, Process.GetCurrentProcess().Id);
        if (parentProcessHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException("Otvaranje parent procesa nije uspjelo: " + Marshal.GetLastWin32Error());
        }

        using (SafeWaitHandle parent = new SafeWaitHandle(parentProcessHandle, true))
        using (SafeWaitHandle ready = new SafeWaitHandle(new IntPtr(readyValue), false))
        using (SafeWaitHandle commit = new SafeWaitHandle(new IntPtr(commitValue), false))
        using (SafeWaitHandle abort = new SafeWaitHandle(new IntPtr(abortValue), false))
        using (SafeWaitHandle done = new SafeWaitHandle(new IntPtr(doneValue), false))
        using (SafeFileHandle handle = CreateFileW(
            original,
            0x00010000,
            7,
            IntPtr.Zero,
            3,
            0x00200000,
            IntPtr.Zero))
        {
            if (handle.IsInvalid)
            {
                throw new InvalidOperationException("Otvaranje originalnog uninstaller-a nije uspjelo: " + Marshal.GetLastWin32Error());
            }

            if (!SetHandleInformation(handle.DangerousGetHandle(), 1, 1)
                || !SetHandleInformation(ready.DangerousGetHandle(), 1, 1)
                || !SetHandleInformation(commit.DangerousGetHandle(), 1, 1)
                || !SetHandleInformation(abort.DangerousGetHandle(), 1, 1)
                || !SetHandleInformation(done.DangerousGetHandle(), 1, 1))
            {
                throw new InvalidOperationException("Označavanje handle-a za nasljeđivanje nije uspjelo: " + Marshal.GetLastWin32Error());
            }

            using (Process helper = Process.Start(new ProcessStartInfo(uninstaller)
            {
                Arguments = "/cleanup-self \"" + install + "\" \"BalkanBlock-Uninstaller-Backup-" + Guid.NewGuid().ToString("N") + "\" " + handle.DangerousGetHandle().ToInt64() + " " + ready.DangerousGetHandle().ToInt64() + " " + commit.DangerousGetHandle().ToInt64() + " " + abort.DangerousGetHandle().ToInt64() + " " + parent.DangerousGetHandle().ToInt64() + " " + done.DangerousGetHandle().ToInt64(),
                UseShellExecute = false,
                CreateNoWindow = true
            }))
            {
                try
                {
                    IntPtr[] waitHandles = { ready.DangerousGetHandle(), helper.Handle };
                    if (WaitForMultipleObjects(2, waitHandles, false, 10000) != 0)
                    {
                        throw new InvalidOperationException("Helper se nije pripremio na vrijeme.");
                    }

                    File.Move(original, renamed);
                    File.WriteAllText(decoy, "decoy");
                    if (!SetEvent(commit.DangerousGetHandle()))
                    {
                        throw new InvalidOperationException("Signaliramanje event-a nije uspjelo: " + Marshal.GetLastWin32Error());
                    }

                    IntPtr[] finalizeHandles = { done.DangerousGetHandle(), helper.Handle };
                    if (WaitForMultipleObjects(2, finalizeHandles, false, 10000) != 0 || helper.HasExited)
                    {
                        throw new InvalidOperationException("Helper nije signalizirao finalizaciju.");
                    }

                    using (RegistryKey remaining = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock", false))
                    {
                        if (remaining != null)
                        {
                            throw new InvalidOperationException("Helper je signalizirao finalizaciju prije uklanjanja registry zapisa.");
                        }
                    }
                }
                catch
                {
                    SetEvent(abort.DangerousGetHandle());
                    if (!helper.WaitForExit(10000))
                    {
                        helper.Kill();
                        helper.WaitForExit();
                    }
                    throw;
                }
            }
        }
    }

    private static void RunRegistryParent(string uninstaller, string root, string readyHandleValue, string commitHandleValue, string abortHandleValue, string doneHandleValue)
    {
        const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock";
        string install = Path.Combine(root, "install");
        string original = Path.Combine(install, "BalkanBlock-Uninstaller.exe");
        long readyValue;
        long commitValue;
        long abortValue;
        long doneValue;
        if (!long.TryParse(readyHandleValue, out readyValue)
            || !long.TryParse(commitHandleValue, out commitValue)
            || !long.TryParse(abortHandleValue, out abortValue)
            || !long.TryParse(doneHandleValue, out doneValue))
        {
            throw new ArgumentException("Neispravan event handle.");
        }

        IntPtr parentProcessHandle = OpenProcess(0x00100000, true, Process.GetCurrentProcess().Id);
        if (parentProcessHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException("Otvaranje parent procesa nije uspjelo: " + Marshal.GetLastWin32Error());
        }

        using (SafeWaitHandle parent = new SafeWaitHandle(parentProcessHandle, true))
        using (SafeWaitHandle ready = new SafeWaitHandle(new IntPtr(readyValue), false))
        using (SafeWaitHandle commit = new SafeWaitHandle(new IntPtr(commitValue), false))
        using (SafeWaitHandle abort = new SafeWaitHandle(new IntPtr(abortValue), false))
        using (SafeWaitHandle done = new SafeWaitHandle(new IntPtr(doneValue), false))
        using (SafeFileHandle handle = CreateFileW(
            original,
            0x00010000,
            7,
            IntPtr.Zero,
            3,
            0x00200000,
            IntPtr.Zero))
        {
            if (handle.IsInvalid)
            {
                throw new InvalidOperationException("Otvaranje originalnog uninstaller-a nije uspjelo: " + Marshal.GetLastWin32Error());
            }

            if (!SetHandleInformation(handle.DangerousGetHandle(), 1, 1)
                || !SetHandleInformation(ready.DangerousGetHandle(), 1, 1)
                || !SetHandleInformation(commit.DangerousGetHandle(), 1, 1)
                || !SetHandleInformation(abort.DangerousGetHandle(), 1, 1)
                || !SetHandleInformation(done.DangerousGetHandle(), 1, 1))
            {
                throw new InvalidOperationException("Označavanje handle-a za nasljeđivanje nije uspjelo: " + Marshal.GetLastWin32Error());
            }

            using (Process helper = Process.Start(new ProcessStartInfo(uninstaller)
            {
                Arguments = "/cleanup-self \"" + install + "\" \"BalkanBlock-Uninstaller-Backup-" + Guid.NewGuid().ToString("N") + "\" " + handle.DangerousGetHandle().ToInt64() + " " + ready.DangerousGetHandle().ToInt64() + " " + commit.DangerousGetHandle().ToInt64() + " " + abort.DangerousGetHandle().ToInt64() + " " + parent.DangerousGetHandle().ToInt64() + " " + done.DangerousGetHandle().ToInt64(),
                UseShellExecute = false,
                CreateNoWindow = true
            }))
            {
                try
                {
                    IntPtr[] waitHandles = { ready.DangerousGetHandle(), helper.Handle };
                    if (WaitForMultipleObjects(2, waitHandles, false, 10000) != 0)
                    {
                        throw new InvalidOperationException("Registry helper se nije pripremio na vrijeme.");
                    }

                    using (RegistryKey remaining = Registry.CurrentUser.OpenSubKey(keyPath, false))
                    {
                        if (remaining != null)
                        {
                            throw new InvalidOperationException("Registry helper nije uklonio originalni zapis prije pripreme.");
                        }
                    }

                    bool hiddenBackupFound = false;
                    using (RegistryKey parentKeys = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall", false))
                    {
                        foreach (string name in parentKeys.GetSubKeyNames())
                        {
                            if (!name.StartsWith("BalkanBlock-Uninstaller-Backup-", StringComparison.Ordinal))
                            {
                                continue;
                            }

                            using (RegistryKey backupKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + name, false))
                            {
                                object systemComponent = backupKey.GetValue("SystemComponent");
                                if (systemComponent is int && (int)systemComponent == 1)
                                {
                                    hiddenBackupFound = true;
                                }
                            }
                        }
                    }

                    if (!hiddenBackupFound)
                    {
                        throw new InvalidOperationException("Registry backup zapis nije skriven iz Add or remove programs.");
                    }

                    if (!SetEvent(abort.DangerousGetHandle()))
                    {
                        throw new InvalidOperationException("Signaliramanje event-a nije uspjelo: " + Marshal.GetLastWin32Error());
                    }

                    if (!helper.WaitForExit(10000))
                    {
                        helper.Kill();
                        helper.WaitForExit();
                        throw new InvalidOperationException("Registry helper se nije završio nakon prekida.");
                    }

                    if (helper.ExitCode != 0)
                    {
                        throw new InvalidOperationException("Registry helper je vratio grešku nakon prekida.");
                    }

                    IntPtr[] doneHandles = { done.DangerousGetHandle() };
                    if (WaitForMultipleObjects(1, doneHandles, false, 0) == 0)
                    {
                        throw new InvalidOperationException("Registry helper je signalizirao finalizaciju nakon greške.");
                    }
                }
                catch
                {
                    SetEvent(abort.DangerousGetHandle());
                    if (!helper.WaitForExit(10000))
                    {
                        helper.Kill();
                        helper.WaitForExit();
                    }
                    throw;
                }
            }
        }
    }

    private static void TryDeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(path))
        {
            File.Delete(file);
        }

        foreach (string directory in Directory.GetDirectories(path))
        {
            TryDeleteTree(directory);
        }

        Directory.Delete(path, false);
    }
}
