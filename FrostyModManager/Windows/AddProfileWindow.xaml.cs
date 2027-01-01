using System.IO;
using System.Linq;
using System.Windows;
using Frosty.Controls;

namespace FrostyModManager
{
    /// <summary>
    /// Interaction logic for AddProfileWindow.xaml
    /// </summary>
    public partial class AddProfileWindow : FrostyDockableWindow
    {
        public string ProfileName { get; set; }

        public AddProfileWindow(string title = "Add Profile")
        {
            InitializeComponent();

            this.Title = title;

            Window mainWin = Application.Current.MainWindow;
            if (mainWin != null)
            {
                double x = mainWin.Left + (mainWin.Width / 2.0);
                double y = mainWin.Top + (mainWin.Height / 2.0);

                Left = x - (Width / 2.0);
                Top = y - (Height / 2.0);
            }

            profileNameTextBox.Focus();
        }

        private void cancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void addButton_Click(object sender, RoutedEventArgs e)
        {
            string name = profileNameTextBox.Text.Trim();
            if (string.IsNullOrEmpty(name))
            {
                FrostyMessageBox.Show("Profile name must not be empty", "Frosty Mod Manager");
                return;
            }

            string[] invalidChars = name
                .Intersect(Path.GetInvalidFileNameChars())
                .Select(c => char.IsControl(c) ? $"U+{(int)c:X4}" : c.ToString())
                .ToArray();
            if (invalidChars.Length > 0)
            {
                FrostyMessageBox.Show($"Profile name contains invalid characters: {string.Join(" ", invalidChars)}", "Frosty Mod Manager");
                return;
            }
            if (name.EndsWith("."))
            {
                FrostyMessageBox.Show("Profile name cannot end with dot \".\"", "Frosty Mod Manager");
                return;
            }

            ProfileName = name;
            DialogResult = true;
            Close();
        }
    }
}
