using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using Frosty.Controls;
using Frosty.Core.Controls;

namespace Frosty.Core.Windows
{
    public enum LinkPermissionFailureKind
    {
        PrivilegeNotHeld, // Cannot create symlink
        AccessDenied // Cannot write file
    }

    public enum LinkPermissionAction
    {
        Cancel,
        ContinueWithoutElevation,
        AlwaysElevate,
        SwitchedToHardLink,
        RestartAsAdmin
    }

    public partial class LinkPermissionWindow : FrostyDockableWindow
    {
        private readonly Func<Tuple<bool, string>> grantAccessCallback;
        private readonly Func<Tuple<bool, string>> testCallback;

        public LinkPermissionWindow(
            LinkPermissionFailureKind failureKind,
            string initialStatusMessage,
            string gamePath,
            Func<Tuple<bool, string>> inTestCallback,
            Func<Tuple<bool, string>> inGrantAccessCallback)
        {
            InitializeComponent();

            testCallback = inTestCallback;
            grantAccessCallback = inGrantAccessCallback;

            bool isPrivilegeMissing = failureKind == LinkPermissionFailureKind.PrivilegeNotHeld;
            HeaderTextBlock.Text = isPrivilegeMissing
                ? "File Linking Permission Needed"
                : "Game Folder Access Needed";
            SubtitleTextBlock.Text = isPrivilegeMissing
                ? "Frosty needs extra permission to create symbolic links. Choose one option below to continue."
                : "Frosty needs extra permission to write in this game folder. Choose one option below to continue.";

            DeveloperModeRow.Visibility = isPrivilegeMissing ? Visibility.Visible : Visibility.Collapsed;
            SwitchHardLinkRow.Visibility = isPrivilegeMissing ? Visibility.Visible : Visibility.Collapsed;
            ElevateRow.Visibility = isPrivilegeMissing ? Visibility.Visible : Visibility.Collapsed;

            bool isAccessDenied = failureKind == LinkPermissionFailureKind.AccessDenied;
            EscalatePrivilegeRow.Visibility = isAccessDenied ? Visibility.Visible : Visibility.Collapsed;
            MoveGameRow.Visibility = isAccessDenied ? Visibility.Visible : Visibility.Collapsed;

            if (isAccessDenied && !string.IsNullOrEmpty(gamePath))
                EscalatePrivilegeTextBlock.Text = $"Grant current user write access to \"{gamePath}\".";

            EscalatePrivilegeButton.IsEnabled = grantAccessCallback != null;
            AlwaysElevateCheckBox.IsChecked = Config.Get<bool>("AlwaysRequestAdminForLinks", false);
            StatusTextBlock.Text = initialStatusMessage ?? string.Empty;
        }

        public LinkPermissionAction SelectedAction { get; private set; } = LinkPermissionAction.Cancel;

        public static LinkPermissionAction ShowOnUIThread(
            LinkPermissionFailureKind failureKind,
            string initialStatusMessage,
            string gamePath,
            Func<Tuple<bool, string>> testCallback,
            Func<Tuple<bool, string>> grantAccessCallback)
        {
            LinkPermissionAction action = LinkPermissionAction.Cancel;

            void ShowAction()
            {
                LinkPermissionWindow win = new LinkPermissionWindow(failureKind, initialStatusMessage,
                    gamePath, testCallback, grantAccessCallback);

                Window owner = Application.Current?.Windows
                    .OfType<Window>()
                    .LastOrDefault(w => w.IsVisible && w != win)
                    ?? Application.Current?.MainWindow;

                if (owner != null && owner.IsVisible)
                {
                    win.Owner = owner;
                    win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
                else
                {
                    win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                }

                win.ShowDialog();
                action = win.SelectedAction;
            }

            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA && Application.Current != null)
                Application.Current.Dispatcher.Invoke(ShowAction);
            else
                ShowAction();

            return action;
        }

        private void TryContinue()
        {
            if (testCallback == null)
            {
                SelectedAction = LinkPermissionAction.ContinueWithoutElevation;
                Close();
                return;
            }

            Tuple<bool, string> test = testCallback();
            if (test == null || test.Item1)
            {
                SelectedAction = LinkPermissionAction.ContinueWithoutElevation;
                Close();
            }
            else
            {
                StatusTextBlock.Text = test.Item2 ?? "Permission test failed.";
            }
        }

        private void openDevSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:developers") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                FrostyExceptionBox.Show(ex, "Could not open Windows Settings - Frosty Toolsuite");
                App.Logger.Log($"Could not open Windows Settings (0x{ex.HResult:X8}):\r\n{ex}");
                StatusTextBlock.Text = $"Could not open Windows Settings (0x{ex.HResult:X8}): {ex.Message}";
            }
        }

        private void switchHardLinkButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = LinkPermissionAction.SwitchedToHardLink;
            Close();
        }

        private void escalatePrivilegeButton_Click(object sender, RoutedEventArgs e)
        {
            if (grantAccessCallback == null)
                return;

            Tuple<bool, string> grantResult = grantAccessCallback();
            if (grantResult != null && grantResult.Item1)
                TryContinue();
            else
                StatusTextBlock.Text = grantResult?.Item2 ?? "Failed to update folder permissions.";
        }

        private void restartAdminButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = LinkPermissionAction.RestartAsAdmin;
            Close();
        }

        private void alwaysElevateCheckBox_Click(object sender, RoutedEventArgs e)
        {
            Config.Add("AlwaysRequestAdminForLinks", AlwaysElevateCheckBox.IsChecked == true);
            Config.Save();
        }

        private void elevateContinueButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = LinkPermissionAction.AlwaysElevate;
            Close();
        }

        private void tryAgainButton_Click(object sender, RoutedEventArgs e)
        {
            TryContinue();
        }

        private void cancelButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = LinkPermissionAction.Cancel;
            Close();
        }
    }
}