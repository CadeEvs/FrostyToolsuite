using Frosty.Controls;
using System.Windows.Media.Imaging;
using System.IO;
using Frosty.Core;
using Frosty.Core.Mod;
using System.Collections.Generic;
using Frosty.Core.Controls;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json;
using Frosty.Core.Windows;
using System;
using System.Linq;

namespace FrostyModManager.Windows
{
    /// <summary>
    /// Interaction logic for ModSettingsWindow.xaml
    /// </summary>
    public partial class CollectionSettingsWindow : FrostyDockableWindow
    {
        private static readonly string[] ApprovedDomains = { "nexusmods.com", "moddb.com" };

        private List<FrostyAppliedMod> availableMods;

        private List<FrostyMod> appliedMods = new List<FrostyMod>();

        private List<string> categories = new List<string>()
        {
            "Custom",
            "Audio",
            "Cosmetic",
            "Gameplay",
            "Graphic",
            "Map",
            "User Interface"
        };

        public CollectionSettingsWindow(List<FrostyAppliedMod> mods)
        {
            InitializeComponent();

            availableMods = mods;

            Loaded += ModSettingsWindow_Loaded;
        }

        private void ModSettingsWindow_Loaded(object sender, System.Windows.RoutedEventArgs e)
        {
            modCategoryComboBox.ItemsSource = categories;

            if (modCategoryComboBox.SelectedIndex == 0)
            {
                modCategoryTextBox.IsEnabled = true;
            }
            else if (modCategoryComboBox.SelectedIndex < 0)
                modCategoryComboBox.SelectedIndex = 0;
            else
            {
                modCategoryTextBox.Text = categories[0];
                modCategoryTextBox.IsEnabled = false;
            }
        }

        private void cancelButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void saveButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(modTitleTextBox.Text) ||
                string.IsNullOrWhiteSpace(modAuthorTextBox.Text) ||
                string.IsNullOrWhiteSpace(modCategoryTextBox.Text) ||
                string.IsNullOrWhiteSpace(modVersionTextBox.Text))
            {
                FrostyMessageBox.Show("Title, Author, Category and Version are mandatory fields",
                    "Frosty Mod Manager");
                return;
            }
            string linkError = ValidateLink(modLinkTextBox.Text, out string normalizedLink);
            if (linkError != null)
            {
                FrostyMessageBox.Show(linkError, "Frosty Mod Manager");
                return;
            }

            appliedMods.Clear();
            HashSet<string> addedMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < availableMods.Count; i++)
            {
                if (!availableMods[i].IsFound || !availableMods[i].IsEnabled)
                    continue;

                if (availableMods[i].Mod is FrostyModCollection)
                {
                    FrostyMessageBox.Show(
                        "Collections cannot contain another mod collection. Please disable or remove any collections from the pack before exporting.",
                        "Frosty Mod Manager");
                    return;
                }

                if (availableMods[i].Mod is FrostyMod fmod && addedMods.Add(fmod.Filename))
                {
                    appliedMods.Add(fmod);
                }
            }

            CollectionManifest details = new CollectionManifest()
            {
                title = modTitleTextBox.Text,
                author = modAuthorTextBox.Text,
                category = modCategoryTextBox.Text,
                version = modVersionTextBox.Text,
                description = modDescriptionTextBox.Text,
                link = normalizedLink
            };


            FrostySaveFileDialog sfd = new FrostySaveFileDialog("Export Collection", "*.zip (Zip File) |*.zip", "");
            if (sfd.ShowDialog())
            {
                byte[] iconData = iconImageButton.GetImage();
                List<byte[]> screenshotData = new List<byte[]>
                {
                    ssImageButton1.GetImage(),
                    ssImageButton2.GetImage(),
                    ssImageButton3.GetImage(),
                    ssImageButton4.GetImage()
                };

                Exception ex = null;
                FrostyTaskWindow.Show(this, "Exporting Collection", "", task =>
                {
                    try
                    {
                        if (File.Exists(sfd.FileName))
                            File.Delete(sfd.FileName);

                        using (ZipArchive archive = ZipFile.Open(sfd.FileName, ZipArchiveMode.Create))
                        {
                            FrostyModCollection collection = new FrostyModCollection(details, appliedMods);
                            collection.ModDetails.SetIcon(iconData);

                            foreach (byte[] screenshot in screenshotData)
                            {
                                if (screenshot != null)
                                    collection.ModDetails.AddScreenshot(screenshot);
                            }

                            ZipArchiveEntry manifestEntry = archive.CreateEntry(collection.Filename);
                            using (Stream stream = manifestEntry.Open())
                            {
                                byte[] buffer = collection.WriteCollection();

                                stream.Write(buffer, 0, buffer.Length);
                            }

                            HashSet<string> addedEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            foreach (FrostyMod mod in appliedMods)
                            {
                                if (addedEntries.Add(mod.Filename))
                                    archive.CreateEntryFromFile(mod.Path, mod.Filename);
                                if (!mod.NewFormat)
                                {
                                    foreach (string archivePath in Directory.GetFiles(
                                                 Path.GetDirectoryName(Path.GetFullPath(mod.Path))
                                                 ?? throw new DirectoryNotFoundException($"Could not determine directory for legacy mod \"{mod.Filename}\"."),
                                                 Path.GetFileNameWithoutExtension(mod.Filename) + "_*.archive"))
                                    {
                                        string archiveName = Path.GetFileName(archivePath);
                                        if (addedEntries.Add(archiveName))
                                            archive.CreateEntryFromFile(archivePath, archiveName);
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception exportEx)
                    {
                        ex = exportEx;
                        if (File.Exists(sfd.FileName))
                            File.Delete(sfd.FileName);
                        App.Logger.LogError("Failed to export collection{0}{1}", Environment.NewLine, exportEx);
                    }
                });

                if (ex != null)
                {
                    FrostyExceptionBox.Show(ex, "Frosty Mod Manager", "Failed to export collection");
                    return;
                }

                DialogResult = true;
                Close();
            }
        }

        private bool FrostyImageButton_OnValidate(object sender, FileInfo fi, BitmapImage bimage)
        {
            FrostyImageButton btn = sender as FrostyImageButton;
            if (btn == iconImageButton)
            {
                if (bimage.PixelWidth > 128 || bimage.PixelHeight > 128)
                {
                    FrostyMessageBox.Show("Icon cannot be larger than 128x128");
                    return false;
                }
            }
            else
            {
                if (fi.Length > (5 * 1024 * 1024))
                {
                    FrostyMessageBox.Show("Screenshots cannot be larger than 5mb each");
                    return false;
                }
            }

            return true;
        }

        private void modCategoryComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (modCategoryComboBox.SelectedItem.ToString() == "Custom")
            {
                modCategoryTextBox.Text = "";
                modCategoryTextBox.IsEnabled = true;
            }
            else
            {
                modCategoryTextBox.Text = modCategoryComboBox.SelectedItem.ToString();
                modCategoryTextBox.IsEnabled = false;
            }
        }

        private static string ValidateLink(string link, out string normalizedLink)
        {
            normalizedLink = string.Empty;

            if (string.IsNullOrWhiteSpace(link))
                return null;

            if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out Uri uriResult) ||
                (uriResult.Scheme != Uri.UriSchemeHttp && uriResult.Scheme != Uri.UriSchemeHttps))
            {
                return "Link needs to be a valid HTTP/HTTPS URL";
            }

            if (!ApprovedDomains.Any(domain =>
                    uriResult.Host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                    uriResult.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)))
            {
                return "Link needs to be nexusmods.com or moddb.com";

            }

            normalizedLink = uriResult.AbsoluteUri;
            return null;
        }
    }
}