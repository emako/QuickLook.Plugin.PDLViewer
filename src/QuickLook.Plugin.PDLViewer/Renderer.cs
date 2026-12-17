using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace QuickLook.Plugin.PDLViewer;

internal static class Renderer
{
    private const int MaxPdfBytes = 128 * 1024 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    // PostScript can run indefinitely. Keep the native interpreter outside
    // QuickLook so switching files can always stop the current job.
    public static byte[] Render(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var directory = Path.Combine(Path.GetTempPath(), "QuickLook.PDL-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Plugin.PluginDirectory, "Renderer", "PDLRenderer.exe"),
                Arguments = "\"" + Path.GetFullPath(path) + "\"",
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.EnvironmentVariables.Remove("GS_OPTIONS");
            start.EnvironmentVariables["TEMP"] = directory;
            start.EnvironmentVariables["TMP"] = directory;

            var pdf = new FileInfo(Path.Combine(directory, "preview.pdf"));
            using var process = Process.Start(start);
            var timer = Stopwatch.StartNew();
            try
            {
                while (!process.WaitForExit(100))
                {
                    token.ThrowIfCancellationRequested();
                    if (timer.Elapsed > Timeout)
                        throw new TimeoutException();

                    pdf.Refresh();
                    if (pdf.Exists && pdf.Length > MaxPdfBytes)
                        throw new InvalidDataException("The preview is too large.");
                }
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit();
                }
            }

            token.ThrowIfCancellationRequested();
            pdf.Refresh();
            if (process.ExitCode != 0 || !pdf.Exists || pdf.Length is 0 or > MaxPdfBytes)
                throw new InvalidDataException($"PDLRenderer exited with code {process.ExitCode}.");

            return File.ReadAllBytes(pdf.FullName);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine(e);
            }
        }
    }
}
