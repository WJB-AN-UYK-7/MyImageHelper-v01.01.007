using System;
using System.ComponentModel;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace MyImageHelper
{
    /// <summary>
    /// ViewModel representing a single image file and providing a lazily-loaded
    /// WPF BitmapImage thumbnail suitable for binding to Image.Source.
    /// Defaults to a 300x400 thumbnail box (preserves aspect ratio).
    /// </summary>
    public class ImageItemViewModel : INotifyPropertyChanged, IDisposable
    {
        private const int DefaultThumbWidth = 300;
        private const int DefaultThumbHeight = 400;
        private static readonly ConcurrentDictionary<string, BitmapImage> _cache = new();
        private static readonly ConcurrentQueue<string> _cacheQueue = new();
        private const int CacheLimit = 300;

        private readonly SynchronizationContext? _syncContext;
        private BitmapImage? _thumbnail;
        private string? _lastCacheKey;
        private bool _disposed;

        public string FilePath { get; }
        public string FileName => Path.GetFileName(FilePath);

        /// <summary>
        /// Frozen BitmapImage suitable for binding to Image.Source.
        /// </summary>
        public BitmapImage? Thumbnail
        {
            get => _thumbnail;
            private set
            {
                if (!ReferenceEquals(_thumbnail, value))
                {
                    _thumbnail = value;
                    OnPropertyChanged(nameof(Thumbnail));
                }
            }
        }

        public ImageItemViewModel(string filePath)
        {
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            _syncContext = SynchronizationContext.Current;
        }

        /// <summary>
        /// Asynchronously loads a thumbnail that fits within maxWidth/maxHeight.
        /// If maxWidth/maxHeight are not provided or are <= 0, defaults to 300x400.
        /// </summary>
        public async Task LoadThumbnailAsync(int maxWidth = DefaultThumbWidth, int maxHeight = DefaultThumbHeight, CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ImageItemViewModel));
            if (maxWidth <= 0) maxWidth = DefaultThumbWidth;
            if (maxHeight <= 0) maxHeight = DefaultThumbHeight;

            string cacheKey = $"{FilePath}|{maxWidth}x{maxHeight}";
            _lastCacheKey = cacheKey;

            // If cached, set and return
            if (_cache.TryGetValue(cacheKey, out var cached))
            {
                SetThumbnailOnContext(cached);
                return;
            }

            BitmapImage? result = null;

            try
            {
                result = await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // Read bytes first to avoid file locks and to be robust against file access
                    byte[] bytes = File.ReadAllBytes(FilePath);
                    cancellationToken.ThrowIfCancellationRequested();

                    using (var ms = new MemoryStream(bytes))
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;

                        // Set decode pixel dimensions to let the framework scale efficiently
                        bi.DecodePixelWidth = maxWidth;
                        bi.DecodePixelHeight = maxHeight;

                        bi.StreamSource = ms;
                        bi.EndInit();
                        bi.Freeze();

                        return bi;
                    }
                }, cancellationToken).ConfigureAwait(false);

                if (result != null)
                {
                    // Add to cache (best-effort) and maintain simple FIFO eviction
                    if (_cache.TryAdd(cacheKey, result))
                    {
                        _cacheQueue.Enqueue(cacheKey);
                        while (_cacheQueue.Count > CacheLimit && _cacheQueue.TryDequeue(out var evictKey))
                        {
                            _cache.TryRemove(evictKey, out _);
                        }
                    }
                    else
                    {
                        // Another thread added it first; prefer the one in cache
                        if (_cache.TryGetValue(cacheKey, out var existing))
                        {
                            result = existing;
                        }
                    }

                    SetThumbnailOnContext(result);
                }
            }
            catch (OperationCanceledException)
            {
                // cancelled, nothing to do
            }
            catch
            {
                // ignore failures - leave Thumbnail null
            }
        }

        /// <summary>
        /// Remove cached thumbnail for the last requested size and clear the current thumbnail.
        /// </summary>
        public void ClearThumbnailFromCache()
        {
            if (!string.IsNullOrEmpty(_lastCacheKey))
            {
                _cache.TryRemove(_lastCacheKey, out _);
            }
            Thumbnail = null;
        }

        private void SetThumbnailOnContext(BitmapImage bi)
        {
            if (_syncContext != null)
            {
                _syncContext.Post(_ => Thumbnail = bi, null);
            }
            else
            {
                Thumbnail = bi;
            }
        }

        #region INotifyPropertyChanged
        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        #endregion

        #region IDisposable
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Thumbnail = null;
        }
        #endregion
    }
}
