namespace QuickLook.Plugin.PDLViewer;

// One frame on the renderer's stdout: width, height, stride, sampling step
// (little-endian Int32s), followed by top-down BGR24 rows.
internal static class Raster
{
    public const int PreviewDpi = 72;
    public const int MaxDpi = 480;
    public const int MaxPixels = 24 * 1024 * 1024;
    public const int MaxBytes = 128 * 1024 * 1024;
    public const int MaxPages = 2048;

    public static bool Valid(int width, int height, int stride) =>
        width is > 0 and <= 32768 && height is > 0 and <= 32768 &&
        (long)width * height <= MaxPixels && stride >= width * 3 && stride <= width * 3 + 64;
}
