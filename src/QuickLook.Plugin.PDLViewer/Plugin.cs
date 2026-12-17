using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QuickLook.Plugin.PDLViewer;

public sealed class Plugin : IViewer
{
    internal static readonly string PluginDirectory = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);

    private CancellationTokenSource _pending;
    private IDisposable _viewer;

    public int Priority => 0;

    public void Init() { }

    public bool CanHandle(string path)
    {
        try
        {
            return PdlDetector.Detect(path) != PdlFormat.Unknown;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public void Prepare(string path, ContextObject context)
    {
        context.SetPreferredSizeFit(new Size(1080, 820), 0.9);
    }

    public async void View(string path, ContextObject context)
    {
        Cleanup();
        using var pending = new CancellationTokenSource();
        _pending = pending;
        var token = pending.Token;
        var name = Path.GetFileName(path);
        context.Title = name;
        context.IsBusy = true;

        try
        {
            var pdf = await Task.Run(() => Renderer.Render(path, token), token);
            token.ThrowIfCancellationRequested();

            // QuickLook loads the bundled PDFViewer before any preview. Bind to
            // its public control at runtime so we don't ship a second PDFium.
            const string assemblyName = "QuickLook.Plugin.PDFViewer";
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == assemblyName)
                ?.GetType(assemblyName + ".PdfViewerControl");
            if (type == null)
                throw new TypeLoadException(assemblyName);

            dynamic viewer = Activator.CreateInstance(type);
            _viewer = (IDisposable)viewer;
            context.ViewerContent = viewer;

            // LoadPdf computes the fit zoom from the arranged page panel.
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(pdf, writable: false);
            viewer.LoadPdf(stream);

            void UpdateTitle(object sender, EventArgs e)
            {
                if (ReferenceEquals(_viewer, sender))
                    context.Title = $"{viewer.CurrentPage + 1} / {viewer.TotalPages}  {name}";
            }

            viewer.CurrentPageChanged += new EventHandler(UpdateTitle);
            UpdateTitle(viewer, EventArgs.Empty);
        }
        catch (Exception e)
        {
            if (token.IsCancellationRequested)
                return;

            Trace.WriteLine(e);
            _viewer?.Dispose();
            _viewer = null;
            var key = e is TimeoutException ? "Timeout" : e is TypeLoadException ? "MissingViewer" : "RenderFailed";
            context.ViewerContent = new TextBlock
            {
                Text = TranslationHelper.Get(key, file: Path.Combine(PluginDirectory, "Translations.config")),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24),
                FontSize = 14
            };
        }
        finally
        {
            // A preview window reuses its context when switching files.
            if (_pending == pending)
            {
                _pending = null;
                context.IsBusy = false;
            }
        }
    }

    public void Cleanup()
    {
        _pending?.Cancel();
        _pending = null;
        _viewer?.Dispose();
        _viewer = null;
    }
}
