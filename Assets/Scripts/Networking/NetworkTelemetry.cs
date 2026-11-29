using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace BalkanBlock.Networking
{
    public static class NetworkTelemetry
    {
        private static readonly object Sync = new object();
        private static readonly string SessionId = Guid.NewGuid().ToString("N");
        private static readonly string FilePath = Path.Combine(
            Application.persistentDataPath,
            "BalkanBlock",
            "network-telemetry.jsonl");

        public static void Log(string eventName, string fields = "")
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                StringBuilder line = new StringBuilder(256);
                line.Append("{\"utc\":\"");
                line.Append(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                line.Append("\",\"session\":\"");
                line.Append(SessionId);
                line.Append("\",\"event\":\"");
                line.Append(Escape(eventName));
                line.Append('"');
                if (!string.IsNullOrEmpty(fields))
                {
                    line.Append(',');
                    line.Append(fields);
                }

                line.Append('}');
                lock (Sync)
                {
                    File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Telemetrija nije zapisana: {exception.Message}");
            }
        }

        public static string Number(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", " ")
                .Replace("\n", " ");
        }
    }
}
