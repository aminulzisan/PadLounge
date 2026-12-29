using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PadLounge.Core;

namespace PadLounge.Library
{
    internal sealed class Art
    {
        public BitmapSource Image;
        public double Light;
    }

    /// <summary>Loads covers, backgrounds and icons on a worker thread, newest request first, with memory and disk caches.</summary>
    internal sealed class ArtService : IDisposable
    {
        sealed class Request { public string Key, File, Icon; public int Width; public bool OnlyCache; }

        readonly string _iconCache;
        readonly Dispatcher _ui;
        readonly BlockingCollection<Request> _queue = new(new ConcurrentStack<Request>());
        // Both dictionaries are only touched on the UI thread.
        readonly Dictionary<string, Art> _ready = new();
        readonly Dictionary<string, List<Action<Art>>> _waiting = new();

        public ArtService(string dataDir, Dispatcher ui)
        {
            _ui = ui;
            _iconCache = Path.Combine(dataDir, "icons");
            Directory.CreateDirectory(_iconCache);
            var worker = new Thread(Work) { IsBackground = true, Name = "Artwork", Priority = ThreadPriority.BelowNormal };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        public void GetFile(string file, int width, Action<Art> done) => Get(new Request { Key = file + "|" + width, File = file, Width = width }, done);
        public void GetIcon(string source, Action<Art> done) => Get(new Request { Key = "icon|" + source, Icon = source }, done);

        /// <summary>Extracts icons to disk ahead of time. Anything the screen asks for still goes first.</summary>
        public void Warm(IEnumerable<string> sources)
        {
            foreach (var source in sources) if (!File.Exists(CachePath(source))) _queue.Add(new Request { Icon = source, OnlyCache = true });
        }

        string CachePath(string source)
        {
            using var sha = SHA1.Create();
            return Path.Combine(_iconCache, BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(source))).Replace("-", "") + ".png");
        }

        void Get(Request request, Action<Art> done)
        {
            if (_ready.TryGetValue(request.Key, out var art)) { done(art); return; }
            if (_waiting.TryGetValue(request.Key, out var list)) { list.Add(done); return; }
            _waiting[request.Key] = new List<Action<Art>> { done };
            _queue.Add(request);
        }

        void Work()
        {
            foreach (var request in _queue.GetConsumingEnumerable())
            {
                Art art = null;
                try { art = request.File != null ? LoadFile(request.File, request.Width) : LoadIcon(request.Icon); }
                catch (Exception ex) { Log.Error("Artwork " + (request.File ?? request.Icon), ex); }
                if (request.OnlyCache) continue;
                _ui.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    // Full-size backgrounds are large, so keep only the small images in memory.
                    if (request.File == null || request.Width is > 0 and <= 800) _ready[request.Key] = art;
                    var callbacks = _waiting[request.Key];
                    _waiting.Remove(request.Key);
                    foreach (var callback in callbacks) callback(art);
                }));
            }
        }

        static Art LoadFile(string file, int width)
        {
            var image = Decode(file, width);
            return new Art { Image = image, Light = Brightness(image) };
        }

        static BitmapSource Decode(string file, int width)
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 0) b.DecodePixelWidth = width;
            b.UriSource = new Uri(file);
            b.EndInit();
            b.Freeze();
            return b;
        }

        Art LoadIcon(string source)
        {
            var cached = CachePath(source);
            BitmapSource icon = null;
            if (File.Exists(cached))
            {
                try { icon = Decode(cached, 0); }
                catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is FileFormatException) { File.Delete(cached); }
            }
            if (icon == null)
            {
                icon = ShellIcon(source, 256);
                if (icon == null) return null;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(icon));
                using var stream = File.Create(cached);
                encoder.Save(stream);
            }
            return new Art { Image = icon };
        }

        /// <summary>How bright an image is on the whole, 0 to 1, so text laid over it can be kept readable.</summary>
        internal static double Brightness(BitmapSource image)
        {
            var scale = 32.0 / Math.Max(image.PixelWidth, image.PixelHeight);
            BitmapSource small = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
            small = new FormatConvertedBitmap(small, PixelFormats.Bgr32, null, 0);
            var stride = small.PixelWidth * 4;
            var px = new byte[stride * small.PixelHeight];
            small.CopyPixels(px, stride, 0);
            double sum = 0;
            for (int i = 0; i < px.Length; i += 4) sum += 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
            return sum / (px.Length / 4) / 255;
        }

        public void Dispose() => _queue.CompleteAdding();

        // ---- Shell icons -----------------------------------------------------------------------------------------

        [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap); }

        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int Width, Height; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public IntPtr Bits; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, Used, Important; public int Mask0, Mask1, Mask2; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAP b);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        static BitmapSource ShellIcon(string source, int size)
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(source, IntPtr.Zero, ref iid, out var item) != 0 || item == null) return null;
            var bitmap = IntPtr.Zero;
            try
            {
                // 4 asks for the icon itself, never a thumbnail of the file's contents.
                if (((IShellItemImageFactory)item).GetImage(new SIZE { Width = size, Height = size }, 4, out bitmap) != 0) return null;
                GetObject(bitmap, Marshal.SizeOf(typeof(BITMAP)), out var info);
                int w = info.Width, h = Math.Abs(info.Height), stride = w * 4;
                var bits = new byte[stride * h];
                var header = new BITMAPINFOHEADER { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
                var dc = GetDC(IntPtr.Zero);
                try { GetDIBits(dc, bitmap, 0, (uint)h, bits, ref header, 0); }
                finally { ReleaseDC(IntPtr.Zero, dc); }

                var box = VisibleBounds(bits, w, h);
                if (box.IsEmpty) return null;
                BitmapSource image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bits, stride);
                // Small icons come back centred in a large empty square: crop to what is actually drawn.
                if (box.Width < w || box.Height < h) image = new CroppedBitmap(image, box);
                image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
                image.Freeze();
                return image;
            }
            finally
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                Marshal.ReleaseComObject(item);
            }
        }

        internal static Int32Rect VisibleBounds(byte[] bits, int w, int h)
        {
            bool Drawn(int x, int y) => bits[(y * w + x) * 4 + 3] >= 12;
            var (left, top, right, bottom) = (0, 0, w - 1, h - 1);
            bool Shrink()
            {
                int l = right + 1, t = bottom + 1, r = -1, b = -1;
                for (int y = top; y <= bottom; y++)
                    for (int x = left; x <= right; x++)
                    {
                        if (!Drawn(x, y)) continue;
                        if (x < l) l = x;
                        if (x > r) r = x;
                        if (y < t) t = y;
                        if (y > b) b = y;
                    }
                (left, top, right, bottom) = (l, t, r, b);
                return r >= 0;
            }
            // How much of the rectangle's outline, this far in from the edge, is drawn.
            double Outline(int inset)
            {
                int l = left + inset, t = top + inset, r = right - inset, b = bottom - inset, drawn = 0, all = 0;
                for (int x = l; x <= r; x++) { all += 2; if (Drawn(x, t)) drawn++; if (Drawn(x, b)) drawn++; }
                for (int y = t; y <= b; y++) { all += 2; if (Drawn(l, y)) drawn++; if (Drawn(r, y)) drawn++; }
                return drawn / (double)all;
            }

            if (!Shrink()) return Int32Rect.Empty;
            // Windows puts a thin frame around icons that only exist in small sizes. Look inside it.
            const int Frame = 5;
            if (right - left > 100 && bottom - top > 100 && Outline(0) > 0.9 && Outline(Frame) < 0.02)
            {
                var framed = (left, top, right, bottom);
                (left, top, right, bottom) = (left + Frame, top + Frame, right - Frame, bottom - Frame);
                if (!Shrink()) (left, top, right, bottom) = framed;
            }
            // Stay square and centred so logos keep their proportions.
            var side = Math.Max(right - left, bottom - top) + 1;
            var cx = (left + right + 1) / 2;
            var cy = (top + bottom + 1) / 2;
            left = MathX.Clamp(cx - side / 2, 0, w - Math.Min(side, w));
            top = MathX.Clamp(cy - side / 2, 0, h - Math.Min(side, h));
            return new Int32Rect(left, top, Math.Min(side, w), Math.Min(side, h));
        }
    }
}
