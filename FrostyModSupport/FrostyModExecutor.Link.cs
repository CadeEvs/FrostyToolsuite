using Frosty.Controls;
using Frosty.Core;
using Frosty.Core.Windows;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Frosty.Core.Controls;
using FrostyModHelper;

namespace Frosty.ModSupport
{
    public enum LinkMode
    {
        SymbolicLink, // Default
        HardLink,
        Skip
    }

    public enum LinkTestStatus
    {
        Ok,
        PrivilegeNotHeld,
        FolderAccessDenied,
        Error
    }

    public class LinkTestResult
    {
        public LinkTestStatus Status { get; set; }
        public string Message { get; set; }
        public bool Succeeded => Status == LinkTestStatus.Ok;
    }

    public partial class FrostyModExecutor
    {
        private const string LinkModeFileName = "link_mode.txt";

        private static string GetLinkModeStamp(LinkMode mode, bool useJunctions)
        {
            if (mode == LinkMode.Skip)
                return mode.ToString();
            return $"{mode}|Junctions={useJunctions}";
        }

        private static bool IsModDataLinkModeMatching(string modDataPath, LinkMode mode, bool useJunctions)
        {
            string stampPath = Path.Combine(modDataPath, LinkModeFileName);
            if (!File.Exists(stampPath))
                return false;

            try
            {
                string saved = File.ReadAllText(stampPath).Trim();
                return string.Equals(saved, GetLinkModeStamp(mode, useJunctions), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static LinkTestResult Test(string gameBasePath, LinkMode mode, bool useJunctions)
        {
            string gameRoot = NativeLink.NormalizePath(gameBasePath).TrimEnd('\\');
            string modDataParent = Path.Combine(gameRoot, "ModData");
            bool modDataParentExist = Directory.Exists(modDataParent);

            string testDir = Path.Combine(modDataParent, $"FrostyLinkTest_{Guid.NewGuid():N}");
            try
            {
                string writeTestFile = Path.Combine(testDir, "write.tmp");
                try
                {
                    Directory.CreateDirectory(testDir);
                    File.WriteAllText(writeTestFile, "OK");
                }
                catch (UnauthorizedAccessException)
                {
                    return new LinkTestResult
                    {
                        Status = LinkTestStatus.FolderAccessDenied,
                        Message = $"Access denied when writing to \"{modDataParent}\"."
                    };
                }
                catch (IOException ex)
                {
                    ShowExceptionBoxOnUIThread(ex, "Link Test Failed - Frosty Toolsuite");
                    App.Logger.LogError($"Failed to write to \"{modDataParent}\" (0x{ex.HResult:X8}):\r\n{ex}");
                    return new LinkTestResult
                    {
                        Status = LinkTestStatus.Error,
                        Message = $"Failed to write to \"{modDataParent}\" (0x{ex.HResult:X8}): {ex.Message}"
                    };
                }

                if (mode == LinkMode.Skip)
                    return new LinkTestResult { Status = LinkTestStatus.Ok };

                string sampleDir = Directory.Exists(Path.Combine(gameRoot, "Data"))
                    ? Path.Combine(gameRoot, "Data")
                    : gameRoot;

                string sampleFile = Path.Combine(gameRoot, GetPatchPath(), "layout.toc");
                if (!File.Exists(sampleFile))
                    sampleFile = Path.Combine(gameRoot, "Data", "layout.toc");
                if (!File.Exists(sampleFile))
                    sampleFile = writeTestFile;
                
                // Directory
                if (useJunctions)
                {
                    string juncPath = Path.Combine(testDir, "dir_junction");
                    int err = NativeLink.CreateJunction(juncPath, sampleDir);
                    if (err != NativeLink.ERROR_SUCCESS)
                        return CreateTestError(err, modDataParent, mode, isDirectory: true);
                }
                else if (mode != LinkMode.HardLink) // Hard Link do not support linking folder
                {
                    int err = NativeLink.CreateSymbolicLink(Path.Combine(testDir, "dir_symlink"),
                        NativeLink.GetRelativePath(testDir, sampleDir), isDirectory: true);
                    if (err != NativeLink.ERROR_SUCCESS)
                        return CreateTestError(err, modDataParent, mode, isDirectory: true);
                }

                // File
                string fileLinkPath = Path.Combine(testDir, "file_link.tmp");
                if (mode == LinkMode.HardLink)
                {
                    int err = NativeLink.CreateHardLink(fileLinkPath, sampleFile);
                    if (err != NativeLink.ERROR_SUCCESS)
                        return CreateTestError(err, modDataParent, mode, isDirectory: false);
                }
                else
                {
                    int err = NativeLink.CreateSymbolicLink(fileLinkPath,
                        NativeLink.GetRelativePath(testDir, sampleFile), isDirectory: false);
                    if (err != NativeLink.ERROR_SUCCESS)
                        return CreateTestError(err, modDataParent, mode, isDirectory: false);
                }

                return new LinkTestResult { Status = LinkTestStatus.Ok };
            }
            finally
            {
                try { NativeLink.SafeDeleteDirectory(testDir); } catch { }
                if (!modDataParentExist && Directory.Exists(modDataParent))
                {
                    try
                    {
                        if (!Directory.EnumerateFileSystemEntries(modDataParent).Any())
                            Directory.Delete(modDataParent, false);
                    }
                    catch { }
                }
            }
        }

        private static LinkTestResult CreateTestError(int err, string pathForDrive, LinkMode mode, bool isDirectory)
        {
            if (err == NativeLink.ERROR_PRIVILEGE_NOT_HELD)
            {
                return new LinkTestResult
                {
                    Status = LinkTestStatus.PrivilegeNotHeld,
                    Message = "Creating symbolic links requires Windows Developer Mode or Administrator privileges (Win32 Error 1314)."
                };
            }

            if (err == NativeLink.ERROR_ACCESS_DENIED)
            {
                return new LinkTestResult
                {
                    Status = LinkTestStatus.FolderAccessDenied,
                    Message = $"Access denied when creating links in \"{pathForDrive}\" (Win32 Error 5). The game may be installed in a protected folder such as C:\\Program Files"
                };
            }

            if (err == NativeLink.ERROR_NOT_SAME_DEVICE)
            {
                return new LinkTestResult
                {
                    Status = LinkTestStatus.Error,
                    Message = $"{mode} cannot link across different drives/volumes (Win32 Error 17). Please try switch File Link Type in Options."
                };
            }

            if (err == NativeLink.ERROR_TOO_MANY_LINKS)
            {
                return new LinkTestResult
                {
                    Status = LinkTestStatus.Error,
                    Message = "Reached the file system's maximum hard link limit per file (Win32 Error 1142). Please delete unused ModData or try switch File Link Type to Symbolic Link in Options."
                };
            }

            string driveFormat = null;
            try
            {
                string root = Path.GetPathRoot(NativeLink.NormalizePath(pathForDrive));
                if (!string.IsNullOrEmpty(root))
                    driveFormat = new DriveInfo(root).DriveFormat;
            }
            catch { }
            
            if (err == 1 || err == NativeLink.ERROR_NOT_SUPPORTED ||
                string.Equals(driveFormat, "exFAT", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(driveFormat, "FAT32", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(driveFormat, "FAT", StringComparison.OrdinalIgnoreCase))
            {
                return new LinkTestResult
                {
                    Status = LinkTestStatus.Error,
                    Message = $"The drive filesystem \"{driveFormat ?? "unknown"}\" does not support {mode} (Win32 Error {err}). Please move the game to an NTFS drive."
                };
            }

            return new LinkTestResult
            {
                Status = LinkTestStatus.Error,
                Message = $"Link test failed for {(isDirectory ? "directory" : "file")} using {mode} (Win32 Error {err})."
            };
        }

        private ElevatedLinkSession PrepareLinkSession(
            string gameBasePath,
            ref LinkMode linkMode,
            ref bool useJunctions,
            CancellationToken cancelToken)
        {
            bool triedAutoElevate = false;
            string statusMessage = null;

            while (true)
            {
                cancelToken.ThrowIfCancellationRequested();

                LinkTestResult test = Test(gameBasePath, linkMode, useJunctions);
                if (test.Succeeded)
                    return new ElevatedLinkSession();

                if (test.Status == LinkTestStatus.Error)
                {
                    FrostyMessageBox.Show(test.Message, "Frosty Toolsuite");
                    return null;
                }

                if (!triedAutoElevate && test.Status == LinkTestStatus.PrivilegeNotHeld && Config.Get<bool>("AlwaysRequestAdminForLinks", false))
                {
                    triedAutoElevate = true;
                    ElevatedLinkSession elevatedSession = TryStartElevatedHelper(gameBasePath, cancelToken, out string elevateError);
                    if (elevatedSession != null)
                        return elevatedSession;

                    statusMessage = elevateError;
                }

                LinkPermissionFailureKind kind = test.Status == LinkTestStatus.PrivilegeNotHeld
                    ? LinkPermissionFailureKind.PrivilegeNotHeld
                    : LinkPermissionFailureKind.AccessDenied;

                LinkMode capturedMode = linkMode;
                bool capturedJunctions = useJunctions;
                string initialStatus = statusMessage;
                statusMessage = null;

                LinkPermissionAction action = LinkPermissionWindow.ShowOnUIThread(
                    kind,
                    initialStatus,
                    gameBasePath.TrimEnd('\\'),
                    () =>
                    {
                        LinkTestResult r = Test(gameBasePath, capturedMode, capturedJunctions);
                        bool kindChanged = !r.Succeeded && (
                            (kind == LinkPermissionFailureKind.PrivilegeNotHeld && r.Status != LinkTestStatus.PrivilegeNotHeld) ||
                            (kind == LinkPermissionFailureKind.AccessDenied && r.Status != LinkTestStatus.FolderAccessDenied));
                        return Tuple.Create(r.Succeeded || kindChanged, r.Message);
                    },
                    kind == LinkPermissionFailureKind.AccessDenied
                        ? new Func<Tuple<bool, string>>(() => TryGrantGameFolderAccess(gameBasePath))
                        : null);

                switch (action)
                {
                    case LinkPermissionAction.ContinueWithoutElevation:
                        // Verify again in while (true) to guarantee permissions are ready
                        continue;

                    case LinkPermissionAction.SwitchedToHardLink:
                        linkMode = LinkMode.HardLink;
                        useJunctions = true;
                        Config.Add("ModDataLinkType", linkMode.ToString(), ConfigScope.Game);
                        Config.Add("ModDataUseJunctionPoints", true, ConfigScope.Game);
                        Config.Save();
                        continue;

                    case LinkPermissionAction.AlwaysElevate:
                    {
                        triedAutoElevate = true;
                        ElevatedLinkSession elevatedSession = TryStartElevatedHelper(gameBasePath, cancelToken, out string elevateError);
                        if (elevatedSession == null)
                        {
                            statusMessage = elevateError;
                            continue;
                        }
                        return elevatedSession;
                    }

                    case LinkPermissionAction.RestartAsAdmin:
                        if (TryRestartCurrentAppAsAdmin(out string restartError))
                            return null;
                        statusMessage = restartError;
                        continue;

                    default:
                        return null;
                }
            }
        }

        private static void ShowExceptionBoxOnUIThread(Exception ex, string title)
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA && Application.Current != null)
                Application.Current.Dispatcher.Invoke(() => FrostyExceptionBox.Show(ex, title));
            else
                FrostyExceptionBox.Show(ex, title);
        }

        private static Tuple<bool, string> TryGrantGameFolderAccess(string gameBasePath)
        {
            if (!NativeLink.IsSafeGameDirectory(gameBasePath))
                return Tuple.Create(false, $"Refused to modify permissions for \"{gameBasePath}\": not a valid game directory.");

            string normGameRoot = NativeLink.NormalizePath(gameBasePath).TrimEnd('\\');
            SecurityIdentifier currentUser = WindowsIdentity.GetCurrent().User;
            if (currentUser == null)
                return Tuple.Create(false, "Unable to determine current Windows user SID.");
            
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "icacls.exe"),
                    Arguments = $"\"{normGameRoot}\" /grant \"*{currentUser.Value}:(OI)(CI)M\" /T /C /Q /L",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                        return Tuple.Create(false, "Failed to launch icacls.exe.");
                    proc.WaitForExit();
                    if (proc.ExitCode == 0)
                    {
                        App.Logger.Log($"Successfully grant {currentUser.Value} access to {normGameRoot}");
                        return Tuple.Create(true, "Folder permissions updated.");
                    }
                    return Tuple.Create(false, $"icacls.exe exited with code {proc.ExitCode}.");
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                App.Logger.LogWarning($"Folder permission UAC prompt was cancelled or timed out (0x{ex.HResult:X8}):\r\n{ex}");
                return Tuple.Create(false, "UAC prompt was cancelled or timed out. Please try again.");
            }
            catch (Exception ex)
            {
                ShowExceptionBoxOnUIThread(ex, "Failed to update folder permissions - Frosty Toolsuite");
                App.Logger.LogError($"Failed to update folder permissions (0x{ex.HResult:X8}):\r\n{ex}");
                return Tuple.Create(false, $"Failed to update folder permissions (0x{ex.HResult:X8}): {ex.Message}");
            }
        }

        private static bool TryRestartCurrentAppAsAdmin(out string errorMessage)
        {
            errorMessage = null;
            try
            {
                string exePath = Assembly.GetEntryAssembly()?.Location;
                if (string.IsNullOrEmpty(exePath))
                {
                    errorMessage = "Unable to locate current Frosty executable.";
                    return false;
                }

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = Path.GetDirectoryName(exePath),
                    UseShellExecute = true,
                    Verb = "runas"
                };

                Process proc = Process.Start(psi);
                if (proc == null)
                {
                    errorMessage = "Failed to restart Frosty as Administrator.";
                    return false;
                }

                if (Application.Current != null)
                    Application.Current.Dispatcher.BeginInvoke(new Action(() => Application.Current.Shutdown()));
                return true;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                App.Logger.LogWarning($"Restart as Administrator UAC prompt was cancelled or timed out (0x{ex.HResult:X8}):\r\n{ex}");
                errorMessage = "UAC prompt was cancelled or timed out. Please try again.";
                return false;
            }
            catch (Exception ex)
            {
                ShowExceptionBoxOnUIThread(ex, "Failed to restart as Administrator - Frosty Toolsuite");
                App.Logger.LogError($"Failed to restart as Administrator (0x{ex.HResult:X8}):\r\n{ex}");
                errorMessage = $"Failed to restart as Administrator (0x{ex.HResult:X8}): {ex.Message}";
                return false;
            }
        }

        private static ElevatedLinkSession TryStartElevatedHelper(string gameBasePath, CancellationToken cancelToken, out string errorMessage)
        {
            errorMessage = null;
            string helperPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FrostyModHelper.exe");
            if (!File.Exists(helperPath))
            {
                errorMessage = $"FrostyModHelper.exe not found at: {helperPath}";
                App.Logger.LogError(errorMessage);
                return null;
            }

            ElevatedLinkSession session = new ElevatedLinkSession();
            if (!session.Start(helperPath, gameBasePath, cancelToken, out errorMessage))
            {
                App.Logger.LogError(errorMessage ?? "Failed to start elevated FrostyModHelper.");
                session.Dispose();
                return null;
            }
            return session;
        }

        private bool ExecuteLinks(
            List<SymLinkStruct> cmdArgs,
            LinkMode mode,
            bool useJunctions,
            ElevatedLinkSession elevatedSession,
            CancellationToken cancelToken)
        {
            if (cmdArgs == null || cmdArgs.Count == 0 || mode == LinkMode.Skip)
                return true;

            foreach (SymLinkStruct arg in cmdArgs)
            {
                cancelToken.ThrowIfCancellationRequested();

                string normDest = NativeLink.NormalizePath(arg.dest);
                string normSrc = NativeLink.NormalizePath(arg.src);

                string parentDir = Path.GetDirectoryName(normDest);
                if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    Directory.CreateDirectory(parentDir);

                NativeLink.SafeDeleteFileIfExists(normDest);

                if (arg.isFolder && useJunctions)
                {
                    int err = CreateLinkEntry("JUNCTION", true, normDest, normSrc, elevatedSession);
                    if (err != NativeLink.ERROR_SUCCESS)
                        return HandleLinkExecutionFailure(err, mode, normDest, normSrc);
                    continue;
                }

                if (mode == LinkMode.HardLink)
                {
                    if (arg.isFolder)
                    {
                        if (Directory.Exists(normSrc))
                        {
                            // Pure Hard Link directory tree (zero reparse points)
                            foreach (string srcFile in Directory.EnumerateFiles(normSrc, "*", SearchOption.AllDirectories))
                            {
                                cancelToken.ThrowIfCancellationRequested();
                                string rel = srcFile.Substring(normSrc.Length).TrimStart('\\');
                                string fileDest = Path.Combine(normDest, rel);
                                string fileDestDir = Path.GetDirectoryName(fileDest);
                                if (!string.IsNullOrEmpty(fileDestDir) && !Directory.Exists(fileDestDir))
                                    Directory.CreateDirectory(fileDestDir);

                                NativeLink.SafeDeleteFileIfExists(fileDest);
                                int err = CreateLinkEntry("HARDLINK", false, fileDest, srcFile, elevatedSession);
                                if (err != NativeLink.ERROR_SUCCESS)
                                    return HandleLinkExecutionFailure(err, mode, fileDest, srcFile);
                            }
                        }
                    }
                    else if (File.Exists(normSrc))
                    {
                        int err = CreateLinkEntry("HARDLINK", false, normDest, normSrc, elevatedSession);
                        if (err != NativeLink.ERROR_SUCCESS)
                            return HandleLinkExecutionFailure(err, mode, normDest, normSrc);
                    }
                    continue;
                }

                // SymbolicLink (relative)
                string target = NativeLink.GetRelativePath(parentDir, normSrc);
                int symErr = CreateLinkEntry("SYMLINK", arg.isFolder, normDest, target, elevatedSession);
                if (symErr != NativeLink.ERROR_SUCCESS)
                    return HandleLinkExecutionFailure(symErr, mode, normDest, target);
            }

            // Validate created entries
            foreach (SymLinkStruct arg in cmdArgs)
            {
                string normDest = NativeLink.NormalizePath(arg.dest);
                string normSrc = NativeLink.NormalizePath(arg.src);

                bool srcExists = arg.isFolder ? Directory.Exists(normSrc) : File.Exists(normSrc);
                if (!srcExists)
                {
                    // Skip validation for non-existent dirs in Pure HardLink mode
                    if (mode == LinkMode.HardLink && !useJunctions && arg.isFolder)
                        continue;
                    if (!NativeLink.EntryExists(normDest))
                        return false;
                }
                else
                {
                    if ((arg.isFolder && !Directory.Exists(normDest)) || (!arg.isFolder && !File.Exists(normDest)))
                        return false;
                }
            }

            return true;
        }

        private static int CreateLinkEntry(string linkOp, bool isDir, string normDest, string target, ElevatedLinkSession elevatedSession)
        {
            if (elevatedSession != null && elevatedSession.IsElevated)
                return elevatedSession.CreateLink(linkOp, isDir, normDest, target);

            if (linkOp == "SYMLINK")
                return NativeLink.CreateSymbolicLink(normDest, target, isDir);
            if (linkOp == "JUNCTION")
                return NativeLink.CreateJunction(normDest, target);
            if (linkOp == "HARDLINK")
                return NativeLink.CreateHardLink(normDest, target);

            return NativeLink.ERROR_INVALID_PARAMETER;
        }

        private static bool HandleLinkExecutionFailure(int err, LinkMode mode, string dest, string src)
        {
            App.Logger.LogError($"Failed to create {mode} '{dest}' -> '{src}' (Win32 Error {err}).");

            if (err == NativeLink.ERROR_TOO_MANY_LINKS)
            {
                FrostyMessageBox.Show(
                    "Reached the file system's maximum hard link limit per file (Win32 Error 1142).\r\nPlease delete unused ModData or try switch File Link Type to Symbolic Link in Options.",
                    "Frosty Toolsuite");
            }
            return false;
        }

        private sealed class ElevatedLinkSession : IDisposable
        {
            private NamedPipeServerStream pipeServer;
            private Process helperProcess;
            private bool disposed;

            public bool IsElevated => pipeServer != null;

            public bool Start(string helperPath, string gameBasePath, CancellationToken cancelToken, out string errorMessage)
            {
                errorMessage = null;
                string pipeName = NativeLink.GenerateSecurePipeName();
                string normGameRoot = NativeLink.NormalizePath(gameBasePath).TrimEnd('\\');
                int currentPid = Process.GetCurrentProcess().Id;

                PipeSecurity pipeSecurity = new PipeSecurity();
                pipeSecurity.AddAccessRule(new PipeAccessRule(
                    new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                    PipeAccessRights.FullControl,
                    AccessControlType.Deny));

                SecurityIdentifier currentUser = WindowsIdentity.GetCurrent().User;
                if (currentUser != null)
                {
                    pipeSecurity.AddAccessRule(new PipeAccessRule(
                        currentUser,
                        PipeAccessRights.ReadWrite,
                        AccessControlType.Allow));
                }

                pipeSecurity.AddAccessRule(new PipeAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    PipeAccessRights.ReadWrite,
                    AccessControlType.Allow));

                pipeServer = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    4096,
                    4096,
                    pipeSecurity);

                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = helperPath,
                        Arguments = $"--pipe \"{pipeName}\" --pid {currentPid} --root \"{normGameRoot}\"",
                        UseShellExecute = true,
                        Verb = "runas"
                    };

                    helperProcess = Process.Start(psi);
                    if (helperProcess == null)
                    {
                        errorMessage = "Failed to start FrostyModHelper.";
                        return false;
                    }
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    App.Logger.LogWarning($"FrostyModHelper UAC prompt was cancelled or timed out (0x{ex.HResult:X8}):\r\n{ex}");
                    errorMessage = "UAC prompt was cancelled or timed out. Please try again.";
                    return false;
                }
                catch (Exception ex)
                {
                    ShowExceptionBoxOnUIThread(ex, "Failed to start FrostyModHelper - Frosty Toolsuite");
                    App.Logger.LogError($"Failed to start FrostyModHelper (0x{ex.HResult:X8}):\r\n{ex}");
                    errorMessage = $"Failed to start FrostyModHelper (0x{ex.HResult:X8}): {ex.Message}";
                    return false;
                }

                Task connectTask = pipeServer.WaitForConnectionAsync(cancelToken);
                Stopwatch sw = Stopwatch.StartNew();
                while (!connectTask.IsCompleted)
                {
                    if (cancelToken.IsCancellationRequested)
                    {
                        errorMessage = "Operation cancelled.";
                        return false;
                    }
                    if (helperProcess.HasExited)
                    {
                        errorMessage = $"FrostyModHelper exited unexpectedly (exit code {helperProcess.ExitCode}).";
                        return false;
                    }
                    if (sw.ElapsedMilliseconds > 30000)
                    {
                        errorMessage = "Timed out waiting for FrostyModHelper to connect.";
                        return false;
                    }
                    Thread.Sleep(25);
                }

                if (connectTask.IsFaulted || connectTask.IsCanceled || !pipeServer.IsConnected)
                {
                    errorMessage = "Failed to establish IPC connection with FrostyModHelper.";
                    return false;
                }

                // Mutual peer identity verification
                if (!NativeLink.TryGetPipeClientPid(pipeServer.SafePipeHandle, out uint clientPid) || clientPid != (uint)helperProcess.Id)
                {
                    errorMessage = "FrostyModHelper pipe identity check failed.";
                    return false;
                }

                App.Logger.Log("Successfully connected to FrostyModHelper (PID: {0}).", clientPid);
                
                return true;
            }

            public int CreateLink(string linkOp, bool isDir, string dest, string src)
            {
                if (pipeServer == null || !pipeServer.IsConnected)
                    return NativeLink.ERROR_ACCESS_DENIED;

                NativeLink.WritePipeFrame(pipeServer, "LINK", linkOp, isDir ? "1" : "0", dest, src);
                string[] reply = NativeLink.ReadPipeFrame(pipeServer);
                if (reply == null || reply.Length == 0)
                    return NativeLink.ERROR_ACCESS_DENIED;

                if (string.Equals(reply[0], "OK", StringComparison.Ordinal))
                    return NativeLink.ERROR_SUCCESS;

                if (reply.Length >= 2 && int.TryParse(reply[1], out int err))
                    return err;

                return NativeLink.ERROR_ACCESS_DENIED;
            }

            public void Dispose()
            {
                if (disposed)
                    return;
                disposed = true;

                try
                {
                    if (pipeServer != null && pipeServer.IsConnected)
                    {
                        NativeLink.WritePipeFrame(pipeServer, "QUIT");
                        NativeLink.ReadPipeFrame(pipeServer);
                    }
                }
                catch { }

                try { pipeServer?.Dispose(); } catch { }

                try
                {
                    if (helperProcess != null)
                    {
                        if (!helperProcess.HasExited)
                        {
                            if (!helperProcess.WaitForExit(2000))
                                helperProcess.Kill();
                        }
                        helperProcess.Dispose();
                    }
                }
                catch { }
            }
        }
    }
}
