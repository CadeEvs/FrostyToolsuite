using Frosty.Controls;
using Frosty.Core;
using FrostySdk;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Frosty.ModSupport
{
    public enum GameLaunchMode
    {
        Auto,
        Direct,
        Steam,
        Skip
    }

    public static class GameLauncher
    {
        public static GameLaunchMode ResolveEffectiveLaunchMode(string basePath, GameLaunchMode configuredMode)
        {
            if (configuredMode == GameLaunchMode.Auto)
            {
                string steamAppIdPath = $"{basePath}steam_appid.txt";
                return File.Exists(steamAppIdPath) ? GameLaunchMode.Steam : GameLaunchMode.Direct;
            }
            return configuredMode;
        }

        /// <returns>True if a launch was initiated, false if LaunchMode is Skip or launch could not proceed</returns>
        public static bool Launch(string basePath, string modDirName, string modDataPath, string additionalArgs, GameLaunchMode? overrideMode = null)
        {
            if (!overrideMode.HasValue)
            {
                Enum.TryParse(Config.Get<string>("LaunchMode", "Auto", ConfigScope.Game), true, out GameLaunchMode launchMode);
                overrideMode = launchMode;
            }
            GameLaunchMode configured = overrideMode ?? GameLaunchMode.Auto;
            
            if (configured == GameLaunchMode.Skip)
            {
                App.Logger.Log("Skipping game launch.");
                return false;
            }

            GameLaunchMode effective = ResolveEffectiveLaunchMode(basePath, configured);
            if (configured == GameLaunchMode.Auto)
            {
                App.Logger.Log($"Launch Mode Auto resolved to: {effective}");
            }

            if (effective == GameLaunchMode.Steam)
            {
                string steamAppIdPath = $"{basePath}steam_appid.txt";
                if (!File.Exists(steamAppIdPath))
                {
                    FrostyMessageBox.Show(
                        "Unable to launch via Steam because steam_appid.txt was not found in the game directory.\r\nPlease choose another Launch Mode in Options.",
                        "Frosty Toolsuite");
                    return false;
                }

                string steamAppId = File.ReadAllLines(steamAppIdPath).First().Trim();
                string arguments = $"-dataPath \"{modDirName.Replace('\\', '/')}\" {additionalArgs}".Trim();
                string url = Uri.EscapeDataString(arguments);
                App.Logger.Log($"Launch Mode Steam: {arguments}");
                App.Logger.Log($"Encoded: {url}");
                Process.Start($"steam://run/{steamAppId}//{url}/");
                return true;
            }

            string directArgs = $"-dataPath \"{modDataPath.Trim('\\')}\" {additionalArgs}".Trim();
            App.Logger.Log($"Launch Mode Direct: {directArgs}");
            FrostyModExecutor.ExecuteProcess($"{basePath + ProfilesLibrary.ProfileName}.exe", directArgs);
            return true;
        }
    }
}
