using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Frosty.Controls;
using Frosty.Core;
using Frosty.Core.Controls;
using Frosty.Core.Windows;
using Frosty.ModSupport;
using FrostyModHelper;
using FrostySdk;
using IWshRuntimeLibrary;

namespace FrostyModManager
{

    public class Pack
    {
        public string Name { get; set; }
        public string Path { get; set; }
    }

    /// <summary>
    /// Author: Stoichiom, Dyvinia
    /// Class <c>ManageModDataWindow</c> handles the logic for deleting specified ModData folders. 
    /// </summary>
    public partial class ManageModDataWindow : FrostyDockableWindow
    {
        public ManageModDataWindow()
        {
            InitializeComponent();

            // Draws the window in the center of the screen
            Owner = Application.Current.MainWindow;
            if (Owner != null)
            {
                double x = Owner.Left + (Owner.Width / 2.0);
                double y = Owner.Top + (Owner.Height / 2.0);

                Left = x - (Width / 2.0);
                Top = y - (MaxHeight / 2.0);
            }

            // Draws the user's ModData directory on modDataNameTextBox
            string modDataPath = getModDataPath();
            modDataNameTextBox.Text = modDataPath;

            // Done to avoid potential IO error on init
            if (!Directory.Exists(modDataPath))
                Directory.CreateDirectory(modDataPath);

            listPacks();
        }

        /// <summary>
        /// Method <c>getModDataPath</c> Returns the path to the ModData folder.
        /// </summary>
        private string getModDataPath()
        {
            return Config.Get<string>("GamePath", "", ConfigScope.Game, ProfilesLibrary.ProfileName) + "\\ModData";
        }

        /// <summary>
        /// Method <c>listPacks</c> lists the available packs in the ModData folder
        /// </summary>
        private void listPacks()
        {
            // Cleans out old items
            modDataList.Items.Clear();

            string modDataPath = getModDataPath();

            // Grabs the packs currently in the ModData folder.
            string[] modDataPacks = Directory.GetDirectories(modDataPath, "*", SearchOption.TopDirectoryOnly);

            // Adds them to the ComboBox in the window.
            foreach (string packNamePath in modDataPacks)
            {
                modDataList.Items.Add(new Pack { Name = Path.GetFileName(packNamePath), Path = packNamePath });
            }
        }

        /// <summary>
        /// Method <c>closeButton_Click</c> closes the window
        /// </summary>
        private void closeButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        /// <summary>
        /// Method <c>deleteModData_Click</c> Delete operation for the selected ModData pack folder
        /// </summary>
        private void deleteModData_Click(object sender, RoutedEventArgs e)
        {
            Pack selectedPack = ((Button)sender).DataContext as Pack;

            MessageBoxResult result = FrostyMessageBox.Show("Do you want to delete pack \"" + selectedPack.Name + "\"?", "Frosty Mod Manager", MessageBoxButton.YesNo);
            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    // .NET Framework 4.8 cannot delete a directory with Hard Links
                    NativeLink.SafeDeleteDirectory(selectedPack.Path);
                    listPacks();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    FrostyExceptionBox.Show(ex, "Error Deleting Pack - Frosty Mod Manager");
                    App.Logger.Log($"Error deleting Pack (0x{ex.HResult:X8}):\r\n{ex}");
                }
            }
        }

        /// <summary>
        /// Method <c>closeButton_Click</c> closes the window
        /// </summary>
        private void openModData_Click(object sender, RoutedEventArgs e)
        {
            Pack selectedPack = ((Button)sender).DataContext as Pack;
            Process.Start(selectedPack.Path);
        }

        /// <summary>
        /// Method <c>launchModData_Click</c> Attempts to launch game with existing ModData pack folder
        /// </summary>
        private void launchModData_Click(object sender, RoutedEventArgs e)
        {
            Enum.TryParse(Config.Get<string>("LaunchMode", "Auto", ConfigScope.Game), true, out GameLaunchMode launchMode);
            if (launchMode == GameLaunchMode.Skip)
            {
                FrostyMessageBox.Show("Launch Mode is currently set to \"Skip\".\r\nPlease select a launch mode in Options before launching.", "Frosty Mod Manager", MessageBoxButton.OK);
                return;
            }

            // setup ability to cancel the process
            CancellationTokenSource cancelToken = new CancellationTokenSource();

            Pack selectedPack = ((Button)sender).DataContext as Pack;
            string modDirName = "ModData\\" + selectedPack.Name;
            string modDataPath = getModDataPath() + $"\\{selectedPack.Name}\\";

            int retCode = 0;
            try
            {
                // run mod applying process
                FrostyTaskWindow.Show(this, "Launching", "", (task) =>
                {
                    App.Logger.Log("Launching");
                    try
                    {
                        foreach (var executionAction in App.PluginManager.ExecutionActions)
                            executionAction.PreLaunchAction(task.TaskLogger, PluginManagerType.ModManager, cancelToken.Token);

                        bool launched = GameLauncher.Launch(Config.Get<string>("GamePath", "", ConfigScope.Game, ProfilesLibrary.ProfileName) + "\\", modDirName, modDataPath, Config.Get<string>("CommandLineArgs", "", ConfigScope.Game), launchMode);
                        if (!launched)
                            retCode = -1;

                        foreach (var executionAction in App.PluginManager.ExecutionActions)
                            executionAction.PostLaunchAction(task.TaskLogger, PluginManagerType.ModManager, cancelToken.Token);

                        App.Logger.Log("Done");
                    }
                    catch (OperationCanceledException)
                    {
                        // process was cancelled
                        App.Logger.Log("Launch Cancelled");
                        retCode = -1;
                    }
                    catch (Exception ex)
                    {
                        if (Application.Current != null)
                            Application.Current.Dispatcher.Invoke(() => FrostyExceptionBox.Show(ex, "Error Launching Game - Frosty Mod Manager"));
                        App.Logger.Log($"Error Launching Game (0x{ex.HResult:X8}):\r\n{ex}");
                        retCode = -1;
                    }

                }, showCancelButton: true, cancelCallback: (task) => cancelToken.Cancel());
            }
            catch (OperationCanceledException)
            {
                // process was cancelled
                App.Logger.Log("Launch Cancelled");
                retCode = -1;
            }

            if (retCode != -1)
            {
                try
                {
                    this.Owner.WindowState = WindowState.Minimized;
                    foreach (Window window in this.OwnedWindows)
                    {
                        window.WindowState = WindowState.Minimized;
                    }
                }
                catch { }
                Close();
            }

        }

        /// <summary>
        /// Method <c>createShortcutToModData_Click</c> Attempts to create shortcut to launch game with ModData
        /// </summary>
        private void createShortcutToModData_Click(object sender, RoutedEventArgs e)
        {
            Enum.TryParse(Config.Get<string>("LaunchMode", "Auto", ConfigScope.Game), true, out GameLaunchMode launchMode);
            if (launchMode == GameLaunchMode.Skip)
            {
                FrostyMessageBox.Show("Launch Mode is currently set to \"Skip\".\r\nPlease select a launch mode in Options before creating a shortcut.", "Frosty Mod Manager", MessageBoxButton.OK);
                return;
            }

            Pack selectedPack = ((Button)sender).DataContext as Pack;
            string basePath = Config.Get<string>("GamePath", "", ConfigScope.Game, ProfilesLibrary.ProfileName) + '\\';
            string modDirName = "ModData\\" + selectedPack.Name;
            string modDataPath = getModDataPath() + $"\\{selectedPack.Name}\\";
            string additionalArgs = Config.Get<string>("CommandLineArgs", "", ConfigScope.Game);

            GameLaunchMode effectiveMode = GameLauncher.ResolveEffectiveLaunchMode(basePath, launchMode);
            string steamAppIdPath = $"{basePath}steam_appid.txt";
            if (effectiveMode == GameLaunchMode.Steam)
            {
                if (!System.IO.File.Exists(steamAppIdPath))
                {
                    FrostyMessageBox.Show("Unable to create a Steam shortcut because steam_appid.txt was not found in the game directory.\r\nPlease select another Launch Mode in Options.", "Frosty Mod Manager", MessageBoxButton.OK);
                    return;
                }

                FrostySaveFileDialog dialog = new FrostySaveFileDialog("Create Shortcut", "Steam Shortcut|*.url", "Shortcut", $"{ProfilesLibrary.DisplayName}_{selectedPack.Name}")
                {
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
                };

                if (dialog.ShowDialog())
                {
                    try
                    {
                        string steamAppId = System.IO.File.ReadAllLines(steamAppIdPath).First();
                        string arguments = $"-dataPath \"{modDirName.Replace('\\', '/')}\" {additionalArgs}".Trim();
                        string url = Uri.EscapeDataString(arguments);
                        App.Logger.Log($"Launch: {arguments}");
                        App.Logger.Log($"Encoded: {url}");
                        using (StreamWriter writer = new StreamWriter(dialog.FileName))
                        {
                            writer.WriteLine("Prop3=19,0");
                            writer.WriteLine("[InternetShortcut]");
                            writer.WriteLine("IDList=");
                            writer.WriteLine("IconIndex=0");
                            writer.WriteLine($"URL=steam://run/{steamAppId}//{url}/");
                            writer.WriteLine($"IconFile={basePath + ProfilesLibrary.ProfileName}.exe");

                            App.Logger.Log($"Steam shortcut write to: {dialog.FileName}");
                        }
                    }
                    catch (Exception ex)
                    {
                        if (System.IO.File.Exists(dialog.FileName))
                        {
                            System.IO.File.Delete(dialog.FileName);
                        }
                        FrostyExceptionBox.Show(ex, "Create Shortcut failed");
                    }
                }
            }
            else
            {
                FrostySaveFileDialog dialog = new FrostySaveFileDialog("Create Shortcut", "Shortcut|*.lnk", "Shortcut", $"{ProfilesLibrary.DisplayName.Replace("™", "")}_{selectedPack.Name}")
                {
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
                };

                if (dialog.ShowDialog())
                {
                    try
                    {
                        WshShell shell = new WshShell();
                        IWshShortcut shortcut = shell.CreateShortcut(dialog.FileName.Replace("™", "")) as IWshShortcut;
                        shortcut.TargetPath = $"{basePath + ProfilesLibrary.ProfileName}.exe";
                        shortcut.Arguments = $"-dataPath \"{modDataPath.Trim('\\')}\" {additionalArgs}";
                        shortcut.Save();

                        App.Logger.Log($"Shortcut write to: {dialog.FileName}");
                    }
                    catch (Exception ex)
                    {
                        if (System.IO.File.Exists(dialog.FileName))
                        {
                            System.IO.File.Delete(dialog.FileName);
                        }
                        FrostyExceptionBox.Show(ex, "Create Shortcut failed");
                    }
                }
            }
        }
    }
}