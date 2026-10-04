using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ScribeLite.Services;

/// <summary>Small PDF rendering helper (queue thumbnails). OCR itself lives in <see cref="ScribeBridge"/>.</summary>
public static class PdfUtil
{
    /// <summary>Renders page 1 of a PDF small, for queue thumbnails. Caller owns the returned stream.</summary>
    public static async Task<IRandomAccessStream?> RenderPdfThumbAsync(StorageFile file, uint width = 160)
    {
        try
        {
            PdfDocument doc = await PdfDocument.LoadFromFileAsync(file);
            if (doc.PageCount == 0) return null;
            using var page = doc.GetPage(0);
            // No `using` here: ownership transfers to the caller,
            // which must dispose after BitmapImage.SetSourceAsync completes.
            var stream = new InMemoryRandomAccessStream();
            try
            {
                await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
                {
                    DestinationWidth = width,
                    BitmapEncoderId = BitmapEncoder.PngEncoderId,
                });
                stream.Seek(0);
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
        catch
        {
            return null;
        }
    }
}
