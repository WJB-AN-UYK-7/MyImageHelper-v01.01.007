using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MyImageHelper
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        private CancellationTokenSource? _loadCts;
        private readonly string? _initialFolder;

        public ObservableCollection<ImageItemViewModel> ImageItems { get; } = new ObservableCollection<ImageItemViewModel>();

        public ObservableCollection<ImageItemViewModel> SelectedItems { get; } = new ObservableCollection<ImageItemViewModel>();

        private int _selectedCount;
        public int SelectedCount
        {
            get => _selectedCount;
            private set
            {
                if (_selectedCount != value)
                {
                    _selectedCount = value;
                    OnPropertyChanged(nameof(SelectedCount));
                }
            }
        }

        private const int ThumbWidth = 300;
        private const int ThumbHeight = 400;

        private const string VersionFilePath = @"C:\Users\BillB\MyImageHelper\MyImageHelperBUILD\Assets\MyImageHelper Version\MyIMageHelperVersion.txt";

        private readonly SemaphoreSlim _thumbnailSemaphore = new SemaphoreSlim(4);

        // Parent folder root (the folder the app was opened for) — destination for IDX images
        private string? _rootFolder;

        public MainWindow()
        {
            InitializeComponent();

            // Defensive: ensure textbox behaviors are enforced at runtime
            try
            {
                FolderPathTextBox.TextAlignment = System.Windows.TextAlignment.Right;
                FolderPathTextBox.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
                FolderPathTextBox.IsReadOnly = true;
                FolderPathTextBox.Focusable = true;
            }
            catch
            {
                // ignore if control not available yet
            }

            DataContext = this;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
        }

        public MainWindow(string initialFolder) : this()
        {
            if (!string.IsNullOrWhiteSpace(initialFolder))
                _initialFolder = initialFolder;
        }

        private async void MainWindow_Loaded(object? sender, RoutedEventArgs e)
        {
            // Version file read (best-effort)
            try
            {
                if (File.Exists(VersionFilePath))
                {
                    var versionText = (await File.ReadAllTextAsync(VersionFilePath).ConfigureAwait(false)).Trim();
                    if (!string.IsNullOrEmpty(versionText))
                    {
                        await Dispatcher.InvokeAsync(() => this.Title = $"{this.Title} - {versionText}");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Could not read version file '{VersionFilePath}': {ex}");
            }

            string folderToLoad = _initialFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            await LoadFolderAsync(folderToLoad).ConfigureAwait(false);
        }

        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                _loadCts?.Cancel();
                _loadCts?.Dispose();
                _thumbnailSemaphore?.Dispose();
            }
            catch { }
        }

        /// <summary>
        /// Public helper to update the read-only folder path textbox and tooltip.
        /// Safe to call from any thread (will dispatch to UI thread).
        /// The supplied fullPath should be the folder path to display (parent directory of selected image).
        /// </summary>
        public void UpdateDisplayedFolderPath(string? fullPath)
        {
            fullPath ??= string.Empty;

            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => UpdateDisplayedFolderPath(fullPath));
                return;
            }

            try
            {
                FolderPathTextBox.Text = fullPath;
                FolderPathTextBox.ToolTip = fullPath;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to update folder path textbox: {ex}");
            }

            // Best-effort caret/scroll to keep right edge visible
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        FolderPathTextBox.CaretIndex = FolderPathTextBox.Text?.Length ?? 0;
                        FolderPathTextBox.ScrollToEnd();
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Failed to scroll folder path textbox to end: {ex}");
                    }
                }), DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Dispatcher scheduling failed for scrolling folder path textbox: {ex}");
            }
        }

        // Keep selected collection in sync with ListBox AND update the folder path textbox
        private void ImagesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            foreach (var removed in e.RemovedItems.OfType<ImageItemViewModel>())
                SelectedItems.Remove(removed);

            foreach (var added in e.AddedItems.OfType<ImageItemViewModel>())
            {
                if (!SelectedItems.Contains(added))
                    SelectedItems.Add(added);
            }

            SelectedCount = SelectedItems.Count;

            // Determine the most-recently selected item:
            // - Prefer the last item in e.AddedItems (if any)
            // - Otherwise, use the last item in SelectedItems (if any)
            ImageItemViewModel? mostRecent = null;
            var addedList = e.AddedItems.OfType<ImageItemViewModel>().ToList();
            if (addedList.Any())
                mostRecent = addedList.Last();
            else if (SelectedItems.Any())
                mostRecent = SelectedItems.Last();

            if (mostRecent != null)
            {
                try
                {
                    // Show the folder path up to but NOT including the image filename
                    var parentFolder = Path.GetDirectoryName(mostRecent.FilePath) ?? string.Empty;
                    UpdateDisplayedFolderPath(parentFolder);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to compute parent folder for '{mostRecent.FilePath}': {ex}");
                    UpdateDisplayedFolderPath(string.Empty);
                }
            }
            else
            {
                UpdateDisplayedFolderPath(string.Empty);
            }
        }

        // Load images recursively from the Parent folder and display flattened (preserves ordering)
        public async Task LoadFolderAsync(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
                return;

            _rootFolder = folderPath;

            // Update the displayed folder path immediately (root while loading)
            UpdateDisplayedFolderPath(folderPath);

            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            var token = _loadCts.Token;

            try
            {
                await Dispatcher.InvokeAsync(() => ImageItems.Clear());

                var extensions = new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tiff" };
                var files = Directory.EnumerateFiles(folderPath, "*.*", SearchOption.AllDirectories)
                                     .Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                                     .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                                     .ToList();

                var loadTasks = new List<Task>();

                foreach (var file in files)
                {
                    token.ThrowIfCancellationRequested();

                    var item = new ImageItemViewModel(file);

                    await Dispatcher.InvokeAsync(() => ImageItems.Add(item));

                    var task = Task.Run(async () =>
                    {
                        try
                        {
                            await _thumbnailSemaphore.WaitAsync(token).ConfigureAwait(false);
                            await item.LoadThumbnailAsync(ThumbWidth, ThumbHeight, token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Thumbnail load failed for '{file}': {ex}");
                        }
                        finally
                        {
                            try { _thumbnailSemaphore.Release(); } catch { }
                        }
                    }, token);

                    loadTasks.Add(task);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error loading folder '{folderPath}': {ex}");
            }
        }

        #region Create IDX Images button and supporting logic

        private async void CopyButton_Click(object sender, RoutedEventArgs e)
        {
            string? destRoot = _rootFolder;
            if (string.IsNullOrWhiteSpace(destRoot) || !Directory.Exists(destRoot))
            {
                using var dlg = new Forms.FolderBrowserDialog { Description = "Select Parent folder to create IDX images", ShowNewFolderButton = false };
                var res = dlg.ShowDialog();
                if (res != Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath))
                    return;
                destRoot = dlg.SelectedPath;
            }

            var itemsToCopy = ImageItems.Where(i => SelectedItems.Contains(i)).ToList();
            if (!itemsToCopy.Any())
            {
                System.Windows.MessageBox.Show(this, "No items selected.", "Create IDX Images", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var parentBase = Path.GetFileName(destRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var sanitizedBase = SanitizeIdxBase(parentBase);

            var used = new HashSet<int>(GetExistingIdxIndices(destRoot, sanitizedBase));

            if (used.Count >= 99)
            {
                System.Windows.MessageBox.Show(this, "Hey! dummy you have reached the IDX Image limit for this Parent Folder.", "IDX Limit", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            using var cts = new CancellationTokenSource();
            var token = cts.Token;

            var progress = new ProgressDialog(this, itemsToCopy.Count, cts);
            progress.Show();

            var report = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                int copied = 0;

                for (int i = 0; i < itemsToCopy.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var item = itemsToCopy[i];
                    int next = -1;
                    for (int idx = 1; idx <= 99; idx++)
                    {
                        if (!used.Contains(idx))
                        {
                            next = idx;
                            break;
                        }
                    }

                    if (next == -1)
                    {
                        sb.AppendLine("Reached IDX limit. Stopping further copies.");
                        break;
                    }

                    var ext = Path.GetExtension(item.FilePath);
                    var idxStr = next.ToString("D2");
                    var candidateName = $"{sanitizedBase} IDX-{idxStr}{ext}";
                    var destPath = Path.Combine(destRoot, candidateName);

                    try
                    {
                        File.Copy(item.FilePath, destPath);

                        try
                        {
                            var c = File.GetCreationTimeUtc(item.FilePath);
                            var m = File.GetLastWriteTimeUtc(item.FilePath);
                            File.SetCreationTimeUtc(destPath, c);
                            File.SetLastWriteTimeUtc(destPath, m);
                        }
                        catch { }

                        used.Add(next);
                        copied++;
                        sb.AppendLine($"OK: {Path.GetFileName(item.FilePath)} -> {candidateName}");
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine($"ERR: {Path.GetFileName(item.FilePath)} -> {ex.Message}");
                    }

                    progress.Report(i + 1, Path.GetFileName(item.FilePath));
                }

                sb.Insert(0, $"Copied {sb.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Count(line => line.StartsWith("OK:"))} file(s).\n");
                return sb.ToString();
            }, token).ConfigureAwait(false);

            await Dispatcher.InvokeAsync(() =>
            {
                progress.Close();
                System.Windows.MessageBox.Show(this, report, "Create IDX Images - Summary", MessageBoxButton.OK, MessageBoxImage.Information);
            });
        }

        private static string SanitizeIdxBase(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "Folder";

            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                if (invalid.Contains(c))
                    sb.Append(' ');
                else
                    sb.Append(c);
            }

            var interim = sb.ToString();

            interim = Regex.Replace(interim, @"\s+", " ").Trim();

            int max = 120;
            if (interim.Length > max) interim = interim.Substring(0, max);

            return interim;
        }

        private static IEnumerable<int> GetExistingIdxIndices(string rootFolder, string sanitizedBase)
        {
            var results = new List<int>();
            try
            {
                foreach (var f in Directory.EnumerateFiles(rootFolder))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (name.StartsWith(sanitizedBase + " IDX-", StringComparison.OrdinalIgnoreCase))
                    {
                        var tail = name.Substring((sanitizedBase + " IDX-").Length);
                        if (tail.Length == 2 && int.TryParse(tail, out int v) && v >= 1 && v <= 99)
                        {
                            results.Add(v);
                        }
                    }
                }
            }
            catch { }
            return results;
        }

        #endregion

        #region Existing Actions (unchanged)

        private void ActionsButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button b && b.ContextMenu != null)
            {
                b.ContextMenu.PlacementTarget = b;
                b.ContextMenu.IsOpen = true;
            }
        }

        private void Action_Open_Click(object sender, RoutedEventArgs e)
        {
            var items = SelectedItems.ToList();
            if (!items.Any())
            {
                System.Windows.MessageBox.Show(this, "No items selected.", "Open", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            foreach (var it in items)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(it.FilePath) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to open '{it.FilePath}': {ex}");
                }
            }
        }

        private void Action_Reveal_Click(object sender, RoutedEventArgs e)
        {
            var first = SelectedItems.FirstOrDefault();
            if (first == null)
            {
                System.Windows.MessageBox.Show(this, "No items selected.", "Reveal in Explorer", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{first.FilePath}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to reveal '{first.FilePath}': {ex}");
            }
        }

        private void Action_CopyPaths_Click(object sender, RoutedEventArgs e)
        {
            CopySelectedToClipboard(includeFilesAsDrop: false, includeText: true);
        }

        private async void Action_Delete_Click(object sender, RoutedEventArgs e)
        {
            var items = SelectedItems.ToList();
            if (!items.Any())
            {
                System.Windows.MessageBox.Show(this, "No items selected.", "Delete", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var msg = $"Permanently delete {items.Count} file(s)? This cannot be undone.";
            var res = System.Windows.MessageBox.Show(this, msg, "Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (res != MessageBoxResult.Yes) return;

            foreach (var it in items)
            {
                try
                {
                    File.Delete(it.FilePath);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ImageItems.Remove(it);
                        SelectedItems.Remove(it);
                    });
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to delete '{it.FilePath}': {ex}");
                    System.Windows.MessageBox.Show(this, $"Failed to delete: {it.FilePath}\n{ex.Message}", "Delete Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }

            SelectedCount = SelectedItems.Count;
        }

        private void CopySelectedToClipboard(bool includeFilesAsDrop, bool includeText)
        {
            var items = SelectedItems.ToList();
            if (!items.Any())
            {
                System.Windows.MessageBox.Show(this, "No items selected.", "Copy", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var fileCollection = new System.Collections.Specialized.StringCollection();
                foreach (var it in items) fileCollection.Add(it.FilePath);

                if (includeFilesAsDrop)
                {
                    System.Windows.Clipboard.SetFileDropList(fileCollection);
                }

                if (includeText)
                {
                    var text = string.Join(Environment.NewLine, items.Select(i => i.FilePath));
                    System.Windows.Clipboard.SetText(text);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to copy to clipboard: {ex}");
                System.Windows.MessageBox.Show(this, $"Failed to copy to clipboard: {ex.Message}", "Clipboard Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Action_SetFolderIcon_Click(object sender, RoutedEventArgs e)
        {
            // Get the folder path from the currently displayed folder path textbox
            var folderPath = FolderPathTextBox.Text;

            if (string.IsNullOrWhiteSpace(folderPath))
            {
                System.Windows.MessageBox.Show(this, "No folder selected. Please select an image to identify the folder.", "Set Folder Icon", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!Directory.Exists(folderPath))
            {
                System.Windows.MessageBox.Show(this, $"Folder not found: {folderPath}", "Set Folder Icon", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var iconWindow = new IconWindow(folderPath)
                {
                    Owner = this
                };

                iconWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to open icon window: {ex}");
                System.Windows.MessageBox.Show(this, $"Failed to open icon window:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        #endregion

        #region Simple progress dialog (WPF window created in code)

        private sealed class ProgressDialog : Window
        {
            private readonly System.Windows.Controls.ProgressBar _progressBar;
            private readonly System.Windows.Controls.TextBlock _statusText;
            private readonly System.Windows.Controls.Button _cancelButton;
            private readonly CancellationTokenSource _ctsForCaller;

            public CancellationToken Token => _ctsForCaller.Token;

            public ProgressDialog(Window owner, int totalCount, CancellationTokenSource callerCts)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                Title = "Working...";
                Width = 480;
                Height = 140;
                ResizeMode = ResizeMode.NoResize;
                WindowStyle = WindowStyle.ToolWindow;
                ShowInTaskbar = false;

                _ctsForCaller = callerCts;

                var root = new System.Windows.Controls.Grid
                {
                    Margin = new Thickness(12)
                };
                root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
                root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });

                _statusText = new System.Windows.Controls.TextBlock { Text = "Starting...", Margin = new Thickness(0, 0, 0, 8) };
                System.Windows.Controls.Grid.SetRow(_statusText, 0);
                root.Children.Add(_statusText);

                _progressBar = new System.Windows.Controls.ProgressBar
                {
                    Minimum = 0,
                    Maximum = Math.Max(1, totalCount),
                    Height = 22,
                    IsIndeterminate = totalCount <= 0 ? true : false
                };
                System.Windows.Controls.Grid.SetRow(_progressBar, 1);
                root.Children.Add(_progressBar);

                _cancelButton = new System.Windows.Controls.Button
                {
                    Content = "Cancel",
                    Width = 90,
                    Margin = new Thickness(0, 8, 0, 0),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right
                };
                _cancelButton.Click += (s, e) =>
                {
                    try { _ctsForCaller.Cancel(); } catch { }
                };
                System.Windows.Controls.Grid.SetRow(_cancelButton, 2);
                root.Children.Add(_cancelButton);

                Content = root;
            }

            public void Report(int current, string fileName)
            {
                Dispatcher.Invoke(() =>
                {
                    _progressBar.IsIndeterminate = false;
                    _progressBar.Value = current;
                    _statusText.Text = $"Processing {current} — {fileName}";
                });
            }
        }

        #endregion

        #region INotifyPropertyChanged
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        #endregion
    }
}