using Ghostscript.NET;
using Ghostscript.NET.Interpreter;
using QuickLook.Plugin.PDLViewer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace PDLRenderer;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 3 || !int.TryParse(args[1], out int page) || page is < 0 or > Raster.MaxPages ||
            !int.TryParse(args[2], out int dpi) || dpi is < 1 or > Raster.MaxDpi)
            return 1;

        // Also bound execution if QuickLook itself exits during rendering.
        using var watchdog = new Timer(_ => Environment.Exit(3), null, 35000, Timeout.Infinite);
        try
        {
            var input = Path.GetFullPath(args[0]);
            var format = PdlDetector.Detect(input);
            if (format == PdlFormat.Unknown)
                return 1;

            var options = new List<string>
            {
                "gpdl", "-dSAFER", "-dBATCH", "-dNOPAUSE", "-dQUIET",
                "-sDEVICE=display", $"-dDisplayFormat={Display.Format}", $"-r{dpi}", "-dEPSCrop",
                "-dTextAlphaBits=4", "-dGraphicsAlphaBits=4"
            };
            if (page != 0)
            {
                options.Add($"-dFirstPage={page}");
                options.Add($"-dLastPage={page}");
            }

            // Leave language selection to PJL for printer jobs.
            if (format == PdlFormat.PostScript)
            {
                options.Add("-LPOSTSCRIPT");
                input = PrepareArtwork(input);
            }
            else if (format == PdlFormat.Xps)
                options.Add("-LXPS");

            options.Add("-f");
            options.Add(input);

            var version = new GhostscriptVersionInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gpdldll64.dll"));
            using var output = new BinaryWriter(new BufferedStream(Console.OpenStandardOutput(), 65536));
            using var interpreter = new GhostscriptInterpreter(version, false);
            var display = new Display(interpreter.GhostscriptLibrary, output, page == 0);
            var diagnostics = new Diagnostics();
            interpreter.Setup(diagnostics, display);
            interpreter.InitArgs(options.ToArray());
            if (diagnostics.Failed || display.Failed || display.Count == 0)
                return 2;
            output.Write(0); // End of complete document.
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    // An Illustrator file can have an artboard but no EPSF declaration.
    // Ghostscript then ignores EPSCrop and clips artwork to its default paper.
    private static string PrepareArtwork(string input)
    {
        if (!PdlDetector.IsArtwork(Path.GetExtension(input).ToLowerInvariant()))
            return input;

        using var source = File.Open(input, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[4096];
        var header = Encoding.ASCII.GetString(bytes, 0, source.Read(bytes, 0, bytes.Length));
        int end = header.IndexOfAny(new[] { '\r', '\n' });
        if (end < 0 || !header.StartsWith("%!PS-Adobe-", StringComparison.Ordinal) ||
            header.Substring(0, end).Contains("EPSF-") || !header.Contains("%%BoundingBox:"))
            return input;

        var copy = Path.GetFullPath("artwork.eps");
        using var target = File.Open(copy, FileMode.CreateNew, FileAccess.Write);
        var declaration = Encoding.ASCII.GetBytes("%!PS-Adobe-3.0 EPSF-3.0");
        target.Write(declaration, 0, declaration.Length);
        source.Position = end;
        source.CopyTo(target);
        return copy;
    }

    // Some PostScript errors produce an empty page with a successful exit.
    private sealed class Diagnostics : GhostscriptStdIO
    {
        public Diagnostics() : base(true, true, true) { }

        public bool Failed { get; private set; }

        public override void StdIn(out string input, int count) => input = string.Empty;

        public override void StdOut(string output) => Check(output);

        public override void StdError(string error) => Check(error);

        private void Check(string text)
        {
            if (text.Contains("Unrecoverable error") || text.Contains("interpreter exited with error code"))
                Failed = true;
        }
    }
}
