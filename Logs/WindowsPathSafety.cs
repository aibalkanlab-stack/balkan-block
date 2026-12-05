using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BalkanBlock.Platform
{
    internal sealed class DirectoryGuard : IDisposable
    {
        private const uint FileListDirectory = 0x0001;
        private const uint FileReadData = 0x0001;
        private const uint FileReadAttributes = 0x0080;
        private const uint DeleteAccess = 0x00010000;
        private const uint Synchronize = 0x00100000;
        private const uint GenericWrite = 0x40000000;
        private const uint FileShareRead = 0x0001;
        private const uint FileShareWrite = 0x0002;
        private const uint FileShareDelete = 0x0004;
        private const uint FileShareAll = FileShareRead | FileShareWrite | FileShareDelete;
        private const uint FileCreate = 2;
        private const uint FileOpen = 1;
        private const uint OpenExisting = 3;
        private const uint FileOpenIf = 3;
        private const uint FileAttributeNormal = 0x0080;
        private const uint FileDirectoryFile = 0x00000001;
        private const uint FileNonDirectoryFile = 0x00000040;
        private const uint FileSynchronousIoNonAlert = 0x00000020;
        private const uint FileFlagBackupSemantics = 0x02000000;
        private const uint FileFlagOpenReparsePoint = 0x00200000;
        private const int FileDispositionInfoClass = 4;
        private const int ErrorFileNotFound = 2;
        private const int ErrorPathNotFound = 3;

        private readonly Dictionary<string, SafeFileHandle> handles =
            new Dictionary<string, SafeFileHandle>(StringComparer.Ordinal);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string fileName,
            uint desiredAccess,
            uint shareMode,
            IntPtr securityAttributes,
            uint creationDisposition,
            uint flagsAndAttributes,
            IntPtr templateFile);

        [DllImport("ntdll.dll", CharSet = CharSet.Unicode)]
        private static extern int NtCreateFile(
            out SafeFileHandle fileHandle,
            uint desiredAccess,
            ref ObjectAttributes objectAttributes,
            out IoStatusBlock ioStatusBlock,
            long allocationSize,
            uint fileAttributes,
            uint shareAccess,
            uint createDisposition,
            uint createOptions,
            IntPtr eaBuffer,
            uint eaLength);

        [DllImport("ntdll.dll")]
        private static extern uint RtlNtStatusToDosError(int status);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(
            SafeFileHandle file,
            out ByHandleFileInformation information);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(
            SafeFileHandle file,
            int informationClass,
            ref FileDispositionInformation information,
            uint size);

        [StructLayout(LayoutKind.Sequential)]
        private struct UnicodeString
        {
            public ushort Length;
            public ushort MaximumLength;
            public IntPtr Buffer;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ObjectAttributes
        {
            public uint Length;
            public IntPtr RootDirectory;
            public IntPtr ObjectName;
            public uint Attributes;
            public IntPtr SecurityDescriptor;
            public IntPtr SecurityQualityOfService;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoStatusBlock
        {
            public IntPtr Status;
            public UIntPtr Information;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ByHandleFileInformation
        {
            public FileAttributes FileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileDispositionInformation
        {
            public byte DeleteFile;
        }

        public void Open(string path, bool create)
        {
            string fullPath = NormalizeDirectoryPath(path);
            string root = Path.GetPathRoot(fullPath);
            SafeFileHandle current = OpenRoot(root);
            string currentPath = root;

            string relative = fullPath.Substring(root.Length)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (relative.Length == 0)
            {
                return;
            }

            string[] parts = relative.Split(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            foreach (string part in parts)
            {
                if (part.Length == 0)
                {
                    continue;
                }

                currentPath = Path.Combine(currentPath, part);
                SafeFileHandle existing;
                if (handles.TryGetValue(currentPath, out existing))
                {
                    current = existing;
                    continue;
                }

                current = OpenComponent(current, part, create, true);
                handles.Add(currentPath, current);
            }
        }

        public bool IsSameDirectory(string first, string second)
        {
            string firstPath = NormalizeDirectoryPath(first);
            string secondPath = NormalizeDirectoryPath(second);
            Open(firstPath, false);
            Open(secondPath, false);
            ByHandleFileInformation firstInformation = GetInformation(handles[firstPath]);
            ByHandleFileInformation secondInformation = GetInformation(handles[secondPath]);
            return firstInformation.VolumeSerialNumber == secondInformation.VolumeSerialNumber
                && firstInformation.FileIndexHigh == secondInformation.FileIndexHigh
                && firstInformation.FileIndexLow == secondInformation.FileIndexLow;
        }

        public FileStream OpenFileForWrite(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            Open(parent, false);
            SafeFileHandle parentHandle = handles[NormalizeDirectoryPath(parent)];
            SafeFileHandle handle = OpenFileComponent(
                parentHandle,
                Path.GetFileName(fullPath),
                GenericWrite | FileReadAttributes | Synchronize,
                true);

            try
            {
                ValidateFile(handle);
                return new FileStream(handle, FileAccess.Write);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        public FileStream OpenFileForRead(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            Open(parent, false);
            SafeFileHandle parentHandle = handles[NormalizeDirectoryPath(parent)];
            SafeFileHandle handle = OpenFileComponent(
                parentHandle,
                Path.GetFileName(fullPath),
                FileReadData | FileReadAttributes | Synchronize,
                false);

            try
            {
                ValidateFile(handle);
                return new FileStream(handle, FileAccess.Read);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        public bool FileExists(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            Open(parent, false);
            SafeFileHandle parentHandle = handles[NormalizeDirectoryPath(parent)];

            SafeFileHandle handle;
            try
            {
                handle = OpenFileComponent(
                    parentHandle,
                    Path.GetFileName(fullPath),
                    FileReadAttributes | Synchronize,
                    false);
            }
            catch (Win32Exception exception)
            {
                if (exception.NativeErrorCode == ErrorFileNotFound || exception.NativeErrorCode == ErrorPathNotFound)
                {
                    return false;
                }

                throw;
            }

            using (handle)
            {
                ValidateFile(handle);
                return true;
            }
        }

        public string[] ReadAllLines(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            Open(parent, false);
            SafeFileHandle parentHandle = handles[NormalizeDirectoryPath(parent)];
            SafeFileHandle handle = OpenFileComponent(
                parentHandle,
                Path.GetFileName(fullPath),
                FileReadData | FileReadAttributes | Synchronize,
                false);

            try
            {
                ValidateFile(handle);
                using (FileStream stream = new FileStream(handle, FileAccess.Read))
                using (StreamReader reader = new StreamReader(stream))
                {
                    List<string> lines = new List<string>();
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        lines.Add(line);
                    }

                    return lines.ToArray();
                }
            }
            finally
            {
                handle.Dispose();
            }
        }

        public string ReadAllText(string path)
        {
            using (FileStream stream = OpenFileForRead(path))
            using (StreamReader reader = new StreamReader(stream))
            {
                return reader.ReadToEnd();
            }
        }

        public void WriteAllLines(string path, IEnumerable<string> lines)
        {
            using (FileStream stream = OpenFileForWrite(path))
            using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                stream.SetLength(0);
                foreach (string line in lines)
                {
                    writer.WriteLine(line);
                }
            }
        }

        public SafeFileHandle OpenFileForDelete(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            Open(parent, false);
            SafeFileHandle parentHandle = handles[NormalizeDirectoryPath(parent)];
            SafeFileHandle handle = OpenFileComponent(
                parentHandle,
                Path.GetFileName(fullPath),
                DeleteAccess | FileReadAttributes | Synchronize,
                false);

            try
            {
                ValidateFile(handle);
                return handle;
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        public void DeleteFile(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            Open(parent, false);
            SafeFileHandle parentHandle = handles[NormalizeDirectoryPath(parent)];

            SafeFileHandle handle;
            try
            {
                handle = OpenFileComponent(
                    parentHandle,
                    Path.GetFileName(fullPath),
                    DeleteAccess | FileReadAttributes | Synchronize,
                    false);
            }
            catch (Win32Exception exception)
            {
                if (exception.NativeErrorCode == ErrorFileNotFound || exception.NativeErrorCode == ErrorPathNotFound)
                {
                    return;
                }

                throw;
            }

            using (handle)
            {
                DeleteOpenFile(handle);
            }
        }

        public static void DeleteOpenFile(SafeFileHandle handle)
        {
            ValidateFile(handle);
            FileDispositionInformation disposition = new FileDispositionInformation { DeleteFile = 1 };
            if (!SetFileInformationByHandle(
                handle,
                FileDispositionInfoClass,
                ref disposition,
                (uint)Marshal.SizeOf(typeof(FileDispositionInformation))))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        public void Dispose()
        {
            foreach (SafeFileHandle handle in handles.Values)
            {
                handle.Dispose();
            }

            handles.Clear();
        }

        private SafeFileHandle OpenRoot(string root)
        {
            SafeFileHandle existing;
            if (handles.TryGetValue(root, out existing))
            {
                return existing;
            }

            SafeFileHandle handle = CreateFileW(
                root,
                FileListDirectory | FileReadAttributes,
                FileShareAll,
                IntPtr.Zero,
                OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error);
            }

            try
            {
                ValidateDirectory(handle);
            }
            catch
            {
                handle.Dispose();
                throw;
            }

            handles.Add(root, handle);
            return handle;
        }

        private static SafeFileHandle OpenComponent(
            SafeFileHandle parent,
            string name,
            bool create,
            bool directory)
        {
            ValidateComponentName(name);
            if (!directory)
            {
                uint fileAccess = create
                    ? GenericWrite | FileReadAttributes | Synchronize
                    : DeleteAccess | FileReadAttributes | Synchronize;
                return OpenFileComponent(parent, name, fileAccess, create);
            }

            uint access = FileListDirectory | FileReadAttributes;
            try
            {
                SafeFileHandle existing = OpenRelative(
                    parent,
                    name,
                    access,
                    FileOpen,
                    FileFlagOpenReparsePoint);
                try
                {
                    ValidateDirectory(existing);
                    return existing;
                }
                catch
                {
                    existing.Dispose();
                    throw;
                }
            }
            catch (Win32Exception exception)
            {
                if (!create || (exception.NativeErrorCode != ErrorFileNotFound && exception.NativeErrorCode != ErrorPathNotFound))
                {
                    throw;
                }
            }

            SafeFileHandle created = OpenRelative(
                parent,
                name,
                access,
                FileCreate,
                FileDirectoryFile);
            try
            {
                ValidateDirectory(created);
                return created;
            }
            catch
            {
                created.Dispose();
                throw;
            }
        }

        private static SafeFileHandle OpenFileComponent(
            SafeFileHandle parent,
            string name,
            uint access,
            bool create)
        {
            ValidateComponentName(name);
            uint options = FileNonDirectoryFile |
                FileFlagOpenReparsePoint |
                FileSynchronousIoNonAlert;
            return OpenRelative(
                parent,
                name,
                access,
                create ? FileOpenIf : FileOpen,
                options);
        }

        internal static void ValidateComponentName(string name)
        {
            if (string.IsNullOrEmpty(name)
                || name == "."
                || name == ".."
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || name.EndsWith(".", StringComparison.Ordinal)
                || name.EndsWith(" ", StringComparison.Ordinal))
            {
                throw new IOException("Neispravno ime komponente putanje.");
            }

            string baseName = name.Split('.')[0];
            if (string.Equals(baseName, "CON", StringComparison.OrdinalIgnoreCase)
                || string.Equals(baseName, "PRN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(baseName, "AUX", StringComparison.OrdinalIgnoreCase)
                || string.Equals(baseName, "NUL", StringComparison.OrdinalIgnoreCase)
                || (baseName.Length == 4
                    && (baseName[0] == 'C' || baseName[0] == 'c')
                    && (baseName[1] == 'O' || baseName[1] == 'o')
                    && (baseName[2] == 'M' || baseName[2] == 'm')
                    && baseName[3] >= '1' && baseName[3] <= '9')
                || (baseName.Length == 4
                    && (baseName[0] == 'L' || baseName[0] == 'l')
                    && (baseName[1] == 'P' || baseName[1] == 'p')
                    && (baseName[2] == 'T' || baseName[2] == 't')
                    && baseName[3] >= '1' && baseName[3] <= '9'))
            {
                throw new IOException("Rezervisano ime komponente putanje.");
            }
        }

        private static SafeFileHandle OpenRelative(
            SafeFileHandle parent,
            string name,
            uint access,
            uint disposition,
            uint options)
        {
            IntPtr nameBuffer = Marshal.StringToHGlobalUni(name);
            IntPtr namePointer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(UnicodeString)));
            try
            {
                UnicodeString unicodeName = new UnicodeString
                {
                    Length = checked((ushort)(name.Length * sizeof(char))),
                    MaximumLength = checked((ushort)((name.Length + 1) * sizeof(char))),
                    Buffer = nameBuffer
                };
                Marshal.StructureToPtr(unicodeName, namePointer, false);

                ObjectAttributes attributes = new ObjectAttributes
                {
                    Length = (uint)Marshal.SizeOf(typeof(ObjectAttributes)),
                    RootDirectory = parent.DangerousGetHandle(),
                    ObjectName = namePointer
                };

                SafeFileHandle handle;
                IoStatusBlock ioStatus;
                int status = NtCreateFile(
                    out handle,
                    access,
                    ref attributes,
                    out ioStatus,
                    0,
                    FileAttributeNormal,
                    FileShareAll,
                    disposition,
                    options,
                    IntPtr.Zero,
                    0);
                if (status != 0)
                {
                    if (handle != null && !handle.IsInvalid)
                    {
                        handle.Dispose();
                    }

                    throw new Win32Exception((int)RtlNtStatusToDosError(status));
                }

                return handle;
            }
            finally
            {
                Marshal.FreeHGlobal(namePointer);
                Marshal.FreeHGlobal(nameBuffer);
            }
        }

        private static void ValidateDirectory(SafeFileHandle handle)
        {
            ByHandleFileInformation information = GetInformation(handle);
            if ((information.FileAttributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Putanja sadrži reparse point.");
            }

            if ((information.FileAttributes & FileAttributes.Directory) == 0)
            {
                throw new IOException("Očekivan je folder, ali je pronađen fajl.");
            }
        }

        private static void ValidateFile(SafeFileHandle handle)
        {
            ByHandleFileInformation information = GetInformation(handle);
            if ((information.FileAttributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Putanja sadrži reparse point.");
            }

            if ((information.FileAttributes & FileAttributes.Directory) != 0)
            {
                throw new IOException("Očekivan je fajl, ali je pronađen folder.");
            }

            if (information.NumberOfLinks > 1)
            {
                throw new IOException("Fajl ima više od jednog hard linka.");
            }
        }

        private static ByHandleFileInformation GetInformation(SafeFileHandle handle)
        {
            ByHandleFileInformation information;
            if (!GetFileInformationByHandle(handle, out information))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            return information;
        }

        private static string NormalizeDirectoryPath(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string root = Path.GetPathRoot(fullPath);
            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(
                trimmed,
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            {
                return root;
            }

            return trimmed;
        }
    }
}
