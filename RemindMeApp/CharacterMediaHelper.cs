using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace RemindMeApp
{
    /// <summary>
    /// Holds one or more decoded WPF frames and per-frame delays for a character image or animated GIF.
    /// </summary>
    public sealed class AnimatedCharacterData
    {
        public IReadOnlyList<BitmapSource> Frames { get; }
        public IReadOnlyList<int> DelaysMs { get; }

        public bool IsAnimated => Frames.Count > 1;
        public BitmapSource FirstFrame => Frames[0];

        public AnimatedCharacterData(IReadOnlyList<BitmapSource> frames, IReadOnlyList<int> delaysMs)
        {
            Frames = frames;
            DelaysMs = delaysMs;
        }
    }

    /// <summary>
    /// Offline decoder for static images (PNG/JPG/BMP/WEBP) and animated GIFs using built-in .NET/WPF APIs.
    /// </summary>
    public static class CharacterMediaHelper
    {
        public const string DefaultCharacterSource = "pack://application:,,,/Assets/Friend.png";
        private const int PropertyTagFrameDelay = 0x5100;

        public static AnimatedCharacterData Load(string? source)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(source))
                {
                    bool isGif = string.Equals(Path.GetExtension(source), ".gif", StringComparison.OrdinalIgnoreCase);

                    if (source.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
                    {
                        var uri = new Uri(source, UriKind.Absolute);
                        if (isGif)
                        {
                            var streamInfo = System.Windows.Application.GetResourceStream(uri);
                            if (streamInfo != null)
                            {
                                using var resStream = streamInfo.Stream;
                                using var ms = new MemoryStream();
                                resStream.CopyTo(ms);
                                ms.Position = 0;
                                return DecodeGif(ms);
                            }
                        }
                        else
                        {
                            var bitmap = new BitmapImage(uri);
                            return SingleFrame(bitmap);
                        }
                    }
                    else if (File.Exists(source))
                    {
                        if (isGif)
                        {
                            using var fs = File.OpenRead(source);
                            using var ms = new MemoryStream();
                            fs.CopyTo(ms);
                            ms.Position = 0;
                            return DecodeGif(ms);
                        }
                        else
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.UriSource = new Uri(source, UriKind.Absolute);
                            bitmap.EndInit();
                            bitmap.Freeze();
                            return SingleFrame(bitmap);
                        }
                    }
                }
            }
            catch
            {
                // Fall back cleanly to built-in default character if a file is unreadable.
            }

            return SingleFrame(new BitmapImage(new Uri(DefaultCharacterSource, UriKind.Absolute)));
        }

        private static AnimatedCharacterData SingleFrame(BitmapSource frame)
        {
            return new AnimatedCharacterData(new[] { frame }, new[] { 100 });
        }

        private static AnimatedCharacterData DecodeGif(Stream gifStream)
        {
            using var gif = Drawing.Image.FromStream(gifStream, useEmbeddedColorManagement: false, validateImageData: false);
            var dimension = new FrameDimension(gif.FrameDimensionsList[0]);
            int frameCount = Math.Max(1, gif.GetFrameCount(dimension));

            byte[]? delayBytes = null;
            try
            {
                delayBytes = gif.GetPropertyItem(PropertyTagFrameDelay)?.Value;
            }
            catch
            {
                // Single-frame or delay-less GIFs omit PropertyTagFrameDelay.
            }

            var frames = new List<BitmapSource>(frameCount);
            var delays = new List<int>(frameCount);

            for (int i = 0; i < frameCount; i++)
            {
                gif.SelectActiveFrame(dimension, i);

                using var composited = new Drawing.Bitmap(gif.Width, gif.Height, Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Drawing.Graphics.FromImage(composited))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.Clear(Drawing.Color.Transparent);
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.DrawImage(gif, 0, 0, gif.Width, gif.Height);
                }

                frames.Add(ToFrozenBitmapSource(composited));

                int delayMs = 100;
                if (delayBytes != null && delayBytes.Length >= (i + 1) * 4)
                {
                    int rawCentiseconds = BitConverter.ToInt32(delayBytes, i * 4);
                    delayMs = rawCentiseconds * 10;
                    if (delayMs < 20)
                    {
                        delayMs = 100; // Standard GIF viewer fallback for 0/1 centisecond delays
                    }
                }
                delays.Add(delayMs);
            }

            return frames.Count > 0
                ? new AnimatedCharacterData(frames, delays)
                : SingleFrame(new BitmapImage(new Uri(DefaultCharacterSource, UriKind.Absolute)));
        }

        private static BitmapSource ToFrozenBitmapSource(Drawing.Bitmap bitmap)
        {
            var rect = new Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                byte[] pixels = new byte[stride * bitmap.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

                var wpfBitmap = BitmapSource.Create(
                    bitmap.Width,
                    bitmap.Height,
                    96,
                    96,
                    PixelFormats.Bgra32,
                    null,
                    pixels,
                    stride);

                wpfBitmap.Freeze();
                return wpfBitmap;
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }
    }
}
