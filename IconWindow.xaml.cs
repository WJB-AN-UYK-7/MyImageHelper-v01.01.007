using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MyImageHelper
{
    /// <summary>
    /// Interaction logic for IconWindow.xaml
    /// Displays .ico files from C:\Windows\System32\PS Icons\New Models
    /// with 128x128 thumbnails and 256x256 preview.
    /// </summary>
    public partial class IconWindow : Window, INotifyPropertyChanged
    {
        private const string IconsFolderPath = @"C:\Windows\System32\PS Icons\New Models";

        private string? _folderPath;
        public string? FolderPath
        {
            get => _folderPath;
            set
            {
                if (_folderPath != value)
                {
                    _folderPath = value;
                    OnPropertyChanged(nameof(FolderPath));
                }
            }
        }

        public ObservableCollection<IconItem> Icons { get; } = new ObservableCollection<IconItem>();

        public IconWindow(string folderPath)
        {
            InitializeComponent();
            DataContext = this;

            FolderPath = folderPath;

            LoadIcons();
        }

        private void LoadIcons()
        {
            try
            {
                if (!Directory.Exists(IconsFolderPath))
                {
                    MessageBox.Show(this,
                        $"Icons folder not found: {IconsFolderPath}\n\nPlease ensure the folder exists.",
                        "Folder Not Found",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                var iconFiles = Directory.GetFiles(IconsFolderPath, "*.ico", SearchOption.TopDirectoryOnly)
                    .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var iconFile in iconFiles)
                {
                    try
                    {
                        var iconItem = new IconItem
                        {
                            FilePath = iconFile,
                            FileName = Path.GetFileName(iconFile),
                            Icon = LoadIconImage(iconFile, 128)
                        };

                        Icons.Add(iconItem);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to load icon '{iconFile}': {ex}");
                    }
                }

                IconListBox.ItemsSource = Icons;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"Failed to load icons: {ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private static ImageSource? LoadIconImage(string iconPath, int size)
        {
            try
            {
                var decoder = BitmapDecoder.Create(
                    new Uri(iconPath, UriKind.Absolute),
                    BitmapCreateOptions.DelayCreation,
                    BitmapCacheOption.OnDemand);

                // Find the frame closest to the desired size
                var frame = decoder.Frames
                    .OrderBy(f => Math.Abs(f.PixelWidth - size))
                    .FirstOrDefault();

                if (frame == null)
                    return null;

                // Create a resized bitmap if needed
                if (frame.PixelWidth != size || frame.PixelHeight != size)
                {
                    var targetBitmap = new TransformedBitmap(frame, new ScaleTransform(
                        (double)size / frame.PixelWidth,
                        (double)size / frame.PixelHeight));
                    targetBitmap.Freeze();
                    return targetBitmap;
                }

                frame.Freeze();
                return frame;
            }
            catch
            {
                return null;
            }
        }

        private void IconListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (IconListBox.SelectedItem is IconItem selectedIcon)
            {
                // Update preview with 256x256 version
                PreviewImage.Source = LoadIconImage(selectedIcon.FilePath, 256);
                AssignButton.IsEnabled = true;
            }
            else
            {
                PreviewImage.Source = null;
                AssignButton.IsEnabled = false;
            }
        }

        private void AssignButton_Click(object sender, RoutedEventArgs e)
        {
            if (IconListBox.SelectedItem is not IconItem selectedIcon)
            {
                MessageBox.Show(this, "Please select an icon first.", "No Selection", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (string.IsNullOrWhiteSpace(FolderPath))
            {
                MessageBox.Show(this, "Folder path is not set.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                FolderIconHelper.AssignIcon(FolderPath, selectedIcon.FilePath);

                MessageBox.Show(this,
                    $"Icon assigned successfully!\n\nFolder: {FolderPath}\nIcon: {selectedIcon.FileName}",
                    "Success",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"Failed to assign icon:\n\n{ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void RemoveButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(FolderPath))
            {
                MessageBox.Show(this, "Folder path is not set.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var result = MessageBox.Show(this,
                $"Remove custom icon from folder?\n\n{FolderPath}",
                "Confirm Remove",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
                return;

            try
            {
                FolderIconHelper.RemoveIcon(FolderPath);

                MessageBox.Show(this,
                    "Icon removed successfully!",
                    "Success",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"Failed to remove icon:\n\n{ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// Represents an icon item in the list.
    /// </summary>
    public class IconItem
    {
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public ImageSource? Icon { get; set; }
    }
}
