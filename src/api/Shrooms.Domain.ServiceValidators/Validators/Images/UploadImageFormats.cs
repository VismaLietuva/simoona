using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;

namespace Shrooms.Domain.ServiceValidators.Validators.Images
{
    /// <summary>
    /// ImageSharp limited to the formats that can be stored. Its default configuration also reads TIFF, TGA
    /// and PBM, so an upload would run through decoders whose result is rejected anyway.
    /// </summary>
    public static class UploadImageFormats
    {
        public static readonly Configuration Configuration = new Configuration(
            new JpegConfigurationModule(),
            new PngConfigurationModule(),
            new GifConfigurationModule(),
            new BmpConfigurationModule(),
            new WebpConfigurationModule());
    }
}
