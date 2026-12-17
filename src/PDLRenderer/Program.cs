using Ghostscript.NET;
using Ghostscript.NET.Processor;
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
        if (args.Length != 1 || File.Exists("preview.pdf"))
            return 1;

        // Also bound execution if QuickLook itself exits during conversion.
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
                "-sDEVICE=pdfwrite", "-sOutputFile=preview.pdf", "-dAutoRotatePages=/None", "-dEPSCrop"
            };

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
            using var processor = new GhostscriptProcessor(version, false);
            var diagnostics = new Diagnostics();
            processor.Process(options.ToArray(), diagnostics);
            return diagnostics.Failed ? 2 : 0;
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

    // GhostPDL can return success and write an empty page after a PostScript
    // interpreter failure. Check its diagnostics before accepting that PDF.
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
