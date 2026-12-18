using Ghostscript.NET;
using QuickLook.Plugin.PDLViewer;
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PDLRenderer;

internal sealed class Display : GhostscriptDisplayDeviceHandler
{
    public const int Format = (int)DISPLAY_FORMAT_COLOR.DISPLAY_COLORS_RGB |
                              (int)DISPLAY_FORMAT_DEPTH.DISPLAY_DEPTH_8 |
                              (int)DISPLAY_FORMAT_ENDIAN.DISPLAY_LITTLEENDIAN |
                              (int)DISPLAY_FORMAT_FIRSTROW.DISPLAY_TOPFIRST;

    private readonly BinaryWriter _output;
    private readonly bool _preview;
    private IntPtr _pixels;
    private int _width, _height, _stride, _bytes;

    public int Count { get; private set; }
    public bool Failed { get; private set; }

    public Display(GhostscriptLibrary library, BinaryWriter output, bool preview) : base(library)
    {
        _output = output;
        _preview = preview;
    }

    private int Fail()
    {
        Failed = true;
        return -1;
    }

    public override int Presize(IntPtr handle, IntPtr device, int width, int height, int stride, uint format)
    {
        _pixels = IntPtr.Zero;
        return format == Format && Raster.Valid(width, height, stride) ? 0 : Fail();
    }

    public override int Size(IntPtr handle, IntPtr device, int width, int height, int stride, uint format, IntPtr data)
    {
        if (format != Format || !Raster.Valid(width, height, stride))
            return Fail();

        _pixels = data;
        _width = width;
        _height = height;
        _stride = stride;
        return 0;
    }

    public override int Page(IntPtr handle, IntPtr device, int copies, int flush)
    {
        if (Failed || _pixels == IntPtr.Zero || ++Count > (_preview ? Raster.MaxPages : 1))
            return Fail();

        try
        {
            // Keep a bounded set of full previews. For long jobs send only
            // thumbnails after that; selecting a page requests it at full DPI.
            int step = _preview && _bytes + _stride * _height > 32 * 1024 * 1024
                ? (Math.Max(_width, _height) + 143) / 144 : 1;
            int width = (_width + step - 1) / step;
            int height = (_height + step - 1) / step;
            int stride = width * 3;
            _bytes += stride * height;
            if (_bytes > Raster.MaxBytes)
                return Fail();

            _output.Write(width);
            _output.Write(height);
            _output.Write(stride);
            _output.Write(step);

            // The native buffer is only valid during the callback. Drop row
            // padding and copy in batches to keep pipe writes inexpensive.
            var row = new byte[_width * 3];
            for (int y = 0; y < _height; y += step)
            {
                Marshal.Copy(IntPtr.Add(_pixels, y * _stride), row, 0, row.Length);
                if (step > 1)
                    for (int x = 1; x < width; x++)
                        Buffer.BlockCopy(row, x * step * 3, row, x * 3, 3);
                _output.Write(row, 0, stride);
            }
            return 0;
        }
        catch (Exception)
        {
            // Never propagate a managed exception through GhostPDL.
            return Fail();
        }
    }

    public override int Open(IntPtr handle, IntPtr device) => 0;
    public override int Preclose(IntPtr handle, IntPtr device) { _pixels = IntPtr.Zero; return 0; }
    public override int Close(IntPtr handle, IntPtr device) => 0;
    public override int Sync(IntPtr handle, IntPtr device) => 0;
    public override int Update(IntPtr handle, IntPtr device, int x, int y, int width, int height) => 0;
}
