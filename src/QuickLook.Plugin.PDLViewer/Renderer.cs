using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PDLViewer;

internal static class Renderer
{
    // Page zero requests the initial overview. Positive page numbers are one-based.
    public static List<BitmapSource> Render(string path, CancellationToken token, int page = 0, int dpi = Raster.PreviewDpi)
    {
        token.ThrowIfCancellationRequested();
        var directory = Path.Combine(Path.GetTempPath(), "QuickLook.PDL-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Plugin.PluginDirectory, "Renderer", "PDLRenderer.exe"),
                Arguments = $"\"{Path.GetFullPath(path)}\" {page} {dpi}",
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };
            start.EnvironmentVariables.Remove("GS_OPTIONS");
            start.EnvironmentVariables["TEMP"] = directory;
            start.EnvironmentVariables["TMP"] = directory;

            using var process = Process.Start(start);
            void Stop()
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { } // Exited between the check and Kill.
                catch (System.ComponentModel.Win32Exception e) { Debug.WriteLine(e); }
            }

            // Terminating the writer also unblocks a read when PostScript loops.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var cancel = token.Register(Stop);
            using var expire = timeout.Token.Register(Stop);
            try
            {
                using var reader = new BinaryReader(process.StandardOutput.BaseStream);
                var pages = ReadFrames(reader, dpi, page == 0 ? Raster.MaxPages : 1);
                process.WaitForExit();
                if (process.ExitCode != 0 || pages.Count == 0)
                    throw new InvalidDataException($"PDLRenderer exited with code {process.ExitCode}.");
                return pages;
            }
            finally
            {
                Stop();
                process.WaitForExit();
                token.ThrowIfCancellationRequested();
                if (timeout.IsCancellationRequested)
                    throw new TimeoutException();
            }
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine(e);
            }
        }
    }

    private static List<BitmapSource> ReadFrames(BinaryReader reader, int dpi, int limit)
    {
        var pages = new List<BitmapSource>();
        int remaining = Raster.MaxBytes;
        while (true)
        {
            int width = reader.ReadInt32();
            if (width == 0)
                return pages;

            int height = reader.ReadInt32();
            int stride = reader.ReadInt32();
            int step = reader.ReadInt32();
            if (pages.Count >= limit || !Raster.Valid(width, height, stride) ||
                step is < 1 or > 256 || stride * height > remaining)
                throw new InvalidDataException("Invalid page dimensions or preview too large.");

            int length = stride * height;
            remaining -= length;
            var pixels = reader.ReadBytes(length);
            if (pixels.Length != length)
                throw new EndOfStreamException();

            // Preserve physical size across redraws so ImagePanel keeps its zoom and pan.
            double resolution = (double)dpi / step;
            var image = BitmapSource.Create(width, height, resolution, resolution, PixelFormats.Bgr24, null, pixels, stride);
            image.Freeze();
            pages.Add(image);
        }
    }
}
