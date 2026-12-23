using Frosty.Controls;
using Frosty.Core.Sdk;
using Frosty.Core.IO;
using FrostySdk;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Frosty.Core.Windows
{
    public enum SdkUpdateTaskState
    {
        Inactive,
        Active,
        CompletedSuccessful,
        CompletedFail
    }

    public class SdkUpdateTask : INotifyPropertyChanged
    {
        public delegate bool TaskDelegate(SdkUpdateTask task, object state);

        public string DisplayName { get => displayName; set { displayName = value; NotifyPropertyChanged(); } }
        public SdkUpdateTaskState State { get => state; set { state = value; NotifyPropertyChanged(); } }
        public string StatusMessage { get => statusMessage; set { statusMessage = value; NotifyPropertyChanged(); } }
        public string FailMessage { get => failMessage; set { failMessage = value; NotifyPropertyChanged(); } }
        public CancellationToken CancelToken { get => token; set => token = value; }
        public TaskDelegate Task { get; set; }

        private string displayName;
        private SdkUpdateTaskState state;
        private string statusMessage;
        private string failMessage;
        private CancellationToken token;

        public SdkUpdateTask()
        {
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void NotifyPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class SdkUpdateState
    {
        public Process Process;
        public long TypeInfoOffset;
        public ClassesSdkCreator Creator;
    }

    /// <summary>
    /// Interaction logic for SdkUpdateWindow.xaml
    /// </summary>
    public partial class SdkUpdateWindow : FrostyDockableWindow
    {
        public string ProfileName => ProfilesLibrary.DisplayName;
        private SdkUpdateTask failedTask = null;
        private CancellationTokenSource cts;

        public SdkUpdateWindow(Window owner)
        {
            InitializeComponent();
            Owner = owner;
        }

        private async void NextButton_Click(object sender, RoutedEventArgs e)
        {
            pageOne.Visibility = Visibility.Collapsed;
            pageTwo.Visibility = Visibility.Visible;

            cts = new CancellationTokenSource();
            CancellationToken token = cts.Token;
            
            // tasks to execute async
            List<SdkUpdateTask> tasks = new List<SdkUpdateTask>()
            {
                new SdkUpdateTask() { DisplayName = "Waiting for process to become active", Task = OnDetectRunningProcess, CancelToken = token },
                new SdkUpdateTask() { DisplayName = "Scanning for type info offset", Task = OnFindTypeInfoOffset, CancelToken = token },
                new SdkUpdateTask() { DisplayName = "Dumping types from memory", Task = OnGatherTypesFromMemory, CancelToken = token },
                new SdkUpdateTask() { DisplayName = "Cross referencing assets", Task = OnCrossReferenceAssets, CancelToken = token },
                new SdkUpdateTask() { DisplayName = "Creating SDK", Task = OnCreateSdk }
            };
            tasksListBox.ItemsSource = tasks;

            SdkUpdateState state = new SdkUpdateState();

            try
            {
                foreach (var task in tasks)
                {
                    token.ThrowIfCancellationRequested();
                    // set current task to active and execute
                    task.State = SdkUpdateTaskState.Active;
                    await Task.Run(() => { task.Task(task, state); }, token);

                    if (task.State == SdkUpdateTaskState.CompletedFail)
                    {
                        failedTask = task;
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            successMessage.Visibility = (failedTask == null) ? Visibility.Visible : Visibility.Collapsed;
            failMessage.Text = (failedTask != null) ? failedTask.FailMessage : "";
            finishButton.IsEnabled = true;
        }

        private void FinishButton_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
            DialogResult = true;
            Close();
        }

        /// <summary>
        /// Waits for the game process to become active before completing
        /// </summary>
        private bool OnDetectRunningProcess(SdkUpdateTask task, object state)
        {
            Process foundProcess = null;
            SdkUpdateState updateState = state as SdkUpdateState;

            while (true)
            {
                task.CancelToken.ThrowIfCancellationRequested();
                foreach (var process in Process.GetProcesses())
                {
                    task.CancelToken.ThrowIfCancellationRequested();
                    try
                    {
                        string processFilename = process.MainModule?.ModuleName;
                        if (string.IsNullOrEmpty(processFilename))
                            continue;
                        
                        task.CancelToken.ThrowIfCancellationRequested();

                        FileInfo fi = new FileInfo(processFilename);
                        if (fi.Name.IndexOf(ProfilesLibrary.ProfileName, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            foundProcess = process;
                            break;
                        }
                        task.CancelToken.ThrowIfCancellationRequested();
                    }
                    catch (Exception)
                    {
                        if (process.ProcessName.IndexOf(ProfilesLibrary.ProfileName, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            task.FailMessage = string.Format("Unable to access the specified process");
                            task.StatusMessage = process.ProcessName;
                            task.State = SdkUpdateTaskState.CompletedFail;
                            return false;
                        }
                    }
                }

                if (foundProcess != null)
                {
                    task.CancelToken.ThrowIfCancellationRequested();
                    while (foundProcess.MainWindowHandle == IntPtr.Zero)
                    {
                        task.CancelToken.ThrowIfCancellationRequested();
                        System.Threading.Thread.Sleep(TimeSpan.FromSeconds(1));
                    }

                    updateState.Process = foundProcess;
                    task.StatusMessage = foundProcess.ProcessName;
                    break;
                }
            }

            task.State = SdkUpdateTaskState.CompletedSuccessful;
            return true;
        }

        /// <summary>
        /// Locates the offset to the first type info object in the active games memory
        /// </summary>
        private bool OnFindTypeInfoOffset(SdkUpdateTask task, object state)
        {
            task.CancelToken.ThrowIfCancellationRequested();
            SdkUpdateState updateState = state as SdkUpdateState;
            if (updateState?.Process.MainModule == null)
            {
                task.State = SdkUpdateTaskState.CompletedFail;
                return false;
            }
            long startAddress = updateState.Process.MainModule.BaseAddress.ToInt64();
            
            task.CancelToken.ThrowIfCancellationRequested();
            MemoryReader reader = new MemoryReader(updateState.Process, startAddress);


            string[] patterns = new string[]
            {
                "488b05???????? 48894108 48890d???????? 48???? C3",
                "488b05???????? 48894108 48890d????????",
                "488b05???????? 488905???????? 488d05???????? 488905???????? E9"
            };

            IList<long> offsets = null;
            foreach (var pattern in patterns)
            {
                task.CancelToken.ThrowIfCancellationRequested();
                reader.Position = startAddress;
                offsets = reader.scan(pattern);
                if (offsets.Count != 0)
                    break;
            }

            if (offsets?.Count == 0 || offsets == null)
            {
                task.State = SdkUpdateTaskState.CompletedFail;
                task.FailMessage = "Unable to find the first type info offset";
                return false;
            }

            task.CancelToken.ThrowIfCancellationRequested();
            
            reader.Position = offsets[0] + 3;
            int newValue = reader.ReadInt();
            reader.Position = offsets[0] + 3 + newValue + 4;
            updateState.TypeInfoOffset = reader.ReadLong();

            task.CancelToken.ThrowIfCancellationRequested();
            
            task.State = SdkUpdateTaskState.CompletedSuccessful;
            task.StatusMessage = $"0x{updateState.TypeInfoOffset:X8}";
            return true;
        }

        /// <summary>
        /// Gathers all type info objects from the active games memory
        /// </summary>
        private bool OnGatherTypesFromMemory(SdkUpdateTask task, object state)
        {
            task.CancelToken.ThrowIfCancellationRequested();
            SdkUpdateState updateState = state as SdkUpdateState;

            task.CancelToken.ThrowIfCancellationRequested();
            updateState.Creator = new ClassesSdkCreator(updateState);
            task.CancelToken.ThrowIfCancellationRequested();
            bool retCode = updateState.Creator.GatherTypeInfos(task);

            task.State = retCode ? SdkUpdateTaskState.CompletedSuccessful : SdkUpdateTaskState.CompletedFail;
            return retCode;
        }

        /// <summary>
        /// Uses the games assets to determine the final set of classes for the SDK
        /// </summary>
        private bool OnCrossReferenceAssets(SdkUpdateTask task, object state)
        {
            task.CancelToken.ThrowIfCancellationRequested();
            SdkUpdateState updateState = state as SdkUpdateState;
            bool retCode = updateState.Creator.CrossReferenceAssets(task);

            task.State = (retCode) ? SdkUpdateTaskState.CompletedSuccessful : SdkUpdateTaskState.CompletedFail;
            return retCode;
        }

        /// <summary>
        /// Produces the final Profile SDK DLL
        /// </summary>
        private bool OnCreateSdk(SdkUpdateTask task, object state)
        {
            Dispatcher.Invoke(() =>
            {
                cancelButton.IsEnabled = false;
            });
            SdkUpdateState updateState = state as SdkUpdateState;
            bool retCode = updateState.Creator.CreateSDK();

            task.State = retCode ? SdkUpdateTaskState.CompletedSuccessful : SdkUpdateTaskState.CompletedFail;
            return retCode;
        }

        private void QuitButton_OnClick(object sender, RoutedEventArgs e)
        {
            cts?.Cancel();
            App.Logger.LogWarning($"Profile SDK update cancelled/skipped. Current version {TypeLibrary.GetSdkVersion()}, target version {App.FileSystem.Head}.");
            DialogResult = false;
            Close();
        }
    }
}
