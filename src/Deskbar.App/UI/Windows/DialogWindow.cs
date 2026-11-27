using Deskbar.Platform.Windows;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinRT.Interop;

namespace Deskbar;

internal sealed class DialogWindow : Window
{
    private readonly ContentDialog _dialog;
    private readonly TaskCompletionSource<bool> _loaded = new();
    private bool _closing;
    private bool _shown;

    public DialogWindow(ContentDialog dialog)
    {
        _dialog = dialog;
        Title = "Deskbar";
        var root = new Grid();
        root.Loaded += (_, _) => _loaded.TrySetResult(true);
        Content = root;
        AppWindow.Closing += AppWindow_Closing;
    }

    public async Task<ContentDialogResult> ShowAsync(Window owner)
    {
        try
        {
            var ownerId = Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(owner));
            var display = DisplayArea.GetFromWindowId(ownerId, DisplayAreaFallback.Nearest)
                ?? throw new InvalidOperationException("Could not find a display for the Deskbar dialog.");
            var workArea = display.WorkArea;

            AppWindow.Move(new PointInt32(workArea.X, workArea.Y));
            WindowPlacement.Resize(this, 560, 640);
            var size = AppWindow.Size;
            var width = Math.Min(size.Width, workArea.Width);
            var height = Math.Min(size.Height, workArea.Height);
            AppWindow.MoveAndResize(new RectInt32(
                workArea.X + (workArea.Width - width) / 2,
                workArea.Y + (workArea.Height - height) / 2,
                width,
                height));

            Activate();
            if (!await _loaded.Task)
            {
                return ContentDialogResult.None;
            }

            _dialog.XamlRoot = Content.XamlRoot;
            _shown = true;
            return await _dialog.ShowAsync();
        }
        finally
        {
            _closing = true;
            Close();
        }
    }

    public void Dismiss()
    {
        if (_shown)
        {
            _dialog.Hide();
        }
        else
        {
            _loaded.TrySetResult(false);
        }
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_closing)
        {
            args.Cancel = true;
            Dismiss();
        }
    }
}
