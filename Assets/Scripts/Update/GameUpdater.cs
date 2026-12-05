using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using BalkanBlock.Core;
using BalkanBlock.UI;
using UnityEngine;
using UnityEngine.Networking;

namespace BalkanBlock.Update
{
    public sealed class GameUpdater : MonoBehaviour
    {
        private const string ManifestFileName = "update-url.txt";
        private const string VersionFileName = "version.txt";
        private const string UpdaterExecutableName = "BalkanBlock-Uninstaller.exe";

        private UnityEngine.UI.Text statusLabel;

        private IEnumerator Start()
        {
            StartupDiagnostics.Mark("updater_start");
            string installRoot = Directory.GetParent(Application.dataPath).FullName;
            string manifestUrl = ResolveManifestUrl(installRoot);
            if (string.IsNullOrEmpty(manifestUrl))
            {
                StartupDiagnostics.Mark("updater_no_url");
                yield break;
            }

            string localVersion = ReadLocalVersion(installRoot);
            UpdateManifest manifest = null;
            using (UnityWebRequest request = UnityWebRequest.Get(manifestUrl))
            {
                request.timeout = 10;
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success)
                {
                    manifest = UpdateChecker.Parse(request.downloadHandler.text);
                }
            }

            StartupDiagnostics.Mark(manifest == null ? "updater_manifest_failed" : "updater_manifest_ready");
            if (manifest == null || !UpdateChecker.IsNewer(localVersion, manifest.version))
            {
                StartupDiagnostics.Mark("updater_no_update");
                yield break;
            }

            StartupDiagnostics.Mark("updater_download_start");
            ShowOverlay($"AŽURIRANJE {manifest.version} — SKIDAM...");
            string zipPath = Path.Combine(
                Path.GetTempPath(),
                "BalkanBlock-update-" + Guid.NewGuid().ToString("N") + ".zip");
            using (UnityWebRequest request = UnityWebRequest.Get(manifest.url))
            {
                request.timeout = 600;
                request.downloadHandler = new DownloadHandlerFile(zipPath);
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    FailUpdate(zipPath, $"Ažuriranje nije uspjelo: {request.error}");
                    yield break;
                }
            }

            StartupDiagnostics.Mark("updater_download_complete");
            if (!IsSha256(manifest.sha256) || !VerifyChecksum(zipPath, manifest.sha256))
            {
                FailUpdate(zipPath, "Ažuriranje nije uspjelo: oštećen fajl.");
                yield break;
            }

            string exePath = Path.Combine(installRoot, "BalkanBlock.exe");
            string uninstallerPath = Path.Combine(installRoot, UpdaterExecutableName);
            if (!File.Exists(uninstallerPath) || !File.Exists(exePath))
            {
                FailUpdate(zipPath, "Ažuriranje nije uspjelo: nedostaju fajlovi.");
                yield break;
            }

            string updaterPath = Path.Combine(
                Path.GetTempPath(),
                "BalkanBlock-Updater-" + Guid.NewGuid().ToString("N") + ".exe");
            try
            {
                File.Copy(uninstallerPath, updaterPath);
            }
            catch (Exception exception)
            {
                TryDeleteFile(updaterPath);
                FailUpdate(zipPath, "Ažuriranje nije uspjelo: " + exception.Message);
                yield break;
            }

            statusLabel.text = "AŽURIRANJE — INSTALIRAM I RESTARTUJEM...";
            ProcessStartInfo start = new ProcessStartInfo
            {
                FileName = updaterPath,
                Arguments = $"/apply-update \"{zipPath}\" \"{installRoot}\" \"{exePath}\" {Process.GetCurrentProcess().Id} \"{manifest.sha256}\" /quiet",
                WorkingDirectory = installRoot,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            try
            {
                Process.Start(start);
            }
            catch (Exception exception)
            {
                TryDeleteFile(updaterPath);
                FailUpdate(zipPath, "Ažuriranje nije uspjelo: " + exception.Message);
                yield break;
            }

            StartupDiagnostics.Mark("updater_restarting");
            Application.Quit();
        }

        private static string ResolveManifestUrl(string installRoot)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--update-url");
            if (index >= 0 && index + 1 < args.Length)
            {
                return args[index + 1];
            }

            string path = Path.Combine(installRoot, ManifestFileName);
            if (!File.Exists(path))
            {
                return null;
            }

            string url = File.ReadAllText(path).Trim();
            return url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : null;
        }

        private static string ReadLocalVersion(string installRoot)
        {
            string path = Path.Combine(installRoot, VersionFileName);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        }

        private static bool VerifyChecksum(string zipPath, string expected)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(zipPath))
            {
                string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
                return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static bool IsSha256(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 64)
            {
                return false;
            }

            foreach (char character in value)
            {
                if (!((character >= '0' && character <= '9')
                    || (character >= 'a' && character <= 'f')
                    || (character >= 'A' && character <= 'F')))
                {
                    return false;
                }
            }

            return true;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        private void FailUpdate(string zipPath, string message)
        {
            StartupDiagnostics.Mark("updater_failed");
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }

            UnityEngine.Debug.LogWarning(message);
            if (statusLabel != null)
            {
                Destroy(statusLabel.transform.parent.gameObject);
                statusLabel = null;
            }
        }

        private void ShowOverlay(string message)
        {
            GameObject canvasObject = new GameObject("UpdateOverlay", typeof(Canvas));
            canvasObject.transform.SetParent(transform, false);
            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 999;
            UIFactory.Image("UpdateBackdrop", canvasObject.transform, new Color(0.04f, 0.04f, 0.035f, 0.97f),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, false);
            statusLabel = UIFactory.Label("UpdateStatus", canvasObject.transform, message, 30, UIFactory.Text,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900f, 80f));
        }
    }
}