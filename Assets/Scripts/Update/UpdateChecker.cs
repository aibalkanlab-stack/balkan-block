using System;
using UnityEngine;

namespace BalkanBlock.Update
{
    [Serializable]
    public sealed class UpdateManifest
    {
        public string version;
        public string url;
        public string sha256;
    }

    public static class UpdateChecker
    {
        public static UpdateManifest Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }

            UpdateManifest manifest;
            try
            {
                manifest = JsonUtility.FromJson<UpdateManifest>(json);
            }
            catch (ArgumentException)
            {
                return null;
            }

            if (manifest == null || string.IsNullOrEmpty(manifest.version) || string.IsNullOrEmpty(manifest.url))
            {
                return null;
            }

            return manifest;
        }

        public static bool IsNewer(string localVersion, string remoteVersion)
        {
            Version remote;
            if (!Version.TryParse(remoteVersion, out remote))
            {
                return false;
            }

            Version local;
            if (!Version.TryParse(localVersion, out local))
            {
                local = new Version(0, 0, 0);
            }

            return remote > local;
        }
    }
}