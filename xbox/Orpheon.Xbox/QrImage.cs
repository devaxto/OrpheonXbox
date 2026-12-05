// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.UI.Xaml.Media.Imaging;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace Orpheon.Xbox
{
    internal static class QrImage
    {
        public static WriteableBitmap Create(string text, int size = 360)
        {
            var writer = new BarcodeWriterPixelData
            {
                Format = BarcodeFormat.QR_CODE,
                Options = new QrCodeEncodingOptions
                {
                    Height = size,
                    Width = size,
                    Margin = 1,
                    CharacterSet = "UTF-8",
                    ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.M
                }
            };
            var pixels = writer.Write(text ?? "");
            var bitmap = new WriteableBitmap(pixels.Width, pixels.Height);
            using (var stream = bitmap.PixelBuffer.AsStream())
            {
                // PixelData is RGBA; WriteableBitmap expects BGRA.
                var src = pixels.Pixels;
                var bgra = new byte[src.Length];
                for (var i = 0; i < src.Length; i += 4)
                {
                    bgra[i] = src[i + 2];
                    bgra[i + 1] = src[i + 1];
                    bgra[i + 2] = src[i];
                    bgra[i + 3] = src[i + 3];
                }
                stream.Write(bgra, 0, bgra.Length);
            }
            bitmap.Invalidate();
            return bitmap;
        }
    }
}
