using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using BalkanBlock.Platform;
using Microsoft.Win32;

namespace BalkanBlock.Uninstaller
{
    internal static class Updater
    {
        private const string InstallMutexName = @"Local\BalkanBlock-InstallMutation";
        private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock";
        private const string ManifestName = "BalkanBlock-installed-files.txt";
        private const string GameExecutableName = "BalkanBlock.exe";
        private const string UninstallerName = "BalkanBlock-Uninstaller.exe";
        private const string VersionFileName = "version.txt";
        private const long MaxArchiveBytes = 1024L * 1024L * 1024L;
        private const long MaxUncompressedBytes = 4L * 1024L * 1024L * 1024L;
        private const int MaxEntryCount = 100000;
        private const int MaxManifestBytes = 4 * 1024 * 1024;

        private sealed class UpdatePlan
        {
            public readonly List<string> FileEntries = new List<string>();
            public readonly Dictionary<string, ZipArchiveEntry> Entries =
                new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            public string Version;
        }

        private sealed class RegistryState
        {
            public bool HadVersion;
            public object Version;
            public bool HadEstimatedSize;
            public object EstimatedSize;
        }

        internal static int Run(
            string zipPath,
            string installDirectory,
            string exePath,
            int gamePid,
            string expectedSha256,
            bool quiet)
        {
            try
            {
                Program.StartSelfCleanupWatcher();
            }
            catch (Exception exception)
            {
                LogError(exception);
            }

            try
            {
                string normalizedInstall = Program.NormalizeInstallDirectory(installDirectory);
                string expectedExe = Path.Combine(normalizedInstall, GameExecutableName);
                if (!Program.PathsEqual(exePath, expectedExe))
                {
                    throw new InvalidDataException("Putanja izvršnog fajla ne pripada instalaciji.");
                }

                using (Mutex mutex = new Mutex(false, InstallMutexName))
                {
                    if (!mutex.WaitOne(300000))
                    {
                        throw new InvalidOperationException("Balkan Block instalacija je zauzeta.");
                    }

                    try
                    {
                        WaitForGameExit(gamePid);
                        ApplyUpdate(zipPath, normalizedInstall, expectedSha256);
                    }
                    finally
                    {
                        mutex.ReleaseMutex();
                    }
                }

                Process.Start(new ProcessStartInfo(expectedExe)
                {
                    WorkingDirectory = normalizedInstall,
                    UseShellExecute = false
                });
                return 0;
            }
            catch (Exception exception)
            {
                LogError(exception);
                if (!quiet)
                {
                    MessageBox.Show(
                        "Ažuriranje nije uspjelo: " + exception.Message,
                        "Balkan Block",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }

                return 1;
            }
            finally
            {
                TryDeleteFile(zipPath);
            }
        }

        private static void WaitForGameExit(int gamePid)
        {
            if (gamePid <= 0)
            {
                return;
            }

            Process process;
            try
            {
                process = Process.GetProcessById(gamePid);
            }
            catch (ArgumentException)
            {
                return;
            }

            using (process)
            {
                if (!process.WaitForExit(30000))
                {
                    throw new InvalidOperationException("Igra se nije zatvorila prije ažuriranja.");
                }
            }
        }

        private static void ApplyUpdate(string zipPath, string installDirectory, string expectedSha256)
        {
            ValidateSha256(expectedSha256);
            using (FileStream zipStream = new FileStream(
                zipPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read))
            {
                if (zipStream.Length <= 0 || zipStream.Length > MaxArchiveBytes)
                {
                    throw new InvalidDataException("Veličina arhive ažuriranja nije dozvoljena.");
                }

                VerifyChecksum(zipStream, expectedSha256);
                zipStream.Position = 0;
                using (ZipArchive archive = new ZipArchive(zipStream, ZipArchiveMode.Read, true))
                using (DirectoryGuard guard = new DirectoryGuard())
                {
                    guard.Open(installDirectory, false);
                    UpdatePlan plan = ValidateArchive(archive, installDirectory);
                    List<string> oldFiles = ReadOldManifest(guard, installDirectory);
                    RegistryState registryState = ReadRegistryState(installDirectory);
                    string stage = CreateTempDirectory("BalkanBlock-update-stage-");
                    string backup = CreateTempDirectory("BalkanBlock-update-backup-");
                    try
                    {
                        ExtractNewFiles(archive, plan, stage);
                        Dictionary<string, string> backups = BackupExistingFiles(
                            guard,
                            installDirectory,
                            oldFiles,
                            plan,
                            backup);
                        try
                        {
                            ApplyFiles(guard, installDirectory, oldFiles, plan, stage);
                            UpdateRegistry(registryState, plan.Version, stage, plan);
                        }
                        catch
                        {
                            List<Exception> rollbackErrors = new List<Exception>();
                            try
                            {
                                Rollback(guard, installDirectory, plan, backups);
                            }
                            catch (Exception rollbackException)
                            {
                                rollbackErrors.Add(rollbackException);
                            }

                            try
                            {
                                RestoreRegistry(registryState);
                            }
                            catch (Exception registryException)
                            {
                                rollbackErrors.Add(registryException);
                            }

                            if (rollbackErrors.Count > 0)
                            {
                                throw new AggregateException(
                                    "Ažuriranje i rollback nije u potpunosti uspjelo.",
                                    rollbackErrors);
                            }

                            throw;
                        }
                    }
                    finally
                    {
                        TryDeleteDirectory(stage);
                        TryDeleteDirectory(backup);
                    }
                }
            }
        }

        private static UpdatePlan ValidateArchive(ZipArchive archive, string installDirectory)
        {
            if (archive.Entries.Count == 0 || archive.Entries.Count > MaxEntryCount)
            {
                throw new InvalidDataException("Arhiva ažuriranja nije ispravna.");
            }

            UpdatePlan plan = new UpdatePlan();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long totalUncompressed = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string relative = NormalizeRelativePath(installDirectory, entry.FullName);
                if (!seen.Add(relative))
                {
                    throw new InvalidDataException("Arhiva sadrži duplikate putanje.");
                }

                totalUncompressed += Math.Max(0, entry.Length);
                if (totalUncompressed > MaxUncompressedBytes)
                {
                    throw new InvalidDataException("Raspakovana arhiva je prevelika.");
                }

                plan.Entries.Add(relative, entry);
                if (!string.IsNullOrEmpty(entry.Name))
                {
                    plan.FileEntries.Add(relative);
                }
            }

            RequireFile(plan, GameExecutableName);
            RequireFile(plan, UninstallerName);
            RequireFile(plan, VersionFileName);
            RequireFile(plan, ManifestName);

            ZipArchiveEntry manifestEntry = plan.Entries[ManifestName];
            string manifestText;
            using (Stream stream = manifestEntry.Open())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                if (manifestEntry.Length > MaxManifestBytes)
                {
                    throw new InvalidDataException("Zapis instaliranih fajlova je prevelik.");
                }

                manifestText = reader.ReadToEnd();
            }

            if (manifestText.Length > MaxManifestBytes)
            {
                throw new InvalidDataException("Zapis instaliranih fajlova je prevelik.");
            }

            HashSet<string> manifestFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in manifestText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string relative = NormalizeRelativePath(installDirectory, line.Trim());
                if (!manifestFiles.Add(relative))
                {
                    throw new InvalidDataException("Zapis instaliranih fajlova sadrži duplikate.");
                }

                ZipArchiveEntry entry;
                if (!plan.Entries.TryGetValue(relative, out entry) || string.IsNullOrEmpty(entry.Name))
                {
                    throw new InvalidDataException("Zapis instaliranih fajlova ne odgovara arhivi.");
                }
            }

            foreach (string relative in plan.FileEntries)
            {
                if (!manifestFiles.Contains(relative))
                {
                    throw new InvalidDataException("Arhiva sadrži fajl koji nije u zapisu instaliranih fajlova.");
                }
            }

            if (!manifestFiles.Contains(GameExecutableName)
                || !manifestFiles.Contains(UninstallerName)
                || !manifestFiles.Contains(ManifestName))
            {
                throw new InvalidDataException("Zapis instaliranih fajlova nije potpun.");
            }

            ZipArchiveEntry versionEntry = plan.Entries[VersionFileName];
            using (Stream stream = versionEntry.Open())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                plan.Version = reader.ReadToEnd().Trim();
            }

            if (plan.Version.Length == 0 || plan.Version.Length > 64 || plan.Version.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            {
                throw new InvalidDataException("Verzija u arhivi nije ispravna.");
            }

            return plan;
        }

        private static void RequireFile(UpdatePlan plan, string relativePath)
        {
            ZipArchiveEntry entry;
            if (!plan.Entries.TryGetValue(relativePath, out entry) || string.IsNullOrEmpty(entry.Name))
            {
                throw new InvalidDataException("Arhivi nedostaje fajl: " + relativePath);
            }
        }

        private static string NormalizeRelativePath(string installDirectory, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidDataException("Arhiva sadrži praznu putanju.");
            }

            string normalized = path.Replace('/', '\\');
            if (Path.IsPathRooted(normalized)
                || normalized.StartsWith("\\", StringComparison.Ordinal)
                || normalized.IndexOf(':') >= 0)
            {
                throw new InvalidDataException("Arhiva sadrži apsolutnu putanju.");
            }

            string relative = normalized.TrimEnd('\\');
            if (relative.Length == 0)
            {
                throw new InvalidDataException("Arhiva sadrži praznu putanju.");
            }

            foreach (string component in relative.Split('\\'))
            {
                DirectoryGuard.ValidateComponentName(component);
            }

            string root = installDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string fullPath = Path.GetFullPath(Path.Combine(installDirectory, relative));
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Arhiva pokušava da izađe iz instalacenog foldera.");
            }

            return relative.Replace('\\', '/');
        }

        private static List<string> ReadOldManifest(DirectoryGuard guard, string installDirectory)
        {
            string manifestPath = Path.Combine(installDirectory, ManifestName);
            if (!guard.FileExists(manifestPath))
            {
                throw new FileNotFoundException("Instalacija nema zapis instaliranih fajlova.");
            }

            List<string> files = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasGame = false;
            bool hasUninstaller = false;
            bool hasManifest = false;
            foreach (string line in guard.ReadAllLines(manifestPath))
            {
                string relative = NormalizeRelativePath(installDirectory, line.Trim());
                if (!seen.Add(relative))
                {
                    throw new InvalidDataException("Stari zapis instaliranih fajlova sadrži duplikate.");
                }

                Program.ResolveInstalledFile(installDirectory, relative);
                files.Add(relative);
                hasGame = hasGame || string.Equals(relative, GameExecutableName, StringComparison.OrdinalIgnoreCase);
                hasUninstaller = hasUninstaller || string.Equals(relative, UninstallerName, StringComparison.OrdinalIgnoreCase);
                hasManifest = hasManifest || string.Equals(relative, ManifestName, StringComparison.OrdinalIgnoreCase);
            }

            if (!hasGame || !hasUninstaller || !hasManifest)
            {
                throw new InvalidDataException("Stari zapis instaliranih fajlova nije potpun.");
            }

            return files;
        }

        private static RegistryState ReadRegistryState(string installDirectory)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath, false))
            {
                if (key == null)
                {
                    return null;
                }

                if (!Program.PathsEqual(key.GetValue("InstallLocation") as string, installDirectory))
                {
                    throw new InvalidOperationException("Uninstall registry zapis ne pripada ovoj instalaciji.");
                }

                RegistryState state = new RegistryState();
                object version = key.GetValue("DisplayVersion");
                state.HadVersion = version != null;
                state.Version = version;
                object size = key.GetValue("EstimatedSize");
                state.HadEstimatedSize = size != null;
                state.EstimatedSize = size;
                return state;
            }
        }

        private static void ExtractNewFiles(ZipArchive archive, UpdatePlan plan, string stage)
        {
            foreach (string relative in plan.FileEntries)
            {
                string destination = Path.Combine(stage, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                using (Stream input = plan.Entries[relative].Open())
                using (FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }
            }
        }

        private static Dictionary<string, string> BackupExistingFiles(
            DirectoryGuard guard,
            string installDirectory,
            List<string> oldFiles,
            UpdatePlan plan,
            string backup)
        {
            Dictionary<string, string> backups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> candidates = new HashSet<string>(oldFiles, StringComparer.OrdinalIgnoreCase);
            foreach (string relative in plan.FileEntries)
            {
                candidates.Add(relative);
            }

            foreach (string relative in candidates)
            {
                string sourcePath = Program.ResolveInstalledFile(installDirectory, relative);
                if (!guard.FileExists(sourcePath))
                {
                    continue;
                }

                string backupPath = Path.Combine(backup, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(backupPath));
                using (FileStream input = guard.OpenFileForRead(sourcePath))
                using (FileStream output = new FileStream(backupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                }

                backups.Add(relative, backupPath);
            }

            return backups;
        }

        private static void ApplyFiles(
            DirectoryGuard guard,
            string installDirectory,
            List<string> oldFiles,
            UpdatePlan plan,
            string stage)
        {
            HashSet<string> newFiles = new HashSet<string>(plan.FileEntries, StringComparer.OrdinalIgnoreCase);
            foreach (string relative in oldFiles)
            {
                if (!newFiles.Contains(relative))
                {
                    DeleteFileWithRetry(guard, Program.ResolveInstalledFile(installDirectory, relative));
                }
            }

            foreach (string relative in plan.FileEntries)
            {
                if (string.Equals(relative, ManifestName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                CopyStagedFile(guard, installDirectory, stage, relative);
            }

            CopyStagedFile(guard, installDirectory, stage, ManifestName);
        }

        private static void CopyStagedFile(
            DirectoryGuard guard,
            string installDirectory,
            string stage,
            string relative)
        {
            string sourcePath = Path.Combine(stage, relative.Replace('/', Path.DirectorySeparatorChar));
            string destinationPath = Program.ResolveInstalledFile(installDirectory, relative);
            guard.Open(Path.GetDirectoryName(destinationPath), true);
            using (FileStream input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream output = guard.OpenFileForWrite(destinationPath))
            {
                output.SetLength(0);
                input.CopyTo(output);
            }
        }

        private static void Rollback(
            DirectoryGuard guard,
            string installDirectory,
            UpdatePlan plan,
            Dictionary<string, string> backups)
        {
            List<Exception> errors = new List<Exception>();
            foreach (string relative in plan.FileEntries)
            {
                if (backups.ContainsKey(relative))
                {
                    continue;
                }

                try
                {
                    DeleteFileWithRetry(guard, Program.ResolveInstalledFile(installDirectory, relative));
                }
                catch (Exception exception)
                {
                    errors.Add(exception);
                }
            }

            foreach (KeyValuePair<string, string> pair in backups)
            {
                if (string.Equals(pair.Key, ManifestName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    CopyBackupFile(guard, installDirectory, pair.Key, pair.Value);
                }
                catch (Exception exception)
                {
                    errors.Add(exception);
                }
            }

            string manifestBackup;
            if (backups.TryGetValue(ManifestName, out manifestBackup))
            {
                try
                {
                    CopyBackupFile(guard, installDirectory, ManifestName, manifestBackup);
                }
                catch (Exception exception)
                {
                    errors.Add(exception);
                }
            }

            if (errors.Count > 0)
            {
                throw new AggregateException("Rollback nije uspio za sve fajlove.", errors);
            }
        }

        private static void CopyBackupFile(
            DirectoryGuard guard,
            string installDirectory,
            string relative,
            string backupPath)
        {
            string destinationPath = Program.ResolveInstalledFile(installDirectory, relative);
            guard.Open(Path.GetDirectoryName(destinationPath), true);
            using (FileStream input = new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream output = guard.OpenFileForWrite(destinationPath))
            {
                output.SetLength(0);
                input.CopyTo(output);
            }
        }

        private static void UpdateRegistry(RegistryState state, string version, string stage, UpdatePlan plan)
        {
            if (state == null)
            {
                return;
            }

            long sizeBytes = 0;
            foreach (string relative in plan.FileEntries)
            {
                string path = Path.Combine(stage, relative.Replace('/', Path.DirectorySeparatorChar));
                sizeBytes += new FileInfo(path).Length;
            }

            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath, true))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Uninstall registry zapis je nestao tokom ažuriranja.");
                }

                key.SetValue("DisplayVersion", version);
                key.SetValue(
                    "EstimatedSize",
                    (int)Math.Min(int.MaxValue, sizeBytes / 1024),
                    RegistryValueKind.DWord);
            }
        }

        private static void RestoreRegistry(RegistryState state)
        {
            if (state == null)
            {
                return;
            }

            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath, true))
            {
                if (key == null)
                {
                    return;
                }

                if (state.HadVersion)
                {
                    key.SetValue("DisplayVersion", state.Version);
                }
                else
                {
                    key.DeleteValue("DisplayVersion", false);
                }

                if (state.HadEstimatedSize)
                {
                    key.SetValue("EstimatedSize", state.EstimatedSize);
                }
                else
                {
                    key.DeleteValue("EstimatedSize", false);
                }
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

        private static void VerifyChecksum(Stream stream, string expectedSha256)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash)
                {
                    builder.Append(value.ToString("x2"));
                }

                if (!string.Equals(builder.ToString(), expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("SHA256 ažuriranja se ne poklapa.");
                }
            }
        }

        private static void ValidateSha256(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 64)
            {
                throw new InvalidDataException("Neispravan SHA256 zapis.");
            }

            foreach (char character in value)
            {
                if (!((character >= '0' && character <= '9')
                    || (character >= 'a' && character <= 'f')
                    || (character >= 'A' && character <= 'F')))
                {
                    throw new InvalidDataException("Neispravan SHA256 zapis.");
                }
            }
        }

        private static string CreateTempDirectory(string prefix)
        {
            string path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (Exception exception)
            {
                LogError(exception);
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception)
            {
                LogError(exception);
            }
        }

        private static void LogError(Exception exception)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "BalkanBlock-Updater-Error.log"),
                    DateTime.UtcNow.ToString("o") + " " + exception + Environment.NewLine);
            }
            catch
            {
            }
        }
    }
}
