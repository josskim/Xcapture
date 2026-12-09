using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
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
        void GetCommandString(uint idCmd, uint type, IntPtr reserved, StringBuilder name, uint maxCount);
    }

    [ComVisible(true)]
    [ComImport]
    [Guid("000214F4-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IContextMenu2 : IContextMenu
    {
        [PreserveSig] int HandleMenuMsg(uint message, IntPtr wParam, IntPtr lParam);
    }

    [ComVisible(true)]
    [ComImport]
    [Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IContextMenu3 : IContextMenu2
    {
        [PreserveSig] int HandleMenuMsg2(uint message, IntPtr wParam, IntPtr lParam, IntPtr result);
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

    [ComVisible(true)]
    [Guid("6D6B5E0B-79B5-4A36-B1E7-9A7F243A11D4")]
    [ClassInterface(ClassInterfaceType.None)]
    public sealed class XCaptureContextMenu : IShellExtInit, IContextMenu, IContextMenu2, IContextMenu3
    {
        private const uint CmfDefaultOnly = 0x00000001;
        private const uint MfByPosition = 0x00000400;
        private const uint MfOwnerDraw = 0x00000100;
        private const uint WmDrawItem = 0x002B;
        private const uint WmMeasureItem = 0x002C;
        private const uint OdSelected = 0x0001;
        private const int PreviewItemHeight = 176;
        private const int ActionItemHeight = 36;
        private const int ItemWidth = 340;

        private string _filePath = string.Empty;
        private Bitmap _thumbnail;
        private uint _previewCommandId;
        private uint _openCommandId;

        public void Initialize(IntPtr pidlFolder, IntPtr pDataObj, IntPtr hKeyProgId)
        {
            _filePath = string.Empty;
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

            if (!IsSupportedImagePath(_filePath))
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
                || extension.Equals(".psd", StringComparison.OrdinalIgnoreCase);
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
            if (!InsertMenu(hMenu, indexMenu, MfByPosition | MfOwnerDraw, new UIntPtr(_openCommandId), IntPtr.Zero))
            {
                return unchecked((int)0x80004005);
            }

            if (!InsertMenu(hMenu, indexMenu + 1, MfByPosition | MfOwnerDraw, new UIntPtr(_previewCommandId), IntPtr.Zero))
            {
                return unchecked((int)0x80004005);
            }

            return 2;
        }

        public void InvokeCommand(IntPtr commandInfo)
        {
            if (commandInfo == IntPtr.Zero || string.IsNullOrEmpty(_filePath))
            {
                return;
            }

            var verbOffset = IntPtr.Size == 8 ? 16 : 12;
            var verb = Marshal.ReadIntPtr(commandInfo, verbOffset);
            var command = verb == IntPtr.Zero ? 0 : Marshal.ReadInt16(verb);
            if (command != 0 && command != 1)
            {
                return;
            }

            var executable = Path.Combine(Path.GetDirectoryName(typeof(XCaptureContextMenu).Assembly.Location) ?? string.Empty, "XCapture.exe");
            if (!File.Exists(executable))
            {
                return;
            }

            Process.Start(executable, "\"" + _filePath.Replace("\"", "\"\"") + "\"");
        }

        public void GetCommandString(uint idCmd, uint uType, IntPtr pReserved, StringBuilder pszName, uint cchMax)
        {
            if (pszName == null || cchMax == 0)
            {
                return;
            }

            var text = idCmd == 0 ? "XCapture로 보기" : "이미지 미리보기";
            pszName.Append(text.Length >= cchMax ? text.Substring(0, (int)cchMax - 1) : text);
        }

        [PreserveSig]
        public int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam)
        {
            return HandleMenuMessage(uMsg, wParam, lParam);
        }

        [PreserveSig]
        public int HandleMenuMsg2(uint uMsg, IntPtr wParam, IntPtr lParam, IntPtr plResult)
        {
            var result = HandleMenuMessage(uMsg, wParam, lParam);
            if (plResult != IntPtr.Zero)
            {
                Marshal.WriteInt32(plResult, result);
            }

            return result;
        }

        private int HandleMenuMessage(uint message, IntPtr wParam, IntPtr lParam)
        {
            if (message == WmMeasureItem && lParam != IntPtr.Zero)
            {
                var measure = (MEASUREITEMSTRUCT)Marshal.PtrToStructure(lParam, typeof(MEASUREITEMSTRUCT));
                if (measure.itemID != _previewCommandId && measure.itemID != _openCommandId)
                {
                    return 1;
                }

                measure.itemWidth = ItemWidth;
                measure.itemHeight = (uint)(measure.itemID == _previewCommandId ? PreviewItemHeight : ActionItemHeight);
                Marshal.StructureToPtr(measure, lParam, false);
                return 0;
            }

            if (message == WmDrawItem && lParam != IntPtr.Zero)
            {
                var draw = (DRAWITEMSTRUCT)Marshal.PtrToStructure(lParam, typeof(DRAWITEMSTRUCT));
                if ((draw.itemID != _previewCommandId && draw.itemID != _openCommandId) || draw.hDC == IntPtr.Zero)
                {
                    return 1;
                }

                if (draw.itemID == _previewCommandId)
                {
                    DrawPreviewItem(draw);
                }
                else
                {
                    DrawActionItem(draw);
                }
                return 0;
            }

            return 1;
        }

        private void DrawPreviewItem(DRAWITEMSTRUCT draw)
        {
            var selected = (draw.itemState & OdSelected) != 0;
            using (var graphics = Graphics.FromHdc(draw.hDC))
            using (var background = new SolidBrush(selected ? SystemColors.Highlight : SystemColors.Menu))
            using (var previewBackground = new SolidBrush(Color.White))
            using (var border = new Pen(selected ? SystemColors.HighlightText : SystemColors.ControlDark))
            using (var titleBrush = new SolidBrush(selected ? SystemColors.HighlightText : SystemColors.MenuText))
            using (var detailBrush = new SolidBrush(selected ? SystemColors.HighlightText : SystemColors.GrayText))
            using (var detailFont = new Font(SystemFonts.MenuFont, FontStyle.Regular))
            {
                var bounds = new Rectangle(draw.rcItem.left, draw.rcItem.top, draw.rcItem.right - draw.rcItem.left, draw.rcItem.bottom - draw.rcItem.top);
                graphics.FillRectangle(background, bounds);

                var imageBounds = new Rectangle(bounds.Left + 8, bounds.Top + 8, bounds.Width - 16, bounds.Height - 32);
                graphics.FillRectangle(previewBackground, imageBounds);
                graphics.DrawRectangle(border, imageBounds);
                EnsureThumbnail();
                if (_thumbnail != null)
                {
                    var destination = FitInside(_thumbnail.Size, new Rectangle(imageBounds.Left + 1, imageBounds.Top + 1, imageBounds.Width - 1, imageBounds.Height - 1));
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(_thumbnail, destination);
                }
                graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                graphics.DrawString("이미지 미리보기 · " + Path.GetFileName(_filePath), detailFont, titleBrush, bounds.Left + 8, bounds.Bottom - 20);
            }
        }

        private void DrawActionItem(DRAWITEMSTRUCT draw)
        {
            var selected = (draw.itemState & OdSelected) != 0;
            using (var graphics = Graphics.FromHdc(draw.hDC))
            using (var background = new SolidBrush(selected ? SystemColors.Highlight : SystemColors.Menu))
            using (var titleBrush = new SolidBrush(selected ? SystemColors.HighlightText : SystemColors.MenuText))
            using (var titleFont = new Font(SystemFonts.MenuFont, FontStyle.Bold))
            {
                var bounds = new Rectangle(draw.rcItem.left, draw.rcItem.top, draw.rcItem.right - draw.rcItem.left, draw.rcItem.bottom - draw.rcItem.top);
                graphics.FillRectangle(background, bounds);
                graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                graphics.DrawString("XCapture로 보기", titleFont, titleBrush, bounds.Left + 12, bounds.Top + 9);
            }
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
            try
            {
                return Image.FromFile(path);
            }
            catch
            {
                return PsdImageDecoder.TryLoad(path);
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
            if (_thumbnail == null)
            {
                return;
            }

            _thumbnail.Dispose();
            _thumbnail = null;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool InsertMenu(IntPtr hMenu, uint position, uint flags, UIntPtr newItem, IntPtr newItemData);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint DragQueryFile(IntPtr hDrop, uint file, StringBuilder fileName, int bufferSize);

        [DllImport("ole32.dll")]
        private static extern void ReleaseStgMedium(ref STGMEDIUM medium);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEASUREITEMSTRUCT
        {
            public uint ctlType;
            public uint ctlID;
            public uint itemID;
            public uint itemWidth;
            public uint itemHeight;
            public UIntPtr itemData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DRAWITEMSTRUCT
        {
            public uint ctlType;
            public uint ctlID;
            public uint itemID;
            public uint itemAction;
            public uint itemState;
            public IntPtr hwndItem;
            public IntPtr hDC;
            public RECT rcItem;
            public UIntPtr itemData;
        }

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
