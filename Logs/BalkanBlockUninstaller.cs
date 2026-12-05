using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using BalkanBlock.Platform;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BalkanBlock.Uninstaller
{
    internal static class Program
    {
        private const string UninstallKeyParentPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        private const string UninstallKeyName = "BalkanBlock";
        private const string UninstallKeyPath = UninstallKeyParentPath + "\\" + UninstallKeyName;
        private const string InstalledFilesManifestName = "BalkanBlock-installed-files.txt";
        private const string RegistryBackupPrefix = "BalkanBlock-Uninstaller-Backup-";
        private const string InstallMutexName = @"Local\BalkanBlock-InstallMutation";
        private const uint HandleFlagInherit = 0x00000001;
        private const uint Synchronize = 0x00100000;
        private const uint WaitObject0 = 0;
        private const uint Infinite = 0xFFFFFFFF;
        private const uint RegistryQueryValue = 0x0001;
        private const uint RegistrySetValue = 0x0002;
        private const uint RegistryCreateSubKey = 0x0004;
        private const uint RegistryEnumerateSubKeys = 0x0008;
        private const uint DeleteAccess = 0x00010000;
        private const int ErrorFileNotFound = 2;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetEvent(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint milliseconds);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int RegOpenKeyEx(
            IntPtr key,
            string subKey,
            uint options,
            uint desiredAccess,
            out SafeRegistryHandle result);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int RegRenameKey(IntPtr key, string subKeyName, string newKeyName);

        [DllImport("ntdll.dll")]
        private static extern int NtDeleteKey(IntPtr keyHandle);

        [DllImport("ntdll.dll")]
        private static extern uint RtlNtStatusToDosError(int status);

        [STAThread]
        private static int Main(string[] args)
        {
            bool quiet = args.Length == 3 && IsArgument(args[2], "/quiet");
            long handleValue;
            long readyHandleValue;
            long commitHandleValue;
            long abortHandleValue;
            long parentHandleValue;
            long doneHandleValue;
            if (args.Length == 9 && IsArgument(args[0], "/cleanup-self")
                && long.TryParse(args[3], out handleValue)
                && long.TryParse(args[4], out readyHandleValue)
                && long.TryParse(args[5], out commitHandleValue)
                && long.TryParse(args[6], out abortHandleValue)
                && long.TryParse(args[7], out parentHandleValue)
                && long.TryParse(args[8], out doneHandleValue))
            {
                return CleanupSelf(
                    args[1],
                    args[2],
                    new IntPtr(handleValue),
                    new IntPtr(readyHandleValue),
                    new IntPtr(commitHandleValue),
                    new IntPtr(abortHandleValue),
                    new IntPtr(parentHandleValue),
                    new IntPtr(doneHandleValue));
            }

            bool updateQuiet = args.Length == 7 && IsArgument(args[6], "/quiet");
            int gamePid;
            if ((args.Length == 6 || updateQuiet)
                && IsArgument(args[0], "/apply-update")
                && int.TryParse(args[4], out gamePid))
            {
                return Updater.Run(args[1], args[2], args[3], gamePid, args[5], updateQuiet);
            }

            if ((args.Length != 2 && !quiet) || !IsArgument(args[0], "/uninstall"))
            {
                return 2;
            }

            return RunWithInstallMutex(args, quiet);
        }

        private static int RunWithInstallMutex(string[] args, bool quiet)
        {
            using (Mutex mutex = new Mutex(false, InstallMutexName))
            {
                mutex.WaitOne();
                try
                {
                    return RunUninstall(args, quiet);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        private static int RunUninstall(string[] args, bool quiet)
        {
            string installDirectory;
            try
            {
                installDirectory = NormalizeInstallDirectory(args[1]);
                RecoverRegistryBackups(installDirectory);
            }
            catch (Exception exception)
            {
                ShowError("Neispravan instalacioni folder: " + exception.Message, quiet);
                return 1;
            }

            if (IsDirectoryMissing(installDirectory))
            {
                if (IsRegisteredInstall(installDirectory))
                {
                    try
                    {
                        RemoveInstallationShortcuts(installDirectory);
                        DeleteRegisteredEntry(installDirectory);
                        return 0;
                    }
                    catch (Exception exception)
                    {
                        ShowError("Uklanjanje nije uspjelo: " + exception.Message, quiet);
                        return 1;
                    }
                }

                ShowError("Balkan Block nije pronađen u odabranom folderu.", quiet);
                return 3;
            }

            string helper = null;
            string registryBackupName = null;
            FileStream helperStream = null;
            EventWaitHandle readyEvent = null;
            EventWaitHandle commitEvent = null;
            EventWaitHandle abortEvent = null;
            EventWaitHandle doneEvent = null;
            Process helperProcess = null;
            SafeFileHandle uninstallerHandle = null;
            SafeWaitHandle parentWaitHandle = null;
            try
            {
                using (DirectoryGuard guard = new DirectoryGuard())
                {
                    guard.Open(installDirectory, false);
                    string gameExecutable = Path.Combine(installDirectory, "BalkanBlock.exe");
                    bool gameExists = guard.FileExists(gameExecutable);
                    if (!gameExists && !IsRegisteredInstall(installDirectory))
                    {
                        ShowError("Balkan Block nije pronađen u odabranom folderu.", quiet);
                        return 3;
                    }

                    string manifestPath = Path.Combine(installDirectory, InstalledFilesManifestName);
                    bool manifestExists = guard.FileExists(manifestPath);
                    if (!manifestExists && gameExists)
                    {
                        ShowError("Ova instalacija nema zapis instaliranih fajlova. Instalirajte najnoviju verziju pa ponovo uklonite igru.", quiet);
                        return 4;
                    }

                    List<string> installedFiles = ReadInstalledFiles(guard, installDirectory, manifestPath);
                    string uninstallerPath = Path.Combine(installDirectory, "BalkanBlock-Uninstaller.exe");
                    bool preserveUninstaller = guard.FileExists(uninstallerPath);
                    bool needsHelper = preserveUninstaller || IsRegisteredInstall(installDirectory);
                    if (needsHelper)
                    {
                        if (preserveUninstaller)
                        {
                            uninstallerHandle = guard.OpenFileForDelete(uninstallerPath);
                        }

                        registryBackupName = RegistryBackupPrefix + Guid.NewGuid().ToString("N");
                        helper = Path.Combine(Path.GetTempPath(), "BalkanBlock-Uninstaller-Helper-" + Guid.NewGuid().ToString("N") + ".exe");
                        helperStream = new FileStream(
                            helper,
                            FileMode.CreateNew,
                            FileAccess.Write,
                            FileShare.ReadWrite | FileShare.Delete);
                        using (FileStream source = new FileStream(
                            Process.GetCurrentProcess().MainModule.FileName,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.Read | FileShare.Delete))
                        {
                            source.CopyTo(helperStream);
                        }

                        helperStream.Dispose();
                        helperStream = null;
                        readyEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
                        commitEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
                        abortEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
                        doneEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
                        IntPtr currentProcessHandle = OpenProcess(Synchronize, true, Process.GetCurrentProcess().Id);
                        if (currentProcessHandle == IntPtr.Zero)
                        {
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        }

                        parentWaitHandle = new SafeWaitHandle(currentProcessHandle, true);
                        bool handlesMarked = SetHandleInformation(readyEvent.SafeWaitHandle.DangerousGetHandle(), HandleFlagInherit, HandleFlagInherit)
                            && SetHandleInformation(commitEvent.SafeWaitHandle.DangerousGetHandle(), HandleFlagInherit, HandleFlagInherit)
                            && SetHandleInformation(abortEvent.SafeWaitHandle.DangerousGetHandle(), HandleFlagInherit, HandleFlagInherit)
                            && SetHandleInformation(doneEvent.SafeWaitHandle.DangerousGetHandle(), HandleFlagInherit, HandleFlagInherit);
                        if (uninstallerHandle != null)
                        {
                            handlesMarked = SetHandleInformation(uninstallerHandle.DangerousGetHandle(), HandleFlagInherit, HandleFlagInherit) && handlesMarked;
                        }

                        if (!handlesMarked)
                        {
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        }

                        long uninstallerHandleValue = uninstallerHandle == null ? 0 : uninstallerHandle.DangerousGetHandle().ToInt64();
                        helperProcess = Process.Start(new ProcessStartInfo(helper)
                        {
                            Arguments = "/cleanup-self \"" + installDirectory + "\" \"" + registryBackupName + "\" " + uninstallerHandleValue + " " + readyEvent.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + commitEvent.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + abortEvent.SafeWaitHandle.DangerousGetHandle().ToInt64() + " " + parentWaitHandle.DangerousGetHandle().ToInt64() + " " + doneEvent.SafeWaitHandle.DangerousGetHandle().ToInt64(),
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });

                        try
                        {
                            IntPtr[] helperWaitHandles =
                            {
                                readyEvent.SafeWaitHandle.DangerousGetHandle(),
                                helperProcess.Handle
                            };
                            if (WaitForMultipleObjects(2, helperWaitHandles, false, 30000) != WaitObject0
                                || helperProcess.HasExited)
                            {
                                throw new InvalidOperationException("Pomoćni proces za uklanjanje se nije uspješno pripremio.");
                            }

                            RemoveInstallation(guard, installDirectory, installedFiles, preserveUninstaller, true);
                            commitEvent.Set();
                            IntPtr[] finalizeHandles =
                            {
                                doneEvent.SafeWaitHandle.DangerousGetHandle(),
                                helperProcess.Handle
                            };
                            if (WaitForMultipleObjects(2, finalizeHandles, false, 30000) != WaitObject0)
                            {
                                throw new InvalidOperationException("Pomoćni proces nije finalizirao uklanjanje.");
                            }

                            return 0;
                        }
                        catch
                        {
                            try
                            {
                                abortEvent.Set();
                                if (!helperProcess.WaitForExit(10000))
                                {
                                    helperProcess.Kill();
                                    helperProcess.WaitForExit();
                                }
                            }
                            catch
                            {
                            }

                            throw;
                        }
                    }

                    RemoveInstallation(guard, installDirectory, installedFiles, false, false);
                    return 0;
                }
            }
            catch (Exception exception)
            {
                if (registryBackupName != null)
                {
                    try
                    {
                        RestoreRegisteredEntry(installDirectory, registryBackupName);
                    }
                    catch (Exception restoreException)
                    {
                        LogCleanupError(restoreException);
                    }
                }

                ShowError("Uklanjanje nije uspjelo: " + exception.Message, quiet);
                return 1;
            }
            finally
            {
                if (uninstallerHandle != null)
                {
                    uninstallerHandle.Dispose();
                }

                if (parentWaitHandle != null)
                {
                    parentWaitHandle.Dispose();
                }

                if (readyEvent != null)
                {
                    readyEvent.Dispose();
                }

                if (commitEvent != null)
                {
                    commitEvent.Dispose();
                }

                if (abortEvent != null)
                {
                    abortEvent.Dispose();
                }

                if (doneEvent != null)
                {
                    doneEvent.Dispose();
                }

                if (helperStream != null)
                {
                    helperStream.Dispose();
                }

                if (helperProcess != null)
                {
                    helperProcess.Dispose();
                }

                TryDeleteTempFile(helper);
            }
        }

        private static void TryDeleteTempFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        private static void ShowError(string message, bool quiet)
        {
            if (quiet)
            {
                Console.Error.WriteLine(message);
                return;
            }

            MessageBox.Show(message, "Balkan Block", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private static void RemoveInstallation(
            DirectoryGuard guard,
            string installDirectory,
            List<string> installedFiles,
            bool preserveUninstaller,
            bool preserveManifest)
        {
            string manifestPath = Path.Combine(installDirectory, InstalledFilesManifestName);
            string uninstallerPath = Path.Combine(installDirectory, "BalkanBlock-Uninstaller.exe");
            foreach (string relativePath in installedFiles)
            {
                string fullPath = ResolveInstalledFile(installDirectory, relativePath);
                if (string.Equals(fullPath, manifestPath, StringComparison.OrdinalIgnoreCase)
                    || (preserveUninstaller && string.Equals(fullPath, uninstallerPath, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                guard.Open(Path.GetDirectoryName(fullPath), false);
                DeleteFileWithRetry(guard, fullPath);
            }

            RemoveInstallationShortcuts(installDirectory);
            if (!preserveManifest)
            {
                DeleteFileWithRetry(guard, manifestPath);
            }
        }

        private static void RemoveInstallationShortcuts(string installDirectory)
        {
            string gameExecutable = Path.Combine(installDirectory, "BalkanBlock.exe");
            RemoveShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Balkan Block.lnk"), gameExecutable);
            RemoveShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "Balkan Block.lnk"), gameExecutable);
        }

        private static int CleanupSelf(
            string installDirectory,
            string registryBackupName,
            IntPtr handleValue,
            IntPtr readyHandleValue,
            IntPtr commitHandleValue,
            IntPtr abortHandleValue,
            IntPtr parentHandleValue,
            IntPtr doneHandleValue)
        {
            try
            {
                StartSelfCleanupWatcher();
            }
            catch (Exception exception)
            {
                LogCleanupError(exception);
            }

            bool finalized = false;
            string[] manifestLines = null;
            Mutex crashMutex = null;
            bool crashMutexAcquired = false;
            try
            {
                installDirectory = NormalizeInstallDirectory(installDirectory);
                string manifestPath = Path.Combine(installDirectory, InstalledFilesManifestName);
                using (DirectoryGuard guard = new DirectoryGuard())
                {
                    guard.Open(installDirectory, false);
                    if (guard.FileExists(manifestPath))
                    {
                        manifestLines = guard.ReadAllLines(manifestPath);
                    }
                }

                using (SafeFileHandle handle = handleValue == IntPtr.Zero ? null : new SafeFileHandle(handleValue, true))
                using (SafeWaitHandle ready = new SafeWaitHandle(readyHandleValue, true))
                using (SafeWaitHandle commit = new SafeWaitHandle(commitHandleValue, true))
                using (SafeWaitHandle abort = new SafeWaitHandle(abortHandleValue, true))
                using (SafeWaitHandle parent = new SafeWaitHandle(parentHandleValue, true))
                using (SafeWaitHandle done = new SafeWaitHandle(doneHandleValue, true))
                {
                    DetachRegisteredEntry(installDirectory, registryBackupName);
                    if (!SetEvent(ready.DangerousGetHandle()))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    }

                    IntPtr[] waitHandles =
                    {
                        abort.DangerousGetHandle(),
                        commit.DangerousGetHandle(),
                        parent.DangerousGetHandle()
                    };
                    WaitForMultipleObjects(3, waitHandles, false, Infinite);
                    if (WaitForSingleObject(parent.DangerousGetHandle(), 0) == WaitObject0)
                    {
                        crashMutex = new Mutex(false, InstallMutexName);
                        crashMutex.WaitOne();
                        crashMutexAcquired = true;
                    }

                    if (WaitForSingleObject(abort.DangerousGetHandle(), 0) == WaitObject0)
                    {
                        RestoreRegisteredEntry(installDirectory, registryBackupName);
                        return 0;
                    }

                    if (WaitForSingleObject(commit.DangerousGetHandle(), 0) == WaitObject0)
                    {
                        if (manifestLines != null)
                        {
                            string committedManifestPath = Path.Combine(installDirectory, InstalledFilesManifestName);
                            using (DirectoryGuard guard = new DirectoryGuard())
                            {
                                guard.Open(installDirectory, false);
                                DeleteFileWithRetry(guard, committedManifestPath);
                            }
                        }

                        FinalizeRegisteredEntry(registryBackupName);
                        if (!SetEvent(done.DangerousGetHandle()))
                        {
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        }

                        finalized = true;
                        if (!crashMutexAcquired)
                        {
                            crashMutex = new Mutex(false, InstallMutexName);
                            crashMutex.WaitOne();
                            crashMutexAcquired = true;
                        }

                        WaitForSingleObject(parent.DangerousGetHandle(), 300000);
                        if (handle != null && !TryDeleteOpenFile(handle))
                        {
                            LogCleanupError(new InvalidOperationException("Uklanjanje uninstaller-a nije uspjelo."));
                        }

                        return 0;
                    }

                    RestoreRegisteredEntry(installDirectory, registryBackupName);
                    return 1;
                }
            }
            catch (Exception exception)
            {
                LogCleanupError(exception);
                if (!finalized)
                {
                    try
                    {
                        RestoreManifestIfMissing(installDirectory, manifestLines);
                    }
                    catch (Exception restoreException)
                    {
                        LogCleanupError(restoreException);
                    }

                    try
                    {
                        RestoreRegisteredEntry(installDirectory, registryBackupName);
                    }
                    catch (Exception restoreException)
                    {
                        LogCleanupError(restoreException);
                    }
                }

                return 1;
            }
            finally
            {
                if (crashMutexAcquired)
                {
                    crashMutex.ReleaseMutex();
                }

                if (crashMutex != null)
                {
                    crashMutex.Dispose();
                }
            }
        }

        internal static void StartSelfCleanupWatcher()
        {
            string helper = Process.GetCurrentProcess().MainModule.FileName;
            string fileName = Path.GetFileName(helper);
            if (!fileName.StartsWith("BalkanBlock-Uninstaller-Helper-", StringComparison.OrdinalIgnoreCase)
                && !fileName.StartsWith("BalkanBlock-Updater-", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string script = Path.Combine(Path.GetTempPath(), "BalkanBlock-Uninstaller-Cleanup-" + Guid.NewGuid().ToString("N") + ".cmd");
            File.WriteAllText(script,
                "@echo off\r\n" +
                "cd /d \"%SystemRoot%\\System32\"\r\n" +
                ":wait\r\n" +
                "tasklist /fi \"PID eq %~1\" | find \"%~1\" >nul\r\n" +
                "if not errorlevel 1 (\r\n" +
                "  ping 127.0.0.1 -n 2 >nul\r\n" +
                "  goto wait\r\n" +
                ")\r\n" +
                "del /f /q \"%~2\" >nul 2>&1\r\n" +
                "del /f /q \"%~f0\" >nul 2>&1\r\n");
            Process.Start(new ProcessStartInfo("cmd.exe")
            {
                Arguments = "/d /c call \"" + script + "\" " + Process.GetCurrentProcess().Id + " \"" + helper + "\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }

        private static bool TryDeleteOpenFile(SafeFileHandle handle)
        {
            for (int attempt = 0; attempt < 40; attempt++)
            {
                try
                {
                    DirectoryGuard.DeleteOpenFile(handle);
                    return true;
                }
                catch (Exception exception)
                {
                    if (attempt == 39)
                    {
                        LogCleanupError(exception);
                        return false;
                    }

                    Thread.Sleep(200);
                }
            }

            return false;
        }

        private static void LogCleanupError(Exception exception)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "BalkanBlock-Uninstaller-Error.log"),
                    DateTime.UtcNow.ToString("o") + " " + exception + Environment.NewLine);
            }
            catch
            {
            }
        }

        private static void RestoreManifestIfMissing(string installDirectory, string[] manifestLines)
        {
            if (manifestLines == null)
            {
                return;
            }

            string manifestPath = Path.Combine(installDirectory, InstalledFilesManifestName);
            using (DirectoryGuard guard = new DirectoryGuard())
            {
                guard.Open(installDirectory, false);
                if (!guard.FileExists(manifestPath))
                {
                    guard.WriteAllLines(manifestPath, manifestLines);
                }
            }
        }

        private static List<string> ReadInstalledFiles(DirectoryGuard guard, string installDirectory, string manifestPath)
        {
            if (!guard.FileExists(manifestPath))
            {
                string gameExecutable = Path.Combine(installDirectory, "BalkanBlock.exe");
                if (!guard.FileExists(gameExecutable) && IsRegisteredInstall(installDirectory))
                {
                    return new List<string>();
                }

                throw new FileNotFoundException("Ova instalacija nema zapis instaliranih fajlova.");
            }

            List<string> installedFiles = new List<string>();
            bool hasGameExecutable = false;
            bool hasUninstaller = false;
            foreach (string line in guard.ReadAllLines(manifestPath))
            {
                string relativePath = line;
                if (relativePath.Length == 0)
                {
                    continue;
                }

                ResolveInstalledFile(installDirectory, relativePath);
                installedFiles.Add(relativePath.Replace('/', Path.DirectorySeparatorChar));
                hasGameExecutable = hasGameExecutable || string.Equals(relativePath, "BalkanBlock.exe", StringComparison.Ordinal);
                hasUninstaller = hasUninstaller || string.Equals(relativePath, "BalkanBlock-Uninstaller.exe", StringComparison.Ordinal);
            }

            if (!hasGameExecutable || !hasUninstaller)
            {
                throw new InvalidDataException("Zapis instaliranih fajlova nije ispravan.");
            }

            return installedFiles;
        }

        internal static string ResolveInstalledFile(string installDirectory, string relativePath)
        {
            if (Path.IsPathRooted(relativePath))
            {
                throw new InvalidDataException("Neispravna putanja u zapisu instaliranih fajlova.");
            }

            string root = Path.GetFullPath(installDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullPath = Path.GetFullPath(Path.Combine(installDirectory, relativePath));
            if (!fullPath.StartsWith(root, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Neispravna putanja u zapisu instaliranih fajlova.");
            }

            return fullPath;
        }

        private static bool IsDirectoryMissing(string path)
        {
            try
            {
                File.GetAttributes(path);
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
            catch (FileNotFoundException)
            {
                return true;
            }
        }

        internal static string NormalizeInstallDirectory(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string root = Path.GetPathRoot(fullPath);
            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(trimmed, root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Korijen diska nije dozvoljen kao instalacioni folder.");
            }

            return trimmed;
        }

        private static bool IsRegisteredInstall(string installDirectory)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallKeyPath, false))
            {
                string registeredPath = key == null ? null : key.GetValue("InstallLocation") as string;
                return PathsEqual(registeredPath, installDirectory);
            }
        }

        private static void DeleteFileWithRetry(DirectoryGuard guard, string path)
        {
            const int attempts = 40;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                try
                {
                    guard.DeleteFile(path);
                    return;
                }
                catch (Exception)
                {
                    if (attempt == attempts - 1)
                    {
                        throw;
                    }

                    Thread.Sleep(200);
                }
            }
        }

        private static void RecoverRegistryBackups(string installDirectory)
        {
            using (SafeRegistryHandle parentHandle = OpenRegistryKey(UninstallKeyParentPath))
            {
                if (parentHandle == null)
                {
                    return;
                }

                using (RegistryKey parent = RegistryKey.FromHandle(parentHandle))
                {
                    bool mainExists;
                    using (RegistryKey existing = Registry.CurrentUser.OpenSubKey(UninstallKeyPath, false))
                    {
                        mainExists = existing != null;
                    }

                    foreach (string name in parent.GetSubKeyNames())
                    {
                        if (!name.StartsWith(RegistryBackupPrefix, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        string backupPath = UninstallKeyParentPath + "\\" + name;
                        using (SafeRegistryHandle backupHandle = OpenRegistryKey(backupPath))
                        {
                            if (backupHandle == null)
                            {
                                continue;
                            }

                            using (RegistryKey backupKey = RegistryKey.FromHandle(backupHandle))
                            {
                                if (!PathsEqual(backupKey.GetValue("InstallLocation") as string, installDirectory))
                                {
                                    continue;
                                }

                                ValidateRegisteredKey(backupKey, installDirectory);
                                if (!mainExists)
                                {
                                    backupKey.DeleteValue("SystemComponent", false);
                                    RenameRegistryKey(parentHandle, name, UninstallKeyName);
                                    mainExists = true;
                                }
                                else
                                {
                                    int status = NtDeleteKey(backupHandle.DangerousGetHandle());
                                    if (status != 0)
                                    {
                                        throw new Win32Exception((int)RtlNtStatusToDosError(status));
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        private static void DeleteRegisteredEntry(string installDirectory)
        {
            using (SafeRegistryHandle registryHandle = OpenRegistryKey(UninstallKeyPath))
            {
                if (registryHandle == null)
                {
                    return;
                }

                using (RegistryKey key = RegistryKey.FromHandle(registryHandle))
                {
                    ValidateRegisteredKey(key, installDirectory);
                    int status = NtDeleteKey(key.Handle.DangerousGetHandle());
                    if (status != 0)
                    {
                        throw new Win32Exception((int)RtlNtStatusToDosError(status));
                    }
                }
            }
        }

        private static void DetachRegisteredEntry(string installDirectory, string backupName)
        {
            ValidateRegistryBackupName(backupName);
            using (SafeRegistryHandle registryHandle = OpenRegistryKey(UninstallKeyPath))
            {
                if (registryHandle == null)
                {
                    return;
                }

                using (RegistryKey key = RegistryKey.FromHandle(registryHandle))
                using (SafeRegistryHandle parentHandle = OpenRegistryKey(UninstallKeyParentPath))
                {
                    ValidateRegisteredKey(key, installDirectory);
                    RenameRegistryKey(parentHandle, UninstallKeyName, backupName);
                    try
                    {
                        string backupPath = UninstallKeyParentPath + "\\" + backupName;
                        using (SafeRegistryHandle backupHandle = OpenRegistryKey(backupPath))
                        using (RegistryKey backupKey = RegistryKey.FromHandle(backupHandle))
                        {
                            backupKey.SetValue("SystemComponent", 1, RegistryValueKind.DWord);
                        }
                    }
                    catch
                    {
                        RenameRegistryKey(parentHandle, backupName, UninstallKeyName);
                        throw;
                    }
                }
            }
        }

        private static void RestoreRegisteredEntry(string installDirectory, string backupName)
        {
            ValidateRegistryBackupName(backupName);
            string backupPath = UninstallKeyParentPath + "\\" + backupName;
            using (SafeRegistryHandle registryHandle = OpenRegistryKey(backupPath))
            {
                if (registryHandle == null)
                {
                    return;
                }

                using (RegistryKey key = RegistryKey.FromHandle(registryHandle))
                using (SafeRegistryHandle parentHandle = OpenRegistryKey(UninstallKeyParentPath))
                using (RegistryKey existing = Registry.CurrentUser.OpenSubKey(UninstallKeyPath, false))
                {
                    if (existing != null)
                    {
                        throw new InvalidOperationException("Originalni uninstall registry zapis već postoji.");
                    }

                    ValidateRegisteredKey(key, installDirectory);
                    key.DeleteValue("SystemComponent", false);
                    RenameRegistryKey(parentHandle, backupName, UninstallKeyName);
                }
            }
        }

        private static void FinalizeRegisteredEntry(string backupName)
        {
            ValidateRegistryBackupName(backupName);
            string backupPath = UninstallKeyParentPath + "\\" + backupName;
            using (SafeRegistryHandle registryHandle = OpenRegistryKey(backupPath))
            {
                if (registryHandle == null)
                {
                    return;
                }

                using (RegistryKey key = RegistryKey.FromHandle(registryHandle))
                {
                    int status = NtDeleteKey(key.Handle.DangerousGetHandle());
                    if (status != 0)
                    {
                        throw new Win32Exception((int)RtlNtStatusToDosError(status));
                    }
                }
            }
        }

        private static SafeRegistryHandle OpenRegistryKey(string path)
        {
            const uint access = RegistryQueryValue |
                RegistryEnumerateSubKeys |
                RegistrySetValue |
                RegistryCreateSubKey |
                DeleteAccess;
            SafeRegistryHandle registryHandle;
            int result = RegOpenKeyEx(
                Registry.CurrentUser.Handle.DangerousGetHandle(),
                path,
                0,
                access,
                out registryHandle);
            if (result == ErrorFileNotFound)
            {
                return null;
            }

            if (result != 0)
            {
                throw new Win32Exception(result);
            }

            return registryHandle;
        }

        private static void ValidateRegisteredKey(RegistryKey key, string installDirectory)
        {
            string registeredPath = key.GetValue("InstallLocation") as string;
            if (!PathsEqual(registeredPath, installDirectory))
            {
                throw new InvalidOperationException("Uninstall registry zapis ne pripada odabranoj instalaciji.");
            }

            if (key.SubKeyCount != 0)
            {
                throw new InvalidOperationException("Uninstall registry zapis sadrži neočekivane podključeve.");
            }
        }

        private static void RenameRegistryKey(SafeRegistryHandle parentHandle, string oldName, string newName)
        {
            int result = RegRenameKey(parentHandle.DangerousGetHandle(), oldName, newName);
            if (result != 0)
            {
                throw new Win32Exception(result);
            }
        }

        private static void ValidateRegistryBackupName(string backupName)
        {
            if (string.IsNullOrEmpty(backupName)
                || !backupName.StartsWith(RegistryBackupPrefix, StringComparison.Ordinal)
                || backupName.IndexOfAny(new[] { '\\', '/' }) >= 0)
            {
                throw new InvalidDataException("Neispravno ime registry backup-a.");
            }
        }

        internal static bool PathsEqual(string first, string second)
        {
            if (string.Equals(first, second, StringComparison.Ordinal))
            {
                return true;
            }

            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
            {
                return false;
            }

            bool firstExists = Directory.Exists(first);
            bool secondExists = Directory.Exists(second);
            if (firstExists && secondExists)
            {
                using (DirectoryGuard guard = new DirectoryGuard())
                {
                    return guard.IsSameDirectory(first, second);
                }
            }

            if (firstExists != secondExists)
            {
                return false;
            }

            return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        }

        private static void RemoveShortcut(string shortcutPath, string gameExecutable)
        {
            if (!File.Exists(shortcutPath))
            {
                return;
            }

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                return;
            }

            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            bool remove = false;
            try
            {
                Type shortcutType = shortcut.GetType();
                string target = shortcutType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
                remove = !string.IsNullOrEmpty(target) && string.Equals(Path.GetFullPath(target), Path.GetFullPath(gameExecutable), StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                if (shortcut != null && Marshal.IsComObject(shortcut))
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }

                if (shell != null && Marshal.IsComObject(shell))
                {
                    Marshal.FinalReleaseComObject(shell);
                }
            }

            if (remove)
            {
                File.Delete(shortcutPath);
            }
        }

        private static bool IsArgument(string value, string expected)
        {
            return string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
        }
    }
}
