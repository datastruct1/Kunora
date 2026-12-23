using Agent.Core.Models;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace Agent.View.Services
{
    /// <summary>
    /// 图片附件读取、等比压缩、剪贴板转换与缩略图解码辅助类。
    /// </summary>
    public static class ImageAttachmentHelper
    {
        private const int MaxEdgePx = 1920;
        private const long MaxFileBytes = 20L * 1024 * 1024;
        private const long MaxRawWebpBytes = 4L * 1024 * 1024;

        private static readonly HashSet<string> SupportedExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"
            };

        public static bool IsSupportedImagePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;
            var ext = Path.GetExtension(path.Trim());
            return !string.IsNullOrEmpty(ext) && SupportedExtensions.Contains(ext);
        }

        public static ImageAttachment FromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            var fileInfo = new FileInfo(path);
            if (fileInfo.Length <= 0 || fileInfo.Length > MaxFileBytes)
                return null;

            var ext = fileInfo.Extension.ToLowerInvariant();
            if (ext == ".webp")
            {
                if (fileInfo.Length > MaxRawWebpBytes)
                    return null;
                var rawBytes = File.ReadAllBytes(path);
                return new ImageAttachment
                {
                    FileName = fileInfo.Name,
                    MediaType = "image/webp",
                    Base64Data = Convert.ToBase64String(rawBytes)
                };
            }

            var usePng = ext == ".png" || ext == ".gif";
            using (var rawStream = File.OpenRead(path))
            using (var img = Image.FromStream(rawStream))
            {
                return EncodeImage(img, fileInfo.Name, usePng);
            }
        }

        public static ImageAttachment FromBitmapSource(BitmapSource source)
        {
            if (source == null)
                return null;

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var ms = new MemoryStream())
            {
                encoder.Save(ms);
                ms.Position = 0;
                using (var img = Image.FromStream(ms))
                {
                    var name = $"screenshot_{DateTime.Now:HHmmss}.png";
                    return EncodeImage(img, name, usePng: true);
                }
            }
        }

        public static BitmapImage DecodeThumbnail(ImageAttachment attachment)
        {
            if (attachment == null || string.IsNullOrWhiteSpace(attachment.Base64Data))
                return null;

            try
            {
                var bytes = Convert.FromBase64String(attachment.Base64Data);
                using (var ms = new MemoryStream(bytes))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 104;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        private static ImageAttachment EncodeImage(Image source, string fileName, bool usePng)
        {
            var srcW = source.Width;
            var srcH = source.Height;
            var targetW = srcW;
            var targetH = srcH;
            var maxDim = Math.Max(srcW, srcH);
            if (maxDim > MaxEdgePx)
            {
                var scale = MaxEdgePx / (double)maxDim;
                targetW = Math.Max(1, (int)Math.Round(srcW * scale));
                targetH = Math.Max(1, (int)Math.Round(srcH * scale));
            }

            using (var canvas = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(canvas))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    if (!usePng)
                    {
                        g.Clear(Color.White);
                    }
                    g.DrawImage(source, 0, 0, targetW, targetH);
                }

                using (var output = new MemoryStream())
                {
                    if (usePng)
                    {
                        canvas.Save(output, ImageFormat.Png);
                        return new ImageAttachment
                        {
                            FileName = fileName,
                            MediaType = "image/png",
                            Base64Data = Convert.ToBase64String(output.ToArray())
                        };
                    }

                    var jpegCodec = ImageCodecInfo.GetImageEncoders()
                        .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    if (jpegCodec != null)
                    {
                        using (var encoderParams = new EncoderParameters(1))
                        {
                            encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, 86L);
                            canvas.Save(output, jpegCodec, encoderParams);
                        }
                    }
                    else
                    {
                        canvas.Save(output, ImageFormat.Jpeg);
                    }

                    return new ImageAttachment
                    {
                        FileName = fileName,
                        MediaType = "image/jpeg",
                        Base64Data = Convert.ToBase64String(output.ToArray())
                    };
                }
            }
        }
    }
}
