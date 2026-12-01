using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace AtelierIndexDesktop.Collection.UI;

internal static class CollectionThumbnails
{
    private sealed class Request { public CancellationTokenSource Cancellation = new(); public Bitmap? Bitmap; }
    private static readonly ConditionalWeakTable<Image, Request> Requests = new();
    private static readonly SemaphoreSlim Slots = new(3);

    public static async void Load(string? path, Image image, int width = 320)
    {
        if (Requests.TryGetValue(image, out var previous)) { previous.Cancellation.Cancel(); previous.Bitmap?.Dispose(); Requests.Remove(image); }
        image.Source = null;
        if (string.IsNullOrEmpty(path)) return;
        var request = new Request(); Requests.Add(image, request);
        void Detached(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
        {
            request.Cancellation.Cancel(); image.Source = null; request.Bitmap?.Dispose(); request.Bitmap = null;
            image.DetachedFromVisualTree -= Detached;
        }
        image.DetachedFromVisualTree += Detached;
        try
        {
            var bitmap = await Task.Run(async () =>
            {
                await Slots.WaitAsync(request.Cancellation.Token);
                try
                {
                    using var stream = await MappedStorage.OpenReadAsync(path, request.Cancellation.Token);
                    request.Cancellation.Token.ThrowIfCancellationRequested();
                    return Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.MediumQuality);
                }
                finally { Slots.Release(); }
            });
            if (request.Cancellation.IsCancellationRequested) bitmap.Dispose();
            else { request.Bitmap = bitmap; image.Source = bitmap; }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!request.Cancellation.IsCancellationRequested) ToolTip.SetTip(image, "Anteprima non disponibile: " + ex.Message);
        }
    }
}
