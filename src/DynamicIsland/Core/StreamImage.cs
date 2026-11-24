using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Core;

/// <summary>Decodes WinRT image streams into frozen WPF bitmaps usable from any thread.</summary>
public static class StreamImage
{
    public static Task<ImageSource?> LoadAsync(Windows.Storage.Streams.IRandomAccessStreamReference? reference, int decodeWidth = 160)
    {
        if (reference is null) return Task.FromResult<ImageSource?>(null);

        // WPF reads the WinRT stream synchronously while decoding. Keep that work off the dispatcher.
        return Task.Run<ImageSource?>(async () =>
        {
            try
            {
                using var winStream = await reference.OpenReadAsync();
                if (winStream.Size == 0) return null;
                using var stream = winStream.AsStreamForRead();
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = decodeWidth;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch { return null; }
        });
    }
}
