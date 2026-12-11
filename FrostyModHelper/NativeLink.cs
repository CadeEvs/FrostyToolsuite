using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace FrostyModHelper
{
    public static class NativeLink
    {
        public const int ERROR_SUCCESS = 0;
        public const int ERROR_FILE_NOT_FOUND = 2;
        public const int ERROR_PATH_NOT_FOUND = 3;
        public const int ERROR_ACCESS_DENIED = 5;
        public const int ERROR_NOT_SAME_DEVICE = 17;
        public const int ERROR_NOT_SUPPORTED = 50;
        public const int ERROR_INVALID_PARAMETER = 87;
        public const int ERROR_ALREADY_EXISTS = 183;
        public const int ERROR_TOO_MANY_LINKS = 1142;
        public const int ERROR_PRIVILEGE_NOT_HELD = 1314;

        private const uint SYMBOLIC_LINK_FLAG_FILE = 0x0;
        private const uint SYMBOLIC_LINK_FLAG_DIRECTORY = 0x1;
        private const uint SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE = 0x2;

        private const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;
        private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;

        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_ALL = 0x00000007;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
        private const uint FILE_ATTRIBUTE_READONLY = 0x00000001;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;

        private const int MaxPipeFrameBytes = 1024 * 1024;

        [DllImport("kernel32.dll", EntryPoint = "CreateSymbolicLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool CreateSymbolicLinkW(string lpSymlinkFileName, string lpTargetFileName, uint dwFlags);

        [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName,
            IntPtr lpSecurityAttributes);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(
            SafeFileHandle hDevice,
            uint dwIoControlCode,
            byte[] lpInBuffer,
            uint nInBufferSize,
            IntPtr lpOutBuffer,
            uint nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle hFile,
            out BY_HANDLE_FILE_INFORMATION lpFileInformation);

        [DllImport("kernel32.dll", EntryPoint = "GetFileAttributesW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFileAttributesW(string lpFileName);

        [DllImport("kernel32.dll", EntryPoint = "SetFileAttributesW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileAttributesW(string lpFileName, uint dwFileAttributes);

        [DllImport("kernel32.dll", EntryPoint = "DeleteFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteFileW(string lpFileName);

        [DllImport("kernel32.dll", EntryPoint = "RemoveDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveDirectoryW(string lpPathName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetNamedPipeClientProcessId(SafePipeHandle Pipe, out uint ClientProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetNamedPipeServerProcessId(SafePipeHandle Pipe, out uint ServerProcessId);

        public static string NormalizePath(string path)
        {
            return string.IsNullOrEmpty(path) ? path : Path.GetFullPath(path.Replace('/', '\\'));
        }

        // Reference: https://github.com/dotnet/dotnet/blob/8c85f264619a078f762c99452ffc0df6688ffc9a/src/runtime/src/libraries/System.Private.CoreLib/src/System/IO/Path.cs#L859
        /// <remarks>Relative path should have better compatibility on Wine/Proton</remarks>
        public static string GetRelativePath(string fromDir, string toPath)
        {
            var fullFrom = NormalizePath(fromDir);
            var fullTo = NormalizePath(toPath);

            var fromRoot = Path.GetPathRoot(fullFrom);
            var toRoot = Path.GetPathRoot(fullTo);
            if (string.IsNullOrEmpty(fromRoot) ||
                !string.Equals(fromRoot, toRoot, StringComparison.OrdinalIgnoreCase))
                return fullTo;

            var fromParts = fullFrom.TrimEnd('\\').Split('\\');
            var toParts = fullTo.TrimEnd('\\').Split('\\');

            var common = 0;
            while (common < fromParts.Length &&
                   common < toParts.Length &&
                   string.Equals(fromParts[common], toParts[common], StringComparison.OrdinalIgnoreCase))
                common++;

            var rel = new List<string>();
            for (var i = common; i < fromParts.Length; i++)
                rel.Add("..");
            for (var i = common; i < toParts.Length; i++)
                rel.Add(toParts[i]);

            return rel.Count == 0 ? "." : string.Join("\\", rel);
        }

        public static int CreateSymbolicLink(string linkPath, string targetPath, bool isDirectory)
        {
            var fullLink = NormalizePath(linkPath);
            var target = targetPath.Replace('/', '\\');

            var baseFlag = isDirectory ? SYMBOLIC_LINK_FLAG_DIRECTORY : SYMBOLIC_LINK_FLAG_FILE;
            if (CreateSymbolicLinkW(fullLink, target, baseFlag | SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE))
                return ERROR_SUCCESS;

            var err = Marshal.GetLastWin32Error();
            if (err == ERROR_INVALID_PARAMETER)
            {
                // Version older than Windows 10 1703 does not recognize SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE
                if (CreateSymbolicLinkW(fullLink, target, baseFlag))
                    return ERROR_SUCCESS;
                err = Marshal.GetLastWin32Error();
            }

            return err;
        }

        public static int CreateHardLink(string linkPath, string existingFilePath)
        {
            var fullLink = NormalizePath(linkPath);
            var fullExisting = NormalizePath(existingFilePath);

            if (CreateHardLinkW(fullLink, fullExisting, IntPtr.Zero))
                return ERROR_SUCCESS;

            return Marshal.GetLastWin32Error();
        }

        public static int CreateJunction(string junctionPath, string targetPath)
        {
            var normJunction = NormalizePath(junctionPath).TrimEnd('\\');
            var normTarget = NormalizePath(targetPath);
            if (normTarget.Length > 3)
                normTarget = normTarget.TrimEnd('\\');

            try
            {
                Directory.CreateDirectory(normJunction);
            }
            catch (UnauthorizedAccessException)
            {
                return ERROR_ACCESS_DENIED;
            }
            catch (IOException ex)
            {
                var hrErr = Marshal.GetHRForException(ex) & 0xFFFF;
                return hrErr != 0 ? hrErr : ERROR_ACCESS_DENIED;
            }

            var ok = false;
            try
            {
                var subName = @"\??\" + normTarget;
                var printName = normTarget;
                var subBytes = Encoding.Unicode.GetBytes(subName);
                var prtBytes = Encoding.Unicode.GetBytes(printName);

                // [MS-FSCC]: 2.1.2.5 Mount Point Reparse Data Buffer
                var pathBufLen = subBytes.Length + 2 + prtBytes.Length + 2;
                var reparseDataLen = (ushort)(8 + pathBufLen);
                var buf = new byte[8 + reparseDataLen];

                BitConverter.GetBytes(IO_REPARSE_TAG_MOUNT_POINT).CopyTo(buf, 0);
                BitConverter.GetBytes(reparseDataLen).CopyTo(buf, 4);
                BitConverter.GetBytes((ushort)0).CopyTo(buf, 6);
                BitConverter.GetBytes((ushort)0).CopyTo(buf, 8);
                BitConverter.GetBytes((ushort)subBytes.Length).CopyTo(buf, 10);
                BitConverter.GetBytes((ushort)(subBytes.Length + 2)).CopyTo(buf, 12);
                BitConverter.GetBytes((ushort)prtBytes.Length).CopyTo(buf, 14);
                subBytes.CopyTo(buf, 16);
                prtBytes.CopyTo(buf, 16 + subBytes.Length + 2);

                using (var handle = CreateFileW(
                           normJunction,
                           GENERIC_WRITE,
                           FILE_SHARE_ALL,
                           IntPtr.Zero,
                           OPEN_EXISTING,
                           FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
                           IntPtr.Zero))
                {
                    if (handle.IsInvalid)
                        return Marshal.GetLastWin32Error();

                    uint bytesReturned;
                    if (!DeviceIoControl(handle, FSCTL_SET_REPARSE_POINT,
                            buf, (uint)buf.Length,
                            IntPtr.Zero, 0, out bytesReturned,
                            IntPtr.Zero))
                        return Marshal.GetLastWin32Error();
                }

                ok = true;
                return ERROR_SUCCESS;
            }
            finally
            {
                if (!ok)
                    RemoveDirectoryW(normJunction);
            }
        }

        public static bool EntryExists(string path)
        {
            return !string.IsNullOrEmpty(path) && GetFileAttributesW(NormalizePath(path)) != INVALID_FILE_ATTRIBUTES;
        }

        public static bool IsReparsePoint(string path)
        {
            var attrs = GetFileAttributesW(NormalizePath(path));
            return attrs != INVALID_FILE_ATTRIBUTES && (attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0;
        }

        public static bool IsSameFile(string pathA, string pathB)
        {
            if (string.IsNullOrEmpty(pathA) || string.IsNullOrEmpty(pathB))
                return false;

            using (var hA = CreateFileW(NormalizePath(pathA), 0,
                       FILE_SHARE_ALL, IntPtr.Zero,
                       OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS,
                       IntPtr.Zero))
            {
                if (hA.IsInvalid)
                    return false;
                if (!GetFileInformationByHandle(hA, out var infoA))
                    return false;

                using (var hB = CreateFileW(NormalizePath(pathB), 0,
                           FILE_SHARE_ALL, IntPtr.Zero,
                           OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS,
                           IntPtr.Zero))
                {
                    if (hB.IsInvalid)
                        return false;
                    if (!GetFileInformationByHandle(hB, out var infoB))
                        return false;

                    return infoA.VolumeSerialNumber == infoB.VolumeSerialNumber
                           && infoA.FileIndexHigh == infoB.FileIndexHigh
                           && infoA.FileIndexLow == infoB.FileIndexLow;
                }
            }
        }

        public static void SafeDeleteFileIfExists(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;

            var normPath = NormalizePath(path);
            var attrs = GetFileAttributesW(normPath);
            if (attrs == INVALID_FILE_ATTRIBUTES)
                return;

            if ((attrs & FILE_ATTRIBUTE_DIRECTORY) != 0)
            {
                SafeDeleteDirectory(normPath);
                return;
            }

            if ((attrs & FILE_ATTRIBUTE_REPARSE_POINT) == 0 && (attrs & FILE_ATTRIBUTE_READONLY) != 0)
                SetFileAttributesW(normPath, attrs & ~FILE_ATTRIBUTE_READONLY);

            if (!DeleteFileW(normPath))
            {
                var err = Marshal.GetLastWin32Error();
                if (err != ERROR_FILE_NOT_FOUND && err != ERROR_PATH_NOT_FOUND)
                    throw new IOException($"Failed to delete file '{normPath}' (Win32 Error {err}).",
                        new Win32Exception(err));
            }
        }

        /// <remarks>.NET 4.8 cannot directly delete Junction Points.</remarks>
        public static void SafeDeleteDirectory(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;

            var normPath = NormalizePath(path).TrimEnd('\\');
            var attrs = GetFileAttributesW(normPath);
            if (attrs == INVALID_FILE_ATTRIBUTES)
                return;

            if ((attrs & FILE_ATTRIBUTE_DIRECTORY) == 0)
            {
                SafeDeleteFileIfExists(normPath);
                return;
            }

            if ((attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
            {
                // Directly unlink junction / symlink without touching target contents
                if (!RemoveDirectoryW(normPath))
                {
                    var err = Marshal.GetLastWin32Error();
                    if (err != ERROR_FILE_NOT_FOUND && err != ERROR_PATH_NOT_FOUND)
                        throw new IOException($"Failed to remove directory link '{normPath}' (Win32 Error {err}).",
                            new Win32Exception(err));
                }

                return;
            }

            foreach (var file in Directory.EnumerateFiles(normPath)) SafeDeleteFileIfExists(file);

            foreach (var subDir in Directory.EnumerateDirectories(normPath)) SafeDeleteDirectory(subDir);

            if ((attrs & FILE_ATTRIBUTE_READONLY) != 0) SetFileAttributesW(normPath, attrs & ~FILE_ATTRIBUTE_READONLY);

            if (!RemoveDirectoryW(normPath))
            {
                var err = Marshal.GetLastWin32Error();
                if (err != ERROR_FILE_NOT_FOUND && err != ERROR_PATH_NOT_FOUND)
                    throw new IOException($"Failed to remove directory '{normPath}' (Win32 Error {err}).",
                        new Win32Exception(err));
            }
        }

        public static string GenerateSecurePipeName()
        {
            var bytes = new byte[32];
            using (var rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(bytes);
            }

            var sb = new StringBuilder("FrostyModHelper_", 16 + 64);
            for (var i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }

        public static bool TryGetPipeClientPid(SafePipeHandle handle, out uint pid)
        {
            return GetNamedPipeClientProcessId(handle, out pid);
        }

        public static bool TryGetPipeServerPid(SafePipeHandle handle, out uint pid)
        {
            return GetNamedPipeServerProcessId(handle, out pid);
        }

        public static bool IsPathUnderDirectory(string candidatePath, string rootDir)
        {
            if (string.IsNullOrEmpty(candidatePath) || string.IsNullOrEmpty(rootDir))
                return false;

            var normRoot = NormalizePath(rootDir).TrimEnd('\\') + "\\";
            var normCandidate = NormalizePath(candidatePath);
            return normCandidate.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase);
        }

        /// <remarks>Prevent user accidentally escalate unsafe folder</remarks>
        public static bool IsSafeGameDirectory(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir))
                return false;

            string norm;
            try
            {
                norm = NormalizePath(gameDir).TrimEnd('\\');
            }
            catch
            {
                return false;
            }

            if (!Directory.Exists(norm))
                return false;

            // Reject well known system or container roots
            string[] forbiddenRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Path.GetPathRoot(norm)
            };

            foreach (var forbidden in forbiddenRoots)
            {
                if (string.IsNullOrEmpty(forbidden))
                    continue;
                var normForbidden = forbidden.TrimEnd('\\');
                if (string.Equals(norm, normForbidden, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            // Require recognizable Frostbite game data structure inside this specific folder
            var dataDir = Path.Combine(norm, "Data");
            if (!Directory.Exists(dataDir))
                return false;

            return File.Exists(Path.Combine(dataDir, "layout.toc"))
                   || File.Exists(Path.Combine(dataDir, "initfs_Win32"))
                   || File.Exists(Path.Combine(norm, "Patch", "layout.toc"))
                   || Directory.Exists(Path.Combine(norm, "Update"));
        }

        public static void WritePipeFrame(Stream stream, params string[] fields)
        {
            var joined = string.Join("\0", fields);
            var payload = Encoding.UTF8.GetBytes(joined);
            if (payload.Length > MaxPipeFrameBytes)
                throw new InvalidOperationException("IPC frame exceeds maximum size.");

            var lenBytes = BitConverter.GetBytes(payload.Length);
            stream.Write(lenBytes, 0, 4);
            if (payload.Length > 0)
                stream.Write(payload, 0, payload.Length);
            stream.Flush();
        }

        public static string[] ReadPipeFrame(Stream stream)
        {
            var lenBytes = new byte[4];
            if (!ReadExact(stream, lenBytes, 4))
                return null;

            var length = BitConverter.ToInt32(lenBytes, 0);
            if (length < 0 || length > MaxPipeFrameBytes)
                throw new InvalidDataException($"Invalid IPC frame length: {length}");

            if (length == 0)
                return Array.Empty<string>();

            var payload = new byte[length];
            if (!ReadExact(stream, payload, length))
                return null;

            var text = Encoding.UTF8.GetString(payload);
            return text.Split('\0');
        }

        private static bool ReadExact(Stream stream, byte[] buffer, int count)
        {
            var offset = 0;
            while (offset < count)
            {
                var read = stream.Read(buffer, offset, count - offset);
                if (read <= 0)
                    return false;
                offset += read;
            }

            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BY_HANDLE_FILE_INFORMATION
        {
            public uint FileAttributes;
            public FILETIME CreationTime;
            public FILETIME LastAccessTime;
            public FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }
    }
}