using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

[assembly: ComVisible(false)]
[assembly: AssemblyVersion("1.0.0.0")]

namespace XCapture.ShellExtension
{
    [ComVisible(true)]
    [ComImport]
    [Guid("0000010E-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDataObject
    {
        void GetData(ref FORMATETC format, out STGMEDIUM medium);
        void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium);
        void QueryGetData(ref FORMATETC format);
        void GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut);
        void SetData(ref FORMATETC format, ref STGMEDIUM medium, bool release);
        void EnumFormatEtc(int direction, out IntPtr enumerator);
        void DAdvise(ref FORMATETC format, int flags, IntPtr adviseSink, out int connection);
        void DUnadvise(int connection);
        void EnumDAdvise(out IntPtr enumerator);
    }

    [ComVisible(true)]
    [ComImport]
    [Guid("000214E8-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellExtInit
    {
        void Initialize(IntPtr pidlFolder, IntPtr pDataObj, IntPtr hKeyProgId);
    }

    [ComVisible(true)]
    [ComImport]
    [Guid("000214E4-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        void InvokeCommand(IntPtr commandInfo);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint maxCount);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FORMATETC
    {
        public short cfFormat;
        public IntPtr ptd;
        public int dwAspect;
        public int lindex;
        public int tymed;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct STGMEDIUM
    {
        public int tymed;
        public IntPtr unionmember;
        public IntPtr pUnkForRelease;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeSize
    {
        public int cx;
        public int cy;
    }

    [ComImport]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, uint flags, out IntPtr image);
    }

    [ComVisible(true)]
    [Guid("6D6B5E0B-79B5-4A36-B1E7-9A7F243A11D4")]
    [ClassInterface(ClassInterfaceType.None)]
    public sealed class XCaptureContextMenu : IShellExtInit, IContextMenu
    {
        private const uint CmfDefaultOnly = 0x00000001;
        private const uint MfByPosition = 0x00000400;
        private const uint MfBitmap = 0x00000004;
        private const uint MfString = 0x00000000;
        private const uint GcsVerbA = 0x00000000;
        private const uint GcsHelpTextA = 0x00000001;
        private const uint GcsValidateA = 0x00000002;
        private const uint GcsVerbW = 0x00000004;
        private const uint GcsHelpTextW = 0x00000005;
        private const uint GcsValidateW = 0x00000006;
        private const int PreviewItemHeight = 176;
        private const int ItemWidth = 340;

        private string _filePath = string.Empty;
        private Bitmap _thumbnail;
        private IntPtr _previewBitmapHandle;
        private uint _previewCommandId;
        private uint _openCommandId;
        private bool _isVideo;

        ~XCaptureContextMenu()
        {
            DisposeThumbnail();
        }

        public void Initialize(IntPtr pidlFolder, IntPtr pDataObj, IntPtr hKeyProgId)
        {
            _filePath = string.Empty;
            _isVideo = false;
            DisposeThumbnail();

            if (pDataObj == IntPtr.Zero)
            {
                return;
            }

            IDataObject dataObject = null;
            try
            {
                dataObject = (IDataObject)Marshal.GetObjectForIUnknown(pDataObj);
                var format = new FORMATETC
                {
                    cfFormat = 15,
                    ptd = IntPtr.Zero,
                    dwAspect = 1,
                    lindex = -1,
                    tymed = 1
                };

                STGMEDIUM medium;
                dataObject.GetData(ref format, out medium);
                try
                {
                    if (medium.tymed == 1 && medium.unionmember != IntPtr.Zero)
                    {
                        var length = DragQueryFile(medium.unionmember, 0, null, 0);
                        if (length > 0)
                        {
                            var buffer = new StringBuilder((int)length + 1);
                            DragQueryFile(medium.unionmember, 0, buffer, buffer.Capacity);
                            _filePath = buffer.ToString();
                        }
                    }
                }
                finally
                {
                    ReleaseStgMedium(ref medium);
                }
            }
            catch
            {
                _filePath = string.Empty;
            }
            finally
            {
                if (dataObject != null && Marshal.IsComObject(dataObject))
                {
                    Marshal.ReleaseComObject(dataObject);
                }
            }

            _isVideo = IsSupportedVideoPath(_filePath);
            if (!IsSupportedImagePath(_filePath) && !_isVideo)
            {
                _filePath = string.Empty;
            }
        }

        private static bool IsSupportedImagePath(string path)
        {
            var extension = Path.GetExtension(path);
            return extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".gif", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".tif", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".psd", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".svg", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSupportedVideoPath(string path)
        {
            var extension = Path.GetExtension(path);
            return extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".mov", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".avi", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".wmv", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".m4v", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".webm", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".mpeg", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".mpg", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".3gp", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".mts", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".m2ts", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".ts", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".vob", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".flv", StringComparison.OrdinalIgnoreCase);
        }

        [PreserveSig]
        public int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags)
        {
            if ((uFlags & CmfDefaultOnly) != 0 || string.IsNullOrEmpty(_filePath))
            {
                return 0;
            }

            _openCommandId = idCmdFirst;
            _previewCommandId = idCmdFirst + 1;
            var actionText = _isVideo ? "동영상 열기" : "XCapture로 보기";
            if (!InsertMenuText(hMenu, indexMenu, MfByPosition | MfString, new UIntPtr(_openCommandId), actionText))
            {
                return unchecked((int)0x80004005);
            }

            EnsureThumbnail();
            if (_thumbnail != null)
            {
                _previewBitmapHandle = _thumbnail.GetHbitmap(Color.White);
            }

            var previewInserted = _previewBitmapHandle != IntPtr.Zero
                && InsertMenuBitmap(hMenu, indexMenu + 1, MfByPosition | MfBitmap, new UIntPtr(_previewCommandId), _previewBitmapHandle);
            if (previewInserted)
            {
                return 2;
            }

            if (_previewBitmapHandle != IntPtr.Zero)
            {
                DeleteObject(_previewBitmapHandle);
                _previewBitmapHandle = IntPtr.Zero;
            }

            return 1;
        }

        public void InvokeCommand(IntPtr commandInfo)
        {
            if (commandInfo == IntPtr.Zero || string.IsNullOrEmpty(_filePath))
            {
                return;
            }

            var verbOffset = IntPtr.Size == 8 ? 16 : 12;
            var verb = Marshal.ReadIntPtr(commandInfo, verbOffset);
            var commandOffset = verb.ToInt64();
            if (commandOffset < 0 || commandOffset > 1)
            {
                return;
            }

            if (_isVideo)
            {
                Process.Start(new ProcessStartInfo { FileName = _filePath, UseShellExecute = true });
                return;
            }

            var executable = Path.Combine(Path.GetDirectoryName(typeof(XCaptureContextMenu).Assembly.Location) ?? string.Empty, "XCapture.exe");
            if (!File.Exists(executable))
            {
                return;
            }

            Process.Start(executable, "\"" + _filePath.Replace("\"", "\"\"") + "\"");
        }

        [PreserveSig]
        public int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax)
        {
            var commandOffset = idCmd.ToUInt64();
            if (commandOffset > 1)
            {
                return 1;
            }

            if (uType == GcsValidateA || uType == GcsValidateW)
            {
                return 0;
            }

            if (pszName == IntPtr.Zero || cchMax == 0)
            {
                return unchecked((int)0x80070057);
            }

            string text;
            if (uType == GcsVerbA || uType == GcsVerbW)
            {
                text = commandOffset == 0 ? "xcapture_view" : "xcapture_preview";
            }
            else if (uType == GcsHelpTextA || uType == GcsHelpTextW)
            {
                text = commandOffset == 0 ? "XCapture에서 이미지 열기" : "이미지 미리보기";
            }
            else
            {
                return unchecked((int)0x80004001);
            }

            if (uType == GcsVerbW || uType == GcsHelpTextW)
            {
                WriteWideString(pszName, cchMax, text);
            }
            else
            {
                WriteAnsiString(pszName, cchMax, text);
            }

            return 0;
        }

        private static void WriteWideString(IntPtr destination, uint capacity, string value)
        {
            var count = Math.Min(value.Length, checked((int)capacity) - 1);
            for (var index = 0; index < count; index++)
            {
                Marshal.WriteInt16(destination, index * sizeof(char), value[index]);
            }
            Marshal.WriteInt16(destination, count * sizeof(char), 0);
        }

        private static void WriteAnsiString(IntPtr destination, uint capacity, string value)
        {
            var encoded = Encoding.Default.GetBytes(value);
            var count = Math.Min(encoded.Length, checked((int)capacity) - 1);
            if (count > 0)
            {
                Marshal.Copy(encoded, 0, destination, count);
            }
            Marshal.WriteByte(destination, count, 0);
        }

        private void EnsureThumbnail()
        {
            if (_thumbnail != null || string.IsNullOrEmpty(_filePath))
            {
                return;
            }

            try
            {
                using (var source = LoadPreviewImage(_filePath))
                {
                    if (source == null)
                    {
                        return;
                    }

                    var size = FitInside(source.Size, new Rectangle(0, 0, ItemWidth - 18, PreviewItemHeight - 34));
                    _thumbnail = new Bitmap(size.Width, size.Height);
                    using (var graphics = Graphics.FromImage(_thumbnail))
                    {
                        graphics.Clear(Color.White);
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.DrawImage(source, new Rectangle(0, 0, size.Width, size.Height));
                    }
                }
            }
            catch
            {
                _thumbnail = null;
            }
        }

        private static Image LoadPreviewImage(string path)
        {
            if (IsSupportedVideoPath(path))
            {
                return LoadCachedShellThumbnail(path);
            }

            if (IsSvgDocument(path))
            {
                return LoadCachedSvgThumbnail(path) ?? LoadCachedShellThumbnail(path);
            }

            try
            {
                return Image.FromFile(path);
            }
            catch
            {
                Image image = PsdImageDecoder.TryLoad(path);
                return image ?? LoadCachedShellThumbnail(path);
            }
        }

        private static bool IsSvgDocument(string path)
        {
            if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            try
            {
                using (var reader = new StreamReader(path, Encoding.UTF8, true))
                {
                    var header = new char[4096];
                    var length = reader.ReadBlock(header, 0, header.Length);
                    return new string(header, 0, length).IndexOf("<svg", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        private static Image LoadCachedSvgThumbnail(string path)
        {
            var executable = Path.Combine(Path.GetDirectoryName(typeof(XCaptureContextMenu).Assembly.Location) ?? string.Empty, "XCapture.exe");
            if (!File.Exists(executable))
            {
                return null;
            }

            string cachePath;
            try
            {
                var file = new FileInfo(path);
                var cacheKey = string.Concat(path.ToUpperInvariant(), "|", file.Length, "|", file.LastWriteTimeUtc.Ticks);
                using (var sha = SHA256.Create())
                {
                    var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(cacheKey));
                    var fileName = BitConverter.ToString(hash).Replace("-", string.Empty) + ".png";
                    var cacheDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XCapture", "ShellPreviewCache");
                    Directory.CreateDirectory(cacheDirectory);
                    cachePath = Path.Combine(cacheDirectory, fileName);
                }

                if (!File.Exists(cachePath))
                {
                    var temporaryPath = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp.png";
                    try
                    {
                        var startInfo = new ProcessStartInfo
                        {
                            FileName = executable,
                            Arguments = "--render-shell-preview " + QuoteArgument(path) + " " + QuoteArgument(temporaryPath),
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WindowStyle = ProcessWindowStyle.Hidden
                        };

                        using (var process = Process.Start(startInfo))
                        {
                            if (process == null || !process.WaitForExit(10000) || process.ExitCode != 0 || !File.Exists(temporaryPath))
                            {
                                if (process != null && !process.HasExited)
                                {
                                    process.Kill();
                                }
                                return null;
                            }
                        }

                        File.Move(temporaryPath, cachePath);
                    }
                    finally
                    {
                        if (File.Exists(temporaryPath))
                        {
                            File.Delete(temporaryPath);
                        }
                    }
                }

                using (var cachedImage = Image.FromFile(cachePath))
                {
                    return new Bitmap(cachedImage);
                }
            }
            catch
            {
                return null;
            }
        }

        private static string QuoteArgument(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static Image LoadCachedShellThumbnail(string path)
        {
            IShellItemImageFactory factory = null;
            IntPtr bitmapHandle = IntPtr.Zero;
            try
            {
                var interfaceId = new Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B");
                var result = SHCreateItemFromParsingName(path, IntPtr.Zero, ref interfaceId, out factory);
                if (result < 0 || factory == null)
                {
                    return null;
                }

                var size = new NativeSize { cx = ItemWidth - 18, cy = PreviewItemHeight - 34 };
                const uint thumbnailOnlyCached = 0x00000018; // SIIGBF_THUMBNAILONLY | SIIGBF_INCACHEONLY
                result = factory.GetImage(size, thumbnailOnlyCached, out bitmapHandle);
                if (result < 0 || bitmapHandle == IntPtr.Zero)
                {
                    return null;
                }

                return Image.FromHbitmap(bitmapHandle);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (bitmapHandle != IntPtr.Zero)
                {
                    DeleteObject(bitmapHandle);
                }

                if (factory != null && Marshal.IsComObject(factory))
                {
                    Marshal.ReleaseComObject(factory);
                }
            }
        }

        private static Rectangle FitInside(Size source, Rectangle bounds)
        {
            if (source.Width <= 0 || source.Height <= 0)
            {
                return new Rectangle(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            }

            var scale = Math.Min((double)bounds.Width / source.Width, (double)bounds.Height / source.Height);
            var width = Math.Max(1, (int)Math.Round(source.Width * scale));
            var height = Math.Max(1, (int)Math.Round(source.Height * scale));
            return new Rectangle(bounds.Left + (bounds.Width - width) / 2, bounds.Top + (bounds.Height - height) / 2, width, height);
        }

        private void DisposeThumbnail()
        {
            if (_previewBitmapHandle != IntPtr.Zero)
            {
                DeleteObject(_previewBitmapHandle);
                _previewBitmapHandle = IntPtr.Zero;
            }

            if (_thumbnail == null)
            {
                return;
            }

            _thumbnail.Dispose();
            _thumbnail = null;
        }

        [DllImport("user32.dll", EntryPoint = "InsertMenuW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InsertMenuText(IntPtr hMenu, uint position, uint flags, UIntPtr commandId, string text);

        [DllImport("user32.dll", EntryPoint = "InsertMenuW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InsertMenuBitmap(IntPtr hMenu, uint position, uint flags, UIntPtr commandId, IntPtr bitmap);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr objectHandle);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint DragQueryFile(IntPtr hDrop, uint file, StringBuilder fileName, int bufferSize);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid interfaceId, out IShellItemImageFactory imageFactory);

        [DllImport("ole32.dll")]
        private static extern void ReleaseStgMedium(ref STGMEDIUM medium);

    }

    internal static class PsdImageDecoder
    {
        public static Bitmap TryLoad(string path)
        {
            if (!Path.GetExtension(path).Equals(".psd", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            try
            {
                using (var stream = File.OpenRead(path))
                using (var reader = new BinaryReader(stream))
                {
                    if (ReadAscii(reader, 4) != "8BPS" || ReadUInt16(reader) != 1)
                    {
                        return null;
                    }

                    reader.ReadBytes(6);
                    var channels = ReadUInt16(reader);
                    var height = ReadUInt32(reader);
                    var width = ReadUInt32(reader);
                    var depth = ReadUInt16(reader);
                    var colorMode = ReadUInt16(reader);
                    if (colorMode != 3 || (depth != 8 && depth != 16) || width == 0 || height == 0 || width > 12000 || height > 12000 || (ulong)width * height > 60000000)
                    {
                        return null;
                    }

                    Skip(reader, ReadUInt32(reader));
                    Skip(reader, ReadUInt32(reader));
                    Skip(reader, ReadUInt32(reader));

                    var compression = ReadUInt16(reader);
                    if (compression != 0 && compression != 1)
                    {
                        return null;
                    }

                    var rowCounts = compression == 1 ? ReadRowCounts(reader, channels, height) : null;
                    var pixelCount = checked((int)((ulong)width * height));
                    var red = new byte[pixelCount];
                    var green = new byte[pixelCount];
                    var blue = new byte[pixelCount];
                    var bytesPerSample = depth == 16 ? 2 : 1;

                    for (var channel = 0; channel < channels; channel++)
                    {
                        var target = channel == 0 ? red : channel == 1 ? green : channel == 2 ? blue : null;
                        for (var row = 0; row < height; row++)
                        {
                            var expectedBytes = checked((int)width * bytesPerSample);
                            byte[] rowBytes;
                            if (compression == 0)
                            {
                                rowBytes = reader.ReadBytes(expectedBytes);
                                if (rowBytes.Length != expectedBytes)
                                {
                                    return null;
                                }
                            }
                            else
                            {
                                var encodedLength = rowCounts[channel * height + row];
                                var encoded = reader.ReadBytes(encodedLength);
                                if (encoded.Length != encodedLength)
                                {
                                    return null;
                                }

                                rowBytes = UnpackBits(encoded, expectedBytes);
                                if (rowBytes == null)
                                {
                                    return null;
                                }
                            }

                            if (target != null)
                            {
                                var offset = row * (int)width;
                                for (var column = 0; column < width; column++)
                                {
                                    target[offset + column] = rowBytes[column * bytesPerSample];
                                }
                            }
                        }
                    }

                    var pixels = new byte[checked(pixelCount * 4)];
                    for (var index = 0; index < pixelCount; index++)
                    {
                        var pixel = index * 4;
                        pixels[pixel] = blue[index];
                        pixels[pixel + 1] = green[index];
                        pixels[pixel + 2] = red[index];
                        pixels[pixel + 3] = 255;
                    }

                    var bitmap = new Bitmap((int)width, (int)height, PixelFormat.Format32bppArgb);
                    var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                    }
                    finally
                    {
                        bitmap.UnlockBits(data);
                    }

                    return bitmap;
                }
            }
            catch
            {
                return null;
            }
        }

        private static ushort[] ReadRowCounts(BinaryReader reader, ushort channels, uint height)
        {
            var counts = new ushort[checked(channels * (int)height)];
            for (var index = 0; index < counts.Length; index++)
            {
                counts[index] = ReadUInt16(reader);
            }

            return counts;
        }

        private static byte[] UnpackBits(byte[] encoded, int expectedLength)
        {
            var output = new byte[expectedLength];
            var input = 0;
            var position = 0;
            while (input < encoded.Length && position < expectedLength)
            {
                var control = (sbyte)encoded[input++];
                if (control >= 0)
                {
                    var count = control + 1;
                    if (input + count > encoded.Length || position + count > expectedLength)
                    {
                        return null;
                    }

                    Buffer.BlockCopy(encoded, input, output, position, count);
                    input += count;
                    position += count;
                }
                else if (control >= -127)
                {
                    var count = 1 - control;
                    if (input >= encoded.Length || position + count > expectedLength)
                    {
                        return null;
                    }

                    for (var repeat = 0; repeat < count; repeat++)
                    {
                        output[position++] = encoded[input];
                    }

                    input++;
                }
            }

            return position == expectedLength ? output : null;
        }

        private static string ReadAscii(BinaryReader reader, int count)
        {
            return Encoding.ASCII.GetString(reader.ReadBytes(count));
        }

        private static ushort ReadUInt16(BinaryReader reader)
        {
            var high = reader.ReadByte();
            var low = reader.ReadByte();
            return (ushort)((high << 8) | low);
        }

        private static uint ReadUInt32(BinaryReader reader)
        {
            var first = reader.ReadByte();
            var second = reader.ReadByte();
            var third = reader.ReadByte();
            var fourth = reader.ReadByte();
            return ((uint)first << 24) | ((uint)second << 16) | ((uint)third << 8) | fourth;
        }

        private static void Skip(BinaryReader reader, uint length)
        {
            if (length > 0)
            {
                reader.BaseStream.Seek(length, SeekOrigin.Current);
            }
        }
    }
}
