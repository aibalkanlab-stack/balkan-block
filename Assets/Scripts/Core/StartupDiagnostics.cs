using System;
using System.Diagnostics;
using Debug = UnityEngine.Debug;
using System.IO;
using UnityEngine;

namespace BalkanBlock.Core
{
    internal static class StartupDiagnostics
    {
        private static readonly object Sync = new object();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly string FilePath = Path.Combine(Application.persistentDataPath, "BalkanBlock", "startup-diagnostics.log");
        private static bool environmentLogged;

        public static void Mark(string stage)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    string line = DateTime.UtcNow.ToString("O") + " +" + Clock.ElapsedMilliseconds + "ms " + stage;
                    if (!environmentLogged)
                    {
                        line += " | " + DescribeEnvironment();
                        environmentLogged = true;
                    }

                    File.AppendAllText(FilePath, line + Environment.NewLine);
                }

                Debug.Log("[Startup] " + stage + " (+" + Clock.ElapsedMilliseconds + "ms)");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("Startup dijagnostika nije zapisana: " + exception.Message);
            }
        }

        private static string DescribeEnvironment()
        {
            return "unity=" + Application.unityVersion
                + " os=" + SystemInfo.operatingSystem
                + " cpu=" + SystemInfo.processorCount
                + " ram=" + SystemInfo.systemMemorySize
                + " gpu=" + SystemInfo.graphicsDeviceName
                + " vendor=" + SystemInfo.graphicsDeviceVendor
                + " vram=" + SystemInfo.graphicsMemorySize
                + " quality=" + QualitySettings.names[QualitySettings.GetQualityLevel()]
                + " screen=" + Screen.width + "x" + Screen.height;
        }
    }
}
