using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Wpf;

namespace Minzero;

/// Glance, as in Zen: Alt+click a link and it opens in a card over the page,
/// with the page dimmed behind. Esc or a click outside closes it; "Open in
/// tab" keeps it, "Split" puts it beside the page.
///
/// Two windows: a dimmed backdrop (see-through, so it can't hold a page) and
/// the card on top of it, which holds the page.
public static class GlanceWindow
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    static Window? open;

    public static async void Open(MainWindow main, TabItem from, string url)
    {
        open?.Close();
        var area = main.PageArea();

        var backdrop = new Window
        {
            Owner = main, WindowStyle = WindowStyle.None, AllowsTransparency = true, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)),
            Left = area.Left, Top = area.Top, Width = area.Width, Height = area.Height, WindowStartupLocation = WindowStartupLocation.Manual, Opacity = 0,
        };

        var w = area.Width * 0.86;
        var h = area.Height * 0.9;
        var card = new Window
        {
            Owner = backdrop, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            Width = w, Height = h, Left = area.Left + (area.Width - w) / 2, Top = area.Top + (area.Height - h) / 2 + 40,
            WindowStartupLocation = WindowStartupLocation.Manual, Title = "Glance",
            FontFamily = (FontFamily)Application.Current.Resources["UI"], FontSize = 13,
        };
        card.SetResourceReference(Control.BackgroundProperty, "Popup");
        card.SetResourceReference(Control.ForegroundProperty, "Text");

        var bar = new DockPanel { Height = 40, LastChildFill = true, Margin = new Thickness(10, 0, 6, 0) };
        Button Btn(string glyph, string tip, Action click)
        {
            var b = new Button { Content = glyph, ToolTip = tip, Style = (Style)Application.Current.Resources["Icon"], Margin = new Thickness(2, 0, 0, 0) };
            b.Click += (_, _) => click();
            return b;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        var title = new TextBlock { Text = Web.Pretty(url), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        bar.Children.Add(title);

        var view = new WebView2();
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(view);
        card.Content = root;

        var closing = false;
        void Close()
        {
            if (closing) return;
            closing = true;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
            fade.Completed += (_, _) => backdrop.Close();
            card.Close();
            backdrop.BeginAnimation(UIElement.OpacityProperty, fade);
            if (open == backdrop) open = null;
            main.Activate();
        }
        string Current() => view.CoreWebView2?.Source ?? url;

        buttons.Children.Add(Btn("", "Open in a tab", () => { var u = Current(); Close(); main.AddTab(u, true, from, from.Private); }));
        buttons.Children.Add(Btn("", "Open beside this page (split)", () =>
        {
            var u = Current();
            Close();
            var t = main.AddTab(u, false, from, from.Private);
            main.SplitWith(from, t);
        }));
        buttons.Children.Add(Btn("", "Close (Esc)", Close));

        backdrop.MouseLeftButtonDown += (_, _) => Close();
        backdrop.KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        card.KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        main.LocationChanged += (_, _) => Close();
        main.SizeChanged += (_, _) => Close();

        open = backdrop;
        backdrop.Show();
        backdrop.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        card.SourceInitialized += (_, _) =>
        {
            var round = 2; // Windows 11's rounded corners
            DwmSetWindowAttribute(new WindowInteropHelper(card).Handle, 33, ref round, sizeof(int));
        };
        card.Show();
        card.BeginAnimation(Window.TopProperty, new DoubleAnimation(card.Top, card.Top - 40, TimeSpan.FromMilliseconds(420)) { EasingFunction = Motion.Expo });

        try
        {
            await main.EnsureEnvironment();
            var o = main.Env!.CreateCoreWebView2ControllerOptions();
            o.ProfileName = from.Private ? "Private" : "Default";
            o.IsInPrivateModeEnabled = from.Private;
            await view.EnsureCoreWebView2Async(main.Env, o);
            var core = view.CoreWebView2;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                "addEventListener('keydown', e => { if (e.key === 'Escape' && !document.fullscreenElement) window.chrome.webview.postMessage({type:'glance-close'}); }, true);");
            core.WebMessageReceived += (_, e) => { if (e.WebMessageAsJson.Contains("glance-close")) Close(); };
            core.DocumentTitleChanged += (_, _) => title.Text = string.IsNullOrWhiteSpace(core.DocumentTitle) ? Web.Pretty(core.Source) : core.DocumentTitle;
            core.NewWindowRequested += (_, e) => { e.Handled = true; Close(); main.AddTab(e.Uri, true, from, from.Private); };
            core.WindowCloseRequested += (_, _) => Close();
            core.Navigate(url);
            view.Focus();
        }
        catch (Exception ex)
        {
            MainWindow.Log(ex);
            Close();
        }
    }
}
