using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;

namespace FrostyModHelper
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args == null || args.Length == 0)
                return 1;

            try
            {
                var mode = args[0];
                if (string.Equals(mode, "--pipe", StringComparison.OrdinalIgnoreCase))
                    return RunPipeMode(args);

                return 2;
            }
            catch
            {
                return 99;
            }
        }

        private static int RunPipeMode(string[] args)
        {
            string pipeName = null;
            uint parentPid = 0;
            string gameRoot = null;

            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], "--pipe", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    pipeName = args[++i];
                else if (string.Equals(args[i], "--pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    uint.TryParse(args[++i], out parentPid);
                else if (string.Equals(args[i], "--root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    gameRoot = args[++i];

            if (string.IsNullOrEmpty(pipeName) || parentPid == 0 || !NativeLink.IsSafeGameDirectory(gameRoot))
                return 10;

            var normRoot = NativeLink.NormalizePath(gameRoot).TrimEnd('\\');
            var normModDataRoot = Path.Combine(normRoot, "ModData");

            using (var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None))
            {
                pipe.Connect(10000);

                // Verify the pipe server PID matches the launching parent PID
                if (!NativeLink.TryGetPipeServerPid(pipe.SafePipeHandle, out var serverPid) || serverPid != parentPid)
                    return 12;

                // Watch parent process exit so helper never leaks if parent crashes
                var cts = new CancellationTokenSource();
                var watchdog = new Thread(() => WatchParentProcess(parentPid, pipe, cts.Token))
                {
                    IsBackground = true
                };
                watchdog.Start();

                try
                {
                    while (pipe.IsConnected)
                    {
                        var fields = NativeLink.ReadPipeFrame(pipe);
                        if (fields == null || fields.Length == 0)
                            break;

                        var cmd = fields[0];
                        if (string.Equals(cmd, "QUIT", StringComparison.Ordinal))
                        {
                            NativeLink.WritePipeFrame(pipe, "OK");
                            break;
                        }

                        if (string.Equals(cmd, "LINK", StringComparison.Ordinal) && fields.Length == 5)
                        {
                            var linkOp = fields[1];
                            var isDir = fields[2] == "1";
                            var dest = fields[3];
                            var src = fields[4];

                            var err = HandleLinkCommand(linkOp, isDir, dest, src, normRoot, normModDataRoot,
                                out var errMsg);
                            if (err == NativeLink.ERROR_SUCCESS)
                                NativeLink.WritePipeFrame(pipe, "OK");
                            else
                                NativeLink.WritePipeFrame(pipe, "ERR", err.ToString(), errMsg ?? "");
                        }
                        else
                        {
                            NativeLink.WritePipeFrame(pipe, "ERR", NativeLink.ERROR_INVALID_PARAMETER.ToString(),
                                "Unknown or malformed command.");
                        }
                    }
                }
                finally
                {
                    cts.Cancel();
                }
            }

            return 0;
        }

        private static int HandleLinkCommand(string linkOp, bool isDir, string dest, string src, string normRoot,
            string normModDataRoot, out string errorMessage)
        {
            errorMessage = null;

            if (string.IsNullOrEmpty(dest) || string.IsNullOrEmpty(src))
            {
                errorMessage = "Empty path.";
                return NativeLink.ERROR_INVALID_PARAMETER;
            }

            string normDest;
            try
            {
                normDest = NativeLink.NormalizePath(dest);
            }
            catch
            {
                errorMessage = "Invalid destination path.";
                return NativeLink.ERROR_INVALID_PARAMETER;
            }

            // Destination must strictly stay inside <gameRoot>\ModData\
            if (!NativeLink.IsPathUnderDirectory(normDest, normModDataRoot))
            {
                errorMessage = "Destination escapes ModData folder.";
                return NativeLink.ERROR_ACCESS_DENIED;
            }

            // Resolve source (handle relative targets for SymbolicLink) and verify it stays inside <gameRoot>\
            string resolvedSrc;
            try
            {
                var srcClean = src.Replace('/', '\\');
                if (Path.IsPathRooted(srcClean))
                    resolvedSrc = NativeLink.NormalizePath(srcClean);
                else
                    resolvedSrc = NativeLink.NormalizePath(Path.Combine(Path.GetDirectoryName(normDest), srcClean));
            }
            catch
            {
                errorMessage = "Invalid source path.";
                return NativeLink.ERROR_INVALID_PARAMETER;
            }

            if (!NativeLink.IsPathUnderDirectory(resolvedSrc, normRoot))
            {
                errorMessage = "Source escapes game directory.";
                return NativeLink.ERROR_ACCESS_DENIED;
            }

            try
            {
                var parentDir = Path.GetDirectoryName(normDest);
                if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    Directory.CreateDirectory(parentDir);

                NativeLink.SafeDeleteFileIfExists(normDest);

                if (string.Equals(linkOp, "SYMLINK", StringComparison.Ordinal))
                {
                    var err = NativeLink.CreateSymbolicLink(normDest, src, isDir);
                    if (err != NativeLink.ERROR_SUCCESS)
                        errorMessage = $"CreateSymbolicLink failed with Win32 Error {err}";
                    return err;
                }

                if (string.Equals(linkOp, "JUNCTION", StringComparison.Ordinal))
                {
                    if (!isDir)
                    {
                        errorMessage = "Junction requires directory target.";
                        return NativeLink.ERROR_INVALID_PARAMETER;
                    }

                    var err = NativeLink.CreateJunction(normDest, resolvedSrc);
                    if (err != NativeLink.ERROR_SUCCESS)
                        errorMessage = $"CreateJunction failed with Win32 Error {err}";
                    return err;
                }

                if (string.Equals(linkOp, "HARDLINK", StringComparison.Ordinal))
                {
                    if (isDir)
                    {
                        errorMessage = "Hard link requires file target.";
                        return NativeLink.ERROR_INVALID_PARAMETER;
                    }

                    var err = NativeLink.CreateHardLink(normDest, resolvedSrc);
                    if (err != NativeLink.ERROR_SUCCESS)
                        errorMessage = $"CreateHardLink failed with Win32 Error {err}";
                    return err;
                }

                errorMessage = "Unsupported link operation";
                return NativeLink.ERROR_INVALID_PARAMETER;
            }
            catch (Exception ex)
            {
                errorMessage = $"0x{ex.HResult:X8}: {ex}";
                return NativeLink.ERROR_ACCESS_DENIED;
            }
        }

        private static void WatchParentProcess(uint parentPid, NamedPipeClientStream pipe, CancellationToken token)
        {
            try
            {
                using (var parent = Process.GetProcessById((int)parentPid))
                {
                    while (!token.IsCancellationRequested)
                        if (parent.WaitForExit(500))
                        {
                            try
                            {
                                pipe.Dispose();
                            }
                            catch
                            {
                            }

                            Environment.Exit(0);
                        }
                }
            }
            catch
            {
                try
                {
                    pipe.Dispose();
                }
                catch
                {
                }

                Environment.Exit(0);
            }
        }
    }
}