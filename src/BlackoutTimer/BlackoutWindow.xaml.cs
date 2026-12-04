using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using WinRT.Interop;

namespace BlackoutTimer;

public sealed partial class BlackoutWindow : Window
{
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private bool _cursorHidden;

    public BlackoutWindow()
    {
        InitializeComponent();

        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);
        _appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);

        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);

        NativeMethods.ShowCursor(false);
        _cursorHidden = true;

        Closed += (_, _) => RestoreState();
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Focus(FocusState.Programmatic);
        NativeMethods.SetForegroundWindow(_hwnd);
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e) => Close();

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
            Close();
    }

    private void RestoreState()
    {
        if (_cursorHidden)
        {
            NativeMethods.ShowCursor(true);
            _cursorHidden = false;
        }

        try
        {
            _appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        }
        catch
        {
            // 窗口已销毁时忽略即可。
        }
    }
}
