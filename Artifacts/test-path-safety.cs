using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BalkanBlock.Platform;

internal static class PathSafetyRegression
{
    private static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "BalkanBlock-PathSafety-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            RunDirectoryReplacementRegression(root);
            RunManifestHandleRegression(root);
            RunReparseRegression(root);
            RunDispositionLayoutRegression();
            RunCaseSensitivityRegression();
            RunDirectoryIdentityRegression(root);
            Console.WriteLine("PASS");
        }
        finally
        {
            TryDeleteTree(root);
        }
    }

    private static void RunDirectoryReplacementRegression(string root)
    {
        string install = Path.Combine(root, "install");
        string renamed = Path.Combine(root, "renamed");
        Directory.CreateDirectory(install);
        string originalFile = Path.Combine(install, "delete-me.txt");
        File.WriteAllText(originalFile, "original");

        using (DirectoryGuard guard = new DirectoryGuard())
        {
            guard.Open(install, false);
            Directory.Move(install, renamed);
            Directory.CreateDirectory(install);
            File.WriteAllText(Path.Combine(install, "delete-me.txt"), "decoy");

            string expectedWrite = Path.Combine(renamed, "write-me.txt");
            using (FileStream output = guard.OpenFileForWrite(Path.Combine(install, "write-me.txt")))
            using (StreamWriter writer = new StreamWriter(output))
            {
                writer.Write("safe");
            }

            if (!File.Exists(expectedWrite) || File.ReadAllText(expectedWrite) != "safe")
            {
                throw new InvalidOperationException("DirectoryGuard je pisao u zamjenski folder.");
            }

            if (File.Exists(Path.Combine(install, "write-me.txt")))
            {
                throw new InvalidOperationException("DirectoryGuard je stvorio fajl u zamjenskom folderu.");
            }

            guard.DeleteFile(Path.Combine(install, "delete-me.txt"));
            if (File.Exists(originalFile) && File.Exists(Path.Combine(renamed, "delete-me.txt")))
            {
                throw new InvalidOperationException("DirectoryGuard nije obrisao originalni fajl.");
            }

            if (!File.Exists(Path.Combine(install, "delete-me.txt")))
            {
                throw new InvalidOperationException("DirectoryGuard je obrisao fajl u zamjenskom folderu.");
            }
        }
    }

    private static void RunManifestHandleRegression(string root)
    {
        string install = Path.Combine(root, "manifest-install");
        string renamed = Path.Combine(root, "manifest-renamed");
        Directory.CreateDirectory(install);
        string manifest = Path.Combine(install, "manifest.txt");
        File.WriteAllLines(manifest, new[] { "original" });

        using (DirectoryGuard guard = new DirectoryGuard())
        {
            guard.Open(install, false);
            Directory.Move(install, renamed);
            Directory.CreateDirectory(install);
            File.WriteAllLines(manifest, new[] { "decoy" });
            string decoyOnly = Path.Combine(install, "decoy-only.txt");
            File.WriteAllText(decoyOnly, "decoy");

            string[] lines = guard.ReadAllLines(manifest);
            if (lines.Length != 1 || lines[0] != "original")
            {
                throw new InvalidOperationException("DirectoryGuard je pročitao zamjenski manifest.");
            }

            if (!guard.FileExists(manifest))
            {
                throw new InvalidOperationException("DirectoryGuard nije pronašao originalni manifest.");
            }

            if (guard.FileExists(decoyOnly))
            {
                throw new InvalidOperationException("DirectoryGuard je vidio fajl iz zamjenskog foldera.");
            }
        }
    }

    private static void RunReparseRegression(string root)
    {
        string target = Path.Combine(root, "reparse-target");
        string link = Path.Combine(root, "reparse-link");
        Directory.CreateDirectory(target);
        CreateJunction(link, target);

        bool rejected = false;
        try
        {
            using (DirectoryGuard guard = new DirectoryGuard())
            {
                guard.Open(link, false);
            }
        }
        catch (IOException exception)
        {
            rejected = exception.Message.IndexOf("reparse point", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        if (!rejected)
        {
            throw new InvalidOperationException("DirectoryGuard nije odbio reparse point.");
        }
    }

    private static void RunDispositionLayoutRegression()
    {
        Type dispositionType = typeof(DirectoryGuard).GetNestedType(
            "FileDispositionInformation",
            BindingFlags.NonPublic);
        if (dispositionType == null || Marshal.SizeOf(dispositionType) != 1)
        {
            throw new InvalidOperationException("FILE_DISPOSITION_INFO nije jednobajtni BOOLEAN.");
        }
    }

    private static void RunCaseSensitivityRegression()
    {
        using (DirectoryGuard guard = new DirectoryGuard())
        {
            FieldInfo handlesField = typeof(DirectoryGuard).GetField(
                "handles",
                BindingFlags.Instance | BindingFlags.NonPublic);
            object handles = handlesField.GetValue(guard);
            PropertyInfo comparerProperty = handles.GetType().GetProperty(
                "Comparer",
                BindingFlags.Instance | BindingFlags.Public);
            object comparer = comparerProperty.GetValue(handles, null);
            if (!object.Equals(comparer, StringComparer.Ordinal))
            {
                throw new InvalidOperationException("DirectoryGuard koristi case-insensitive ključeve za NT handle-ove.");
            }
        }
    }

    private static void RunDirectoryIdentityRegression(string root)
    {
        string directory = Path.Combine(root, "identity");
        Directory.CreateDirectory(directory);
        using (DirectoryGuard guard = new DirectoryGuard())
        {
            if (!guard.IsSameDirectory(directory, directory.ToUpperInvariant()))
            {
                throw new InvalidOperationException("DirectoryGuard nije prepoznao isti folder kroz case variantu putanje.");
            }
        }
    }

    private static void CreateJunction(string link, string target)
    {
        using (Process process = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        }))
        {
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("Kreiranje junctiona nije uspjelo.");
            }
        }
    }

    private static void TryDeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        DirectoryInfo info = new DirectoryInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(path, false);
            return;
        }

        foreach (string directory in Directory.GetDirectories(path))
        {
            TryDeleteTree(directory);
        }

        foreach (string file in Directory.GetFiles(path))
        {
            File.Delete(file);
        }

        Directory.Delete(path, false);
    }
}
