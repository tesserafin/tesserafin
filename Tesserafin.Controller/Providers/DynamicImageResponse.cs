#nullable disable

#pragma warning disable CS1591

using System;
using System.IO;
using Tesserafin.Model.Drawing;
using Tesserafin.Model.MediaInfo;

namespace Tesserafin.Controller.Providers
{
    public class DynamicImageResponse
    {
        public string Path { get; set; }

        public MediaProtocol Protocol { get; set; }

        public Stream Stream { get; set; }

        public ImageFormat Format { get; set; }

        public bool HasImage { get; set; }

        public void SetFormatFromMimeType(string mimeType)
        {
            if (mimeType.EndsWith("gif", StringComparison.OrdinalIgnoreCase))
            {
                Format = ImageFormat.Gif;
            }
            else if (mimeType.EndsWith("bmp", StringComparison.OrdinalIgnoreCase))
            {
                Format = ImageFormat.Bmp;
            }
            else if (mimeType.EndsWith("png", StringComparison.OrdinalIgnoreCase))
            {
                Format = ImageFormat.Png;
            }
            else if (mimeType.EndsWith("webp", StringComparison.OrdinalIgnoreCase))
            {
                Format = ImageFormat.Webp;
            }
            else if (mimeType.EndsWith("svg+xml", StringComparison.OrdinalIgnoreCase))
            {
                Format = ImageFormat.Svg;
            }
            else
            {
                Format = ImageFormat.Jpg;
            }
        }
    }
}
