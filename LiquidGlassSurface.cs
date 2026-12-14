using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace EdgeDock
{
    public class BackdropCaptureResult
    {
        public BitmapSource BackdropBitmap { get; set; }
        public double AverageLuminance { get; set; }
        public bool IsLightTheme { get; set; }
    }

    public static class BackdropHelper
    {
        private const int DESKTOPVERTRES = 117;
        private const int DESKTOPHORZRES = 118;

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);

        public static void GetPhysicalScreenSize(out int physW, out int physH)
        {
            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                physW = GetDeviceCaps(hdc, DESKTOPHORZRES);
                physH = GetDeviceCaps(hdc, DESKTOPVERTRES);
            }
            finally
            {
                if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
            }

            if (physW <= 0 || physH <= 0)
            {
                System.Drawing.Rectangle b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                physW = b.Width;
                physH = b.Height;
            }
        }

        public static BackdropCaptureResult CaptureSharpStripForWindow(
            double dipLeft,
            double dipTop,
            double dipW,
            double dipH,
            double logicalScreenW,
            double logicalScreenH)
        {
            if (dipW <= 8 || dipH <= 8 || logicalScreenW <= 0 || logicalScreenH <= 0) return null;

            try
            {
                int physW, physH;
                GetPhysicalScreenSize(out physW, out physH);
                double scaleX = physW / logicalScreenW;
                double scaleY = physH / logicalHOrDefault(logicalScreenH);
                Rectangle vs = System.Windows.Forms.SystemInformation.VirtualScreen;

                int xPx = Math.Max(vs.Left, Math.Min(vs.Right - 8, (int)Math.Round(dipLeft * scaleX)));
                int yPx = Math.Max(vs.Top, Math.Min(vs.Bottom - 8, (int)Math.Round(dipTop * scaleY)));
                int wPx = Math.Max(8, Math.Min(vs.Right - xPx, (int)Math.Round(dipW * scaleX)));
                int hPx = Math.Max(8, Math.Min(vs.Bottom - yPx, (int)Math.Round(dipH * scaleY)));

                using (Bitmap raw = new Bitmap(wPx, hPx, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(raw))
                    {
                        g.CopyFromScreen(xPx, yPx, 0, 0, new System.Drawing.Size(wPx, hPx), CopyPixelOperation.SourceCopy);
                    }
                    return ExtractAndMeasure(raw);
                }
            }
            catch
            {
                return null;
            }
        }

        private static double logicalHOrDefault(double h)
        {
            return h > 0 ? h : 864.0;
        }

        public static BackdropCaptureResult LoadWallpaperStrip(string wallpaperPath, int cropW, int cropH, int fullW, int fullH)
        {
            if (string.IsNullOrWhiteSpace(wallpaperPath) || !File.Exists(wallpaperPath)) return null;
            try
            {
                using (Bitmap src = new Bitmap(wallpaperPath))
                using (Bitmap scaled = new Bitmap(fullW, fullH, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (Graphics gs = Graphics.FromImage(scaled))
                    {
                        gs.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        gs.DrawImage(src, 0, 0, fullW, fullH);
                    }
                    using (Bitmap crop = new Bitmap(cropW, cropH, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (Graphics gc = Graphics.FromImage(crop))
                    {
                        int srcX = Math.Max(0, fullW - cropW);
                        int srcY = Math.Max(0, (fullH - cropH) / 2);
                        gc.DrawImage(scaled, new Rectangle(0, 0, cropW, cropH), new Rectangle(srcX, srcY, cropW, cropH), GraphicsUnit.Pixel);
                        return ExtractAndMeasure(crop);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        public static BackdropCaptureResult ExtractAndMeasure(Bitmap bmp)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            if (w <= 0 || h <= 0) return null;
            Rectangle r = new Rectangle(0, 0, w, h);
            BitmapData bd = bmp.LockBits(r, ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            double avg = 0.7;
            try
            {
                int stride = bd.Stride;
                int absStride = Math.Abs(stride);
                if (absStride > 0)
                {
                    int bytes = absStride * h;
                    byte[] pixels = new byte[bytes];
                    if (stride > 0)
                    {
                        Marshal.Copy(bd.Scan0, pixels, 0, bytes);
                    }
                    else
                    {
                        for (int y = 0; y < h; y++)
                        {
                            IntPtr rowPtr = IntPtr.Add(bd.Scan0, y * stride);
                            Marshal.Copy(rowPtr, pixels, y * absStride, absStride);
                        }
                    }

                    double lumSum = 0.0;
                    int samples = 0;
                    for (int y = 0; y < h; y += 6)
                    {
                        int row = y * absStride;
                        for (int x = 0; x < w; x += 6)
                        {
                            int off = row + x * 4;
                            lumSum += (pixels[off + 2] * 0.299 + pixels[off + 1] * 0.587 + pixels[off] * 0.114) / 255.0;
                            samples++;
                        }
                    }
                    if (samples > 0) avg = lumSum / samples;
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }

            IntPtr hBmp = bmp.GetHbitmap();
            try
            {
                BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return new BackdropCaptureResult
                {
                    BackdropBitmap = src,
                    AverageLuminance = avg,
                    IsLightTheme = avg >= 0.44
                };
            }
            finally
            {
                DeleteObject(hBmp);
            }
        }
    }

    public class LiveScreenStripCapturer : IDisposable
    {
        private const int SRCCOPY = 0x00CC0020;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(
            IntPtr hdc,
            ref BITMAPINFO pbmi,
            uint usage,
            out IntPtr ppvBits,
            IntPtr hSection,
            uint offset);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BitBlt(
            IntPtr hdcDest,
            int xDest,
            int yDest,
            int wDest,
            int hDest,
            IntPtr hdcSrc,
            int xSrc,
            int ySrc,
            int rop);

        private IntPtr _memDc;
        private IntPtr _hBmp;
        private IntPtr _oldBmp;
        private IntPtr _bitsPtr;
        private int _w;
        private int _h;
        private byte[] _bufA;
        private byte[] _bufB;
        private int _bufToggle;

        private bool EnsureSurface(int w, int h)
        {
            if (w <= 0 || h <= 0) return false;
            if (_w == w && _h == h && _memDc != IntPtr.Zero && _hBmp != IntPtr.Zero && _bitsPtr != IntPtr.Zero)
            {
                return true;
            }

            ReleaseSurface();

            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                _memDc = CreateCompatibleDC(screenDc);
                if (_memDc == IntPtr.Zero) return false;

                BITMAPINFO bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = w;
                bmi.bmiHeader.biHeight = -h; // Top-down BGR32
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0;

                _hBmp = CreateDIBSection(_memDc, ref bmi, 0, out _bitsPtr, IntPtr.Zero, 0);
                if (_hBmp == IntPtr.Zero || _bitsPtr == IntPtr.Zero)
                {
                    ReleaseSurface();
                    return false;
                }

                _oldBmp = SelectObject(_memDc, _hBmp);
                if (_oldBmp == IntPtr.Zero || _oldBmp == new IntPtr(-1))
                {
                    _oldBmp = IntPtr.Zero;
                    ReleaseSurface();
                    return false;
                }
                _w = w;
                _h = h;
                long totalBytes = (long)w * h * 4;
                if (totalBytes <= 0 || totalBytes > int.MaxValue)
                {
                    ReleaseSurface();
                    return false;
                }
                int byteLen = (int)totalBytes;
                _bufA = new byte[byteLen];
                _bufB = new byte[byteLen];
                return true;
            }
            finally
            {
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void ReleaseSurface()
        {
            if (_memDc != IntPtr.Zero && _oldBmp != IntPtr.Zero)
            {
                SelectObject(_memDc, _oldBmp);
                _oldBmp = IntPtr.Zero;
            }
            if (_hBmp != IntPtr.Zero)
            {
                DeleteObject(_hBmp);
                _hBmp = IntPtr.Zero;
            }
            if (_memDc != IntPtr.Zero)
            {
                DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            _bitsPtr = IntPtr.Zero;
            _w = 0;
            _h = 0;
        }

        private readonly object _surfaceLock = new object();
        private bool _disposed;

        public bool CaptureRegion(int xPx, int yPx, int wPx, int hPx, out byte[] pixels, out int stride, out double avgLuminance)
        {
            pixels = null;
            stride = 0;
            avgLuminance = 0.5;
            if (wPx <= 4 || hPx <= 4) return false;

            lock (_surfaceLock)
            {
                if (_disposed) return false;
                if (!EnsureSurface(wPx, hPx)) return false;

                IntPtr screenDc = GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) return false;
                try
                {
                    if (!BitBlt(_memDc, 0, 0, wPx, hPx, screenDc, xPx, yPx, SRCCOPY))
                    {
                        return false;
                    }
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, screenDc);
                }

                stride = wPx * 4;
                int byteLen = stride * hPx;
                byte[] dst = (_bufToggle == 0) ? _bufA : _bufB;
                _bufToggle = 1 - _bufToggle;
                Marshal.Copy(_bitsPtr, dst, 0, byteLen);

                double lumSum = 0.0;
                int samples = 0;
                for (int y = 0; y < hPx; y += 12)
                {
                    int row = y * stride;
                    for (int x = 0; x < wPx; x += 12)
                    {
                        int off = row + x * 4;
                        lumSum += (dst[off + 2] * 0.299 + dst[off + 1] * 0.587 + dst[off] * 0.114) / 255.0;
                        samples++;
                    }
                }
                if (samples > 0) avgLuminance = lumSum / samples;

                byte[] snapshot = new byte[byteLen];
                Buffer.BlockCopy(dst, 0, snapshot, 0, byteLen);
                pixels = snapshot;
                return true;
            }
        }

        ~LiveScreenStripCapturer()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            lock (_surfaceLock)
            {
                if (_disposed) return;
                _disposed = true;
                ReleaseSurface();
                if (disposing)
                {
                    _bufA = null;
                    _bufB = null;
                }
            }
        }
    }

    public class WaterDropletEffect : ShaderEffect
    {
        private static readonly PixelShader CachedShader = LoadShader("WaterDroplet.ps");
        private static readonly WpfBrush CachedWaterMap = CreateSeamlessWaterMapBrush();

        public static readonly DependencyProperty InputProperty =
            ShaderEffect.RegisterPixelShaderSamplerProperty("Input", typeof(WaterDropletEffect), 0);

        public static readonly DependencyProperty WaterMapProperty =
            ShaderEffect.RegisterPixelShaderSamplerProperty("WaterMap", typeof(WaterDropletEffect), 1);

        public static readonly DependencyProperty ShapeMapProperty =
            ShaderEffect.RegisterPixelShaderSamplerProperty("ShapeMap", typeof(WaterDropletEffect), 2);

        public static readonly DependencyProperty TimeProperty =
            DependencyProperty.Register("Time", typeof(double), typeof(WaterDropletEffect),
                new UIPropertyMetadata(0.0, PixelShaderConstantCallback(0)));

        public static readonly DependencyProperty FlowInfoProperty =
            DependencyProperty.Register("FlowInfo", typeof(Point4D), typeof(WaterDropletEffect),
                new UIPropertyMetadata(new Point4D(0.5, 0.0, 0.2, 2.5), PixelShaderConstantCallback(1)));

        public static readonly DependencyProperty TintInfoProperty =
            DependencyProperty.Register("TintInfo", typeof(Point4D), typeof(WaterDropletEffect),
                new UIPropertyMetadata(new Point4D(1.0, 0.5, 0.6, 0.22), PixelShaderConstantCallback(2)));

        public WaterDropletEffect() : this("WaterDroplet.ps")
        {
        }

        public bool IsShaderLoaded { get; private set; }

        public WaterDropletEffect(string psFileName)
        {
            PixelShader loaded = (string.IsNullOrWhiteSpace(psFileName) ||
                string.Equals(psFileName, "WaterDroplet.ps", StringComparison.OrdinalIgnoreCase))
                ? CachedShader
                : LoadShader(psFileName);
            if (loaded != null)
            {
                PixelShader = loaded;
                IsShaderLoaded = true;
            }
            WaterMap = CachedWaterMap;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(WaterMapProperty);
            UpdateShaderValue(ShapeMapProperty);
            UpdateShaderValue(TimeProperty);
            UpdateShaderValue(FlowInfoProperty);
            UpdateShaderValue(TintInfoProperty);
        }

        public WpfBrush Input
        {
            get { return (WpfBrush)GetValue(InputProperty); }
            set { SetValue(InputProperty, value); }
        }

        public WpfBrush WaterMap
        {
            get { return (WpfBrush)GetValue(WaterMapProperty); }
            set { SetValue(WaterMapProperty, value); }
        }

        public WpfBrush ShapeMap
        {
            get { return (WpfBrush)GetValue(ShapeMapProperty); }
            set { SetValue(ShapeMapProperty, value); }
        }

        public double Time
        {
            get { return (double)GetValue(TimeProperty); }
            set { SetValue(TimeProperty, value); }
        }

        public Point4D FlowInfo
        {
            get { return (Point4D)GetValue(FlowInfoProperty); }
            set { SetValue(FlowInfoProperty, value); }
        }

        public Point4D TintInfo
        {
            get { return (Point4D)GetValue(TintInfoProperty); }
            set { SetValue(TintInfoProperty, value); }
        }

        private static PixelShader LoadShader(string psFileName)
        {
            string dir = Path.GetDirectoryName(typeof(WaterDropletEffect).Assembly.Location);
            if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            string safeName = Path.GetFileName(psFileName ?? "WaterDroplet.ps");
            if (string.IsNullOrWhiteSpace(safeName)) safeName = "WaterDroplet.ps";
            string psPath = Path.Combine(dir, safeName);
            if (!File.Exists(psPath)) return null;

            try
            {
                byte[] bytes = File.ReadAllBytes(psPath);
                if (bytes == null || bytes.Length == 0) return null;
                PixelShader ps = new PixelShader
                {
                    ShaderRenderMode = ShaderRenderMode.Auto
                };
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    ps.SetStreamSource(ms);
                }
                if (ps.CanFreeze) ps.Freeze();
                return ps;
            }
            catch
            {
                return null;
            }
        }

        private static WpfBrush CreateSeamlessWaterMapBrush()
        {
            const int N = 256;
            double twoPi = Math.PI * 2.0;

            // Periodic multi-harmonic heightfield -> 100% seamless tiling on all edges
            byte[] pixels = new byte[N * N * 4];
            for (int y = 0; y < N; y++)
            {
                double v = (double)y / N;
                double leftContour =
                    0.5 +
                    0.28 * Math.Sin(twoPi * v) +
                    0.14 * Math.Sin(twoPi * 2.0 * v + 1.2) +
                    0.07 * Math.Cos(twoPi * 3.0 * v + 0.4);
                double rightContour =
                    0.5 +
                    0.25 * Math.Sin(twoPi * v + 2.1) +
                    0.16 * Math.Sin(twoPi * 2.0 * v + 3.4) +
                    0.08 * Math.Sin(twoPi * 3.0 * v + 1.5);

                byte leftB = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(leftContour * 255.0)));
                byte rightB = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(rightContour * 255.0)));

                for (int x = 0; x < N; x++)
                {
                    double u = (double)x / N;
                    double interiorWave =
                        0.5 +
                        0.26 * Math.Sin(twoPi * (v + u)) +
                        0.16 * Math.Sin(twoPi * (2.0 * v - u) + 0.9) +
                        0.08 * Math.Cos(twoPi * (3.0 * v + u) + 2.0);
                    byte waveB = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(interiorWave * 255.0)));

                    int off = (y * N + x) * 4;
                    pixels[off] = waveB;      // Blue channel: silky interior lens wave
                    pixels[off + 1] = rightB; // Green channel: organic right-edge contour wave
                    pixels[off + 2] = leftB;  // Red channel: organic left-edge contour wave
                    pixels[off + 3] = 255;    // Always opaque so Pbgra32 never premultiplies RGB
                }
            }

            BitmapSource bmp = BitmapSource.Create(N, N, 96, 96, PixelFormats.Bgra32, null, pixels, N * 4);
            bmp.Freeze();

            ImageBrush brush = new ImageBrush(bmp)
            {
                Stretch = Stretch.Fill,
                Viewport = new Rect(0, 0, 1, 1),
                ViewportUnits = BrushMappingMode.RelativeToBoundingBox
            };
            brush.Freeze();
            return brush;
        }
    }

    public class LiquidGlassCapsule : Grid
    {
        public double PillWidth { get; private set; }
        public double BulgePad { get; private set; }

        private sealed class SkinSlices
        {
            public BitmapSource Top;
            public BitmapSource Mid;
            public BitmapSource Bot;
        }

        private static readonly System.Collections.Generic.HashSet<string> AllowedThemeIds =
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "liquid-glass", "ice-frost", "stone-roots", "raw-crystal", "astrolabe"
            };
        private static readonly System.Collections.Generic.Dictionary<string, SkinSlices> _skinCache = new System.Collections.Generic.Dictionary<string, SkinSlices>(StringComparer.OrdinalIgnoreCase);
        private static readonly System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<SkinSlices>> _animSkinCache = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<SkinSlices>>(StringComparer.OrdinalIgnoreCase);

        private Canvas _glassLayer;
        private Canvas _skinLayer;
        private Grid _skinFramesHost;
        private System.Windows.Controls.Image _skinTopImg;
        private System.Windows.Controls.Image _skinMidImg;
        private System.Windows.Controls.Image _skinBotImg;
        private int _lastAnimIdx = -1;
        private System.Windows.Shapes.Ellipse _shimmerOrbA;
        private System.Windows.Shapes.Ellipse _shimmerOrbB;
        private string _themeMode = "liquid-glass";
        private double _lastSkinW = -1;
        private double _lastSkinH = -1;
        private string _lastSkinMode;
        private WpfRectangle _shaderRect;
        private WaterDropletEffect _waterEffect;
        private Grid _contentHost;

        private Rect _lastCrop = Rect.Empty;
        private BitmapSource _lastSource;
        private bool _isLightTheme = true;
        private int _bakedShapeW = -1;
        private int _bakedShapeH = -1;
        private WriteableBitmap _liveWb;
        private ImageBrush _liveBrush;
        private int _liveWbW = -1;
        private int _liveWbH = -1;

        public LiquidGlassCapsule(double pillWidth, double bulgePad)
        {
            PillWidth = pillWidth;
            BulgePad = bulgePad;
            Width = pillWidth + bulgePad * 2.0;
            VerticalAlignment = VerticalAlignment.Center;
            ClipToBounds = false;

            _glassLayer = new Canvas
            {
                IsHitTestVisible = false,
                ClipToBounds = false
            };

            _waterEffect = new WaterDropletEffect("WaterDroplet.ps")
            {
                TintInfo = new Point4D(1.0, 0.5, 0.6, 0.22)
            };
            if (!_waterEffect.IsShaderLoaded)
            {
                _waterEffect = null;
            }

            _shaderRect = new WpfRectangle
            {
                Width = Width,
                Height = 120.0,
                Fill = new SolidColorBrush(WpfColor.FromRgb(226, 238, 248)),
                Effect = _waterEffect,
                IsHitTestVisible = false
            };
            _glassLayer.Children.Add(_shaderRect);

            _skinLayer = new Canvas
            {
                IsHitTestVisible = false,
                ClipToBounds = false,
                Visibility = Visibility.Collapsed
            };
            _skinFramesHost = new Grid
            {
                IsHitTestVisible = false,
                ClipToBounds = false
            };
            _skinLayer.Children.Add(_skinFramesHost);
            _glassLayer.Children.Add(_skinLayer);

            double topBottomPad = Math.Max(22.0, Math.Round(pillWidth * 0.30));
            _contentHost = new Grid
            {
                Margin = new Thickness(bulgePad, topBottomPad, bulgePad, topBottomPad),
                VerticalAlignment = VerticalAlignment.Center
            };

            Children.Add(_glassLayer);
            Children.Add(_contentHost);

            SizeChanged += delegate
            {
                if (ActualWidth > 10 && ActualHeight > 10)
                {
                    RenderFrame(0.0, ActualHeight * 0.5, 0.0, true);
                }
            };
        }

        public void SetThemeMode(string mode)
        {
            string normalized = string.IsNullOrWhiteSpace(mode) ? "liquid-glass" : mode.Trim().ToLowerInvariant();
            if (string.Equals(_themeMode, normalized, StringComparison.Ordinal)) return;
            _themeMode = normalized;

            bool isAnimSkin = !string.Equals(_themeMode, "liquid-glass", StringComparison.Ordinal) && GetAnimatedSkinFrames(_themeMode) != null;
            bool isSolidSkin = isAnimSkin || (!string.Equals(_themeMode, "liquid-glass", StringComparison.Ordinal) && GetSkinSlices(_themeMode) != null);
            if (_shaderRect != null)
            {
                _shaderRect.Visibility = isSolidSkin ? Visibility.Collapsed : Visibility.Visible;
                _shaderRect.Opacity = 1.0;
            }
            if (_skinLayer != null)
            {
                _skinLayer.Visibility = isSolidSkin ? Visibility.Visible : Visibility.Collapsed;
                if (!isSolidSkin)
                {
                    if (_skinFramesHost != null) _skinFramesHost.Children.Clear();
                    _skinLayer.Children.Clear();
                    _skinLayer.Children.Add(_skinFramesHost);
                    _skinTopImg = null;
                    _skinMidImg = null;
                    _skinBotImg = null;
                    _lastAnimIdx = -1;
                    _shimmerOrbA = null;
                    _shimmerOrbB = null;
                    _lastSkinMode = null;
                }
            }
            if (_contentHost != null)
            {
                double tbPad = Math.Max(22.0, Math.Round(PillWidth * 0.30));
                _contentHost.Margin = new Thickness(BulgePad, tbPad, BulgePad, tbPad);
            }
            if (ActualWidth > 10 && ActualHeight > 10)
            {
                RenderFrame(0.0, ActualHeight * 0.5, 0.0, true);
            }
        }

        private static SkinSlices GetSkinSlices(string themeId)
        {
            if (string.IsNullOrWhiteSpace(themeId) ||
                string.Equals(themeId, "liquid-glass", StringComparison.OrdinalIgnoreCase) ||
                !AllowedThemeIds.Contains(themeId))
                return null;

            SkinSlices cached;
            if (_skinCache.TryGetValue(themeId, out cached)) return cached;

            try
            {
                string exeDir = Path.GetDirectoryName(typeof(LiquidGlassCapsule).Assembly.Location);
                if (string.IsNullOrEmpty(exeDir)) exeDir = AppDomain.CurrentDomain.BaseDirectory;
                string dir = Path.Combine(exeDir, "themes", themeId);
                string topP = Path.Combine(dir, "top.png");
                string midP = Path.Combine(dir, "mid.png");
                string botP = Path.Combine(dir, "bot.png");
                if (File.Exists(topP) && File.Exists(midP) && File.Exists(botP))
                {
                    SkinSlices s = new SkinSlices
                    {
                        Top = LoadFrozenPng(topP),
                        Mid = LoadFrozenPng(midP),
                        Bot = LoadFrozenPng(botP)
                    };
                    _skinCache[themeId] = s;
                    return s;
                }
            }
            catch { return null; }

            return null;
        }

        private static System.Collections.Generic.List<SkinSlices> GetAnimatedSkinFrames(string themeId)
        {
            if (string.IsNullOrWhiteSpace(themeId) ||
                string.Equals(themeId, "liquid-glass", StringComparison.OrdinalIgnoreCase) ||
                !AllowedThemeIds.Contains(themeId))
                return null;

            System.Collections.Generic.List<SkinSlices> cached;
            if (_animSkinCache.TryGetValue(themeId, out cached)) return cached;

            try
            {
                string exeDir = Path.GetDirectoryName(typeof(LiquidGlassCapsule).Assembly.Location);
                if (string.IsNullOrEmpty(exeDir)) exeDir = AppDomain.CurrentDomain.BaseDirectory;
                string dir = Path.Combine(exeDir, "themes", themeId);
                if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, "top_00.png")))
                {
                    System.Collections.Generic.List<SkinSlices> list = new System.Collections.Generic.List<SkinSlices>();
                    for (int i = 0; i < 200; i++)
                    {
                        string tag = i.ToString("D2");
                        string topP = Path.Combine(dir, "top_" + tag + ".png");
                        string midP = Path.Combine(dir, "mid_" + tag + ".png");
                        string botP = Path.Combine(dir, "bot_" + tag + ".png");
                        if (!File.Exists(topP) || !File.Exists(midP) || !File.Exists(botP)) break;
                        list.Add(new SkinSlices
                        {
                            Top = LoadFrozenPng(topP),
                            Mid = LoadFrozenPng(midP),
                            Bot = LoadFrozenPng(botP)
                        });
                    }
                    if (list.Count > 0)
                    {
                        _animSkinCache[themeId] = list;
                        return list;
                    }
                }
            }
            catch { return null; }

            return null;
        }

        private static BitmapSource LoadFrozenPng(string path)
        {
            BitmapImage bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(path, UriKind.Absolute);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        private void EnsureSkinLayout(double dipW, double dipH)
        {
            if (_skinLayer == null || _skinLayer.Visibility != Visibility.Visible) return;
            if (Math.Abs(dipW - _lastSkinW) < 0.5 && Math.Abs(dipH - _lastSkinH) < 0.5 && string.Equals(_lastSkinMode, _themeMode, StringComparison.Ordinal))
                return;

            System.Collections.Generic.List<SkinSlices> animFrames = GetAnimatedSkinFrames(_themeMode);
            SkinSlices slices = (animFrames != null && animFrames.Count > 0) ? animFrames[0] : GetSkinSlices(_themeMode);
            if (slices == null) return;

            _lastSkinW = dipW;
            _lastSkinH = dipH;
            _lastSkinMode = _themeMode;
            _skinLayer.Width = dipW;
            _skinLayer.Height = dipH;
            _skinFramesHost.Width = dipW;
            _skinFramesHost.Height = dipH;
            _skinFramesHost.Children.Clear();
            _skinLayer.Children.Clear();
            _skinLayer.Children.Add(_skinFramesHost);
            _skinTopImg = null;
            _skinMidImg = null;
            _skinBotImg = null;
            _lastAnimIdx = -1;
            _shimmerOrbA = null;
            _shimmerOrbB = null;

            double capScale = dipW / Math.Max(1.0, slices.Top.PixelWidth);
            double topH = Math.Min(dipH * 0.42, Math.Round(slices.Top.PixelHeight * capScale));
            double botH = Math.Min(dipH * 0.42, Math.Round(slices.Bot.PixelHeight * capScale));
            double midH = Math.Max(0.0, dipH - topH - botH);

            _skinTopImg = new System.Windows.Controls.Image
            {
                Source = slices.Top,
                Width = dipW,
                Height = topH,
                Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(_skinTopImg, BitmapScalingMode.HighQuality);
            _skinFramesHost.Children.Add(_skinTopImg);

            if (midH > 0.5)
            {
                _skinMidImg = new System.Windows.Controls.Image
                {
                    Source = slices.Mid,
                    Width = dipW,
                    Height = midH + 2.0,
                    Stretch = Stretch.Fill,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, topH - 1.0, 0, 0),
                    IsHitTestVisible = false
                };
                RenderOptions.SetBitmapScalingMode(_skinMidImg, BitmapScalingMode.HighQuality);
                _skinFramesHost.Children.Add(_skinMidImg);
            }

            _skinBotImg = new System.Windows.Controls.Image
            {
                Source = slices.Bot,
                Width = dipW,
                Height = botH,
                Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(_skinBotImg, BitmapScalingMode.HighQuality);
            _skinFramesHost.Children.Add(_skinBotImg);

            // Contour-following specular glint masked pixel-exact to the solid frame (Frost, Crystal, Brass)
            WpfColor? glintCol = GetShimmerColor(_themeMode);
            if (glintCol.HasValue)
            {
                WpfColor gc = glintCol.Value;
                RadialGradientBrush orbBrush = new RadialGradientBrush
                {
                    GradientOrigin = new WpfPoint(0.5, 0.5),
                    Center = new WpfPoint(0.5, 0.5),
                    RadiusX = 0.5,
                    RadiusY = 0.5
                };
                orbBrush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(215, 255, 255, 255), 0.0));
                orbBrush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(145, gc.R, gc.G, gc.B), 0.35));
                orbBrush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(40, gc.R, gc.G, gc.B), 0.72));
                orbBrush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0, gc.R, gc.G, gc.B), 1.0));
                orbBrush.Freeze();

                double orbSize = Math.Max(74.0, PillWidth * 1.05);
                _shimmerOrbA = new System.Windows.Shapes.Ellipse
                {
                    Width = orbSize,
                    Height = orbSize,
                    Fill = orbBrush,
                    IsHitTestVisible = false,
                    Opacity = 0.0
                };
                _shimmerOrbB = new System.Windows.Shapes.Ellipse
                {
                    Width = orbSize * 0.85,
                    Height = orbSize * 0.85,
                    Fill = orbBrush,
                    IsHitTestVisible = false,
                    Opacity = 0.0
                };

                Canvas shimmerClipHost = new Canvas
                {
                    Width = dipW,
                    Height = dipH,
                    ClipToBounds = false,
                    IsHitTestVisible = false,
                    OpacityMask = new VisualBrush(_skinFramesHost)
                    {
                        Stretch = Stretch.None,
                        Viewbox = new Rect(0, 0, dipW, dipH),
                        ViewboxUnits = BrushMappingMode.Absolute
                    }
                };
                shimmerClipHost.Children.Add(_shimmerOrbA);
                shimmerClipHost.Children.Add(_shimmerOrbB);
                _skinLayer.Children.Add(shimmerClipHost);
            }
        }

        private static WpfColor? GetShimmerColor(string themeId)
        {
            if (string.Equals(themeId, "ice-frost", StringComparison.OrdinalIgnoreCase))
                return WpfColor.FromRgb(210, 246, 255);
            if (string.Equals(themeId, "raw-crystal", StringComparison.OrdinalIgnoreCase))
                return WpfColor.FromRgb(242, 204, 255);
            if (string.Equals(themeId, "astrolabe", StringComparison.OrdinalIgnoreCase))
                return WpfColor.FromRgb(255, 224, 140);
            return null;
        }

        private WpfPoint SampleStadiumContour(double dipW, double dipH, double tNorm)
        {
            // Parametric point along the rounded pill contour: top arc -> right rail -> bottom arc -> left rail
            double cx = BulgePad + PillWidth * 0.5;
            double r = PillWidth * 0.44;
            double topCy = Math.Max(r + 12.0, 14.0 + r);
            double botCy = Math.Max(topCy + 2.0, dipH - 14.0 - r);
            double straightLen = Math.Max(1.0, botCy - topCy);
            double arcLen = Math.PI * r;
            double totalPerim = 2.0 * straightLen + 2.0 * arcLen;

            double s = ((tNorm % 1.0) + 1.0) % 1.0 * totalPerim;
            if (s < arcLen)
            {
                // Top semicircle: left (-PI) -> top (-PI/2) -> right (0)
                double ang = -Math.PI + (s / arcLen) * Math.PI;
                return new WpfPoint(cx + Math.Cos(ang) * r, topCy + Math.Sin(ang) * r);
            }
            s -= arcLen;
            if (s < straightLen)
            {
                // Right vertical rail: topCy -> botCy
                return new WpfPoint(cx + r, topCy + s);
            }
            s -= straightLen;
            if (s < arcLen)
            {
                // Bottom semicircle: right (0) -> bottom (PI/2) -> left (PI)
                double ang = (s / arcLen) * Math.PI;
                return new WpfPoint(cx + Math.Cos(ang) * r, botCy + Math.Sin(ang) * r);
            }
            s -= arcLen;
            // Left vertical rail: botCy -> topCy
            return new WpfPoint(cx - r, botCy - s);
        }

        private void UpdateSkinShimmer(double dipW, double dipH, double waveTime)
        {
            if (_shimmerOrbA == null || _shimmerOrbB == null) return;
            const double orbitSec = 6.5;
            double tA = (waveTime / orbitSec) % 1.0;
            double tB = (tA + 0.5) % 1.0;

            WpfPoint pA = SampleStadiumContour(dipW, dipH, tA);
            WpfPoint pB = SampleStadiumContour(dipW, dipH, tB);

            Canvas.SetLeft(_shimmerOrbA, pA.X - _shimmerOrbA.Width * 0.5);
            Canvas.SetTop(_shimmerOrbA, pA.Y - _shimmerOrbA.Height * 0.5);
            _shimmerOrbA.Opacity = 0.85;

            Canvas.SetLeft(_shimmerOrbB, pB.X - _shimmerOrbB.Width * 0.5);
            Canvas.SetTop(_shimmerOrbB, pB.Y - _shimmerOrbB.Height * 0.5);
            _shimmerOrbB.Opacity = 0.65;
        }

        public void SetInnerContent(UIElement child)
        {
            _contentHost.Children.Clear();
            if (child != null) _contentHost.Children.Add(child);
        }

        public void ApplyTheme(bool isLight)
        {
            _isLightTheme = isLight;
            if (_waterEffect != null)
            {
                Point4D cur = _waterEffect.TintInfo;
                _waterEffect.TintInfo = new Point4D(isLight ? 1.0 : 0.0, cur.Y, cur.Z, cur.W);
            }
            if (_lastSource == null)
            {
                _shaderRect.Fill = new SolidColorBrush(isLight
                    ? WpfColor.FromRgb(226, 238, 248)
                    : WpfColor.FromRgb(26, 36, 54));
            }
        }

        public void SetBackdropData(BackdropCaptureResult backdrop, double stripDipW, double stripDipH, Rect capsuleRectInStrip)
        {
            if (backdrop == null || backdrop.BackdropBitmap == null || stripDipW <= 0 || stripDipH <= 0)
            {
                _lastSource = null;
                return;
            }

            _isLightTheme = backdrop.IsLightTheme;
            if (_waterEffect != null)
            {
                Point4D cur = _waterEffect.TintInfo;
                _waterEffect.TintInfo = new Point4D(_isLightTheme ? 1.0 : 0.0, cur.Y, cur.Z, cur.W);
            }

            if (capsuleRectInStrip == _lastCrop && ReferenceEquals(_lastSource, backdrop.BackdropBitmap))
                return;

            _lastCrop = capsuleRectInStrip;
            _lastSource = backdrop.BackdropBitmap;

            BitmapSource src = backdrop.BackdropBitmap;
            int bw = src.PixelWidth;
            int bh = src.PixelHeight;
            if (bw < 4 || bh < 4) return;
            int rx = Math.Max(0, Math.Min(bw - 4, (int)Math.Round(capsuleRectInStrip.X / stripDipW * bw)));
            int ry = Math.Max(0, Math.Min(bh - 4, (int)Math.Round(capsuleRectInStrip.Y / stripDipH * bh)));
            int rw = Math.Max(4, Math.Min(bw - rx, (int)Math.Round(capsuleRectInStrip.Width / stripDipW * bw)));
            int rh = Math.Max(4, Math.Min(bh - ry, (int)Math.Round(capsuleRectInStrip.Height / stripDipH * bh)));

            try
            {
                CroppedBitmap cropped = new CroppedBitmap(src, new Int32Rect(rx, ry, rw, rh));
                cropped.Freeze();
                ImageBrush ib = new ImageBrush(cropped) { Stretch = Stretch.Fill };
                ib.Freeze();
                _shaderRect.Fill = ib;
            }
            catch
            {
                ImageBrush ib = new ImageBrush(src) { Stretch = Stretch.Fill };
                ib.Freeze();
                _shaderRect.Fill = ib;
            }
        }

        public void UpdateLiveBackdropPixels(
            byte[] stripBgra,
            int stripPxW,
            int stripPxH,
            int stripStride,
            double stripDipW,
            double stripDipH,
            Rect capsuleRectInStrip,
            bool isLightTheme)
        {
            if (stripBgra == null || stripPxW <= 4 || stripPxH <= 4 || stripStride < stripPxW * 4 || stripDipW <= 0 || stripDipH <= 0)
            {
                return;
            }

            _isLightTheme = isLightTheme;
            if (_waterEffect != null)
            {
                Point4D cur = _waterEffect.TintInfo;
                _waterEffect.TintInfo = new Point4D(isLightTheme ? 1.0 : 0.0, cur.Y, cur.Z, cur.W);
            }

            int rx = Math.Max(0, Math.Min(stripPxW - 4, (int)Math.Round(capsuleRectInStrip.X / stripDipW * stripPxW)));
            int ry = Math.Max(0, Math.Min(stripPxH - 4, (int)Math.Round(capsuleRectInStrip.Y / stripDipH * stripPxH)));
            int rw = Math.Max(4, Math.Min(stripPxW - rx, (int)Math.Round(capsuleRectInStrip.Width / stripDipW * stripPxW)));
            int rh = Math.Max(4, Math.Min(stripPxH - ry, (int)Math.Round(capsuleRectInStrip.Height / stripDipH * stripPxH)));

            if (_liveWb == null || _liveWbW != rw || _liveWbH != rh)
            {
                _liveWb = new WriteableBitmap(rw, rh, 96, 96, PixelFormats.Bgr32, null);
                _liveWbW = rw;
                _liveWbH = rh;
                _liveBrush = new ImageBrush(_liveWb) { Stretch = Stretch.Fill };
                _shaderRect.Fill = _liveBrush;
                _lastSource = null;
            }
            else if (!ReferenceEquals(_shaderRect.Fill, _liveBrush))
            {
                _shaderRect.Fill = _liveBrush;
                _lastSource = null;
            }

            long startOffsetL = (long)ry * stripStride + (long)rx * 4;
            long requiredEndL = startOffsetL + (long)(rh - 1) * stripStride + (long)rw * 4;
            if (startOffsetL < 0 || requiredEndL > stripBgra.Length || startOffsetL > int.MaxValue || requiredEndL > int.MaxValue) return;
            int startOffset = (int)startOffsetL;

            _liveWb.WritePixels(new Int32Rect(0, 0, rw, rh), stripBgra, stripStride, startOffset);
        }

        private static WpfBrush CreateCapsuleShapeMapBrush(int w, int h, double pillWidth, double bulgePad)
        {
            double vPad = 10.0;
            double domeR = Math.Min(pillWidth * 0.5, Math.Max(8.0, (h - vPad * 2.0) * 0.42));
            double yStart = vPad + domeR;
            double yEnd = Math.Max(yStart + 2.0, h - vPad - domeR);
            double midX = bulgePad + pillWidth * 0.5;
            double invDomeR = 1.0 / Math.Max(1.0, domeR);

            byte[] pixels = new byte[w * h * 4];
            for (int py = 0; py < h; py++)
            {
                double y = py + 0.5;
                double cy = Math.Max(yStart, Math.Min(yEnd, y));
                double dy = y - cy;
                for (int px = 0; px < w; px++)
                {
                    double x = px + 0.5;
                    double dx = x - midX;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    double sdf = domeR - dist;

                    double cov = Math.Max(0.0, Math.Min(1.0, sdf + 0.85));

                    // Prismal-style circular-arc height-field lens normals (clear center, strong edge meniscus)
                    double rNorm = Math.Min(1.0, dist * invDomeR);
                    double edgeT = Math.Max(0.0, Math.Min(1.0, (rNorm - 0.50) / 0.50));
                    double bend = 0.16 * rNorm + 0.84 * edgeT * edgeT;
                    double invD = 1.0 / Math.Max(1e-4, dist);
                    double nx = (dx * invD) * bend;
                    double ny = (dy * invD) * bend;

                    double dIn = Math.Max(0.0, sdf);
                    double rimDiff = (dIn - 3.0) / 3.5;
                    double rim = (sdf >= -1.5) ? Math.Exp(-rimDiff * rimDiff) : 0.0;

                    int off = (py * w + px) * 4;
                    pixels[off] = (byte)Math.Round(rim * 255.0);
                    pixels[off + 1] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((ny * 0.5 + 0.5) * 255.0)));
                    pixels[off + 2] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((nx * 0.5 + 0.5) * 255.0)));
                    pixels[off + 3] = (byte)Math.Round(cov * 255.0);
                }
            }

            BitmapSource bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            bmp.Freeze();

            ImageBrush brush = new ImageBrush(bmp)
            {
                Stretch = Stretch.Fill,
                Viewport = new Rect(0, 0, 1, 1),
                ViewportUnits = BrushMappingMode.RelativeToBoundingBox
            };
            brush.Freeze();
            return brush;
        }

        public void RenderFrame(double waveTime, double bulgeY, double bulgeAmp, bool force)
        {
            double dipW = ActualWidth;
            double dipH = ActualHeight;
            if (dipW <= 20 || dipH <= 20) return;

            _shaderRect.Width = dipW;
            _shaderRect.Height = dipH;

            if (_waterEffect != null)
            {
                int iw = Math.Max(16, (int)Math.Round(dipW));
                int ih = Math.Max(16, (int)Math.Round(dipH));
                if (iw != _bakedShapeW || ih != _bakedShapeH)
                {
                    _bakedShapeW = iw;
                    _bakedShapeH = ih;
                    _waterEffect.ShapeMap = CreateCapsuleShapeMapBrush(iw, ih, PillWidth, BulgePad);
                }
                double bulgeUvY = Math.Max(0.0, Math.Min(1.0, bulgeY / dipH));
                double bulgeStrength = Math.Max(0.0, Math.Min(0.24, bulgeAmp / Math.Max(18.0, PillWidth) * 1.45));

                double tileX = dipW / 180.0;
                double tileY = dipH / 340.0;
                double midUvX = (BulgePad + PillWidth * 0.5) / dipW;

                double period = 1.0 / 0.13;
                double wrappedTime = waveTime % period;
                if (wrappedTime < 0) wrappedTime += period;

                _waterEffect.FlowInfo = new Point4D(bulgeUvY, bulgeStrength, 0.0, tileY);
                _waterEffect.TintInfo = new Point4D(_isLightTheme ? 1.0 : 0.0, midUvX, tileX, 0.013);
                _waterEffect.Time = wrappedTime;
            }

            EnsureSkinLayout(dipW, dipH);
            UpdateAnimatedSkinFrame(waveTime);
            UpdateSkinShimmer(dipW, dipH, waveTime);
        }

        private void UpdateAnimatedSkinFrame(double waveTime)
        {
            if (_skinTopImg == null) return;
            System.Collections.Generic.List<SkinSlices> frames = GetAnimatedSkinFrames(_themeMode);
            if (frames == null || frames.Count == 0) return;

            int idx = (int)Math.Floor((Math.Max(0.0, waveTime) * 10.0) % frames.Count);
            if (idx == _lastAnimIdx) return;
            _lastAnimIdx = idx;

            SkinSlices f = frames[idx];
            _skinTopImg.Source = f.Top;
            if (_skinMidImg != null) _skinMidImg.Source = f.Mid;
            if (_skinBotImg != null) _skinBotImg.Source = f.Bot;
        }
    }
}
