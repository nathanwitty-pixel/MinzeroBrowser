using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Wpf;

namespace Minzero;

/// One question, one field.
public static class InputWindow
{
    public static string? Ask(Window owner, string title, string prompt, string initial, bool secret = false)
    {
        var (w, card) = Floating.Make(owner, 380);
        string? answer = null;
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 2, 0, 4) });
        var p = new TextBlock { Text = prompt, Margin = new Thickness(4, 0, 0, 8), FontSize = 12 };
        p.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        stack.Children.Add(p);
        var box = Floating.MakeField(14);
        box.Text = initial;
        // A passphrase is typed into a box that shows dots.
        var hidden = new PasswordBox { FontSize = 14, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6), BorderThickness = new Thickness(0) };
        hidden.SetResourceReference(Control.BackgroundProperty, "Field");
        hidden.SetResourceReference(Control.ForegroundProperty, "Text");
        stack.Children.Add(secret ? hidden : box);
        string Value() => secret ? hidden.Password : box.Text;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)Application.Current.Resources["Flat"], Margin = new Thickness(0, 0, 6, 0) };
        var ok = new Button { Content = "OK", Style = (Style)Application.Current.Resources["Primary"] };
        cancel.Click += (_, _) => w.Close();
        ok.Click += (_, _) => { answer = Value(); w.Close(); };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        card.Child = stack;
        KeyEventHandler keys = (_, e) =>
        {
            if (e.Key == Key.Enter) { answer = Value(); w.Close(); }
            if (e.Key == Key.Escape) w.Close();
        };
        box.KeyDown += keys;
        hidden.KeyDown += keys;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        w.Loaded += (_, _) => { if (secret) hidden.Focus(); else { box.Focus(); box.SelectAll(); } };
        w.ShowDialog();
        return answer;
    }
}

/// An extension's button popup: its page in a small window under the
/// puzzle button, closed when you click elsewhere.
public static class ExtensionPopup
{
    public static async void Open(MainWindow main, ExtensionInfo ext, string url, Point anchor)
    {
        var w = new Window
        {
            Owner = main,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Width = 380,
            Height = 520,
            Title = ext.Name,
        };
        w.SetResourceReference(Window.BackgroundProperty, "Popup");
        var border = new Border { BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BorderBrushProperty, "PopupBorder");
        var view = new WebView2();
        border.Child = view;
        w.Content = border;

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(main);
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = anchor.X / dpi.DpiScaleX - w.Width;
        w.Top = anchor.Y / dpi.DpiScaleY;
        var closing = false;
        w.Closing += (_, _) => closing = true;
        w.Deactivated += (_, _) => { if (!closing) w.Close(); };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        w.Show();

        try
        {
            var profile = await main.GetProfile();
            var o = main.Env!.CreateCoreWebView2ControllerOptions();
            o.ProfileName = "Default";
            await view.EnsureCoreWebView2Async(main.Env, o);
            var core = view.CoreWebView2;
            var page = main.Selected;
            // chrome.tabs answered with the tab you're on (see PageScripts.TabsShim).
            await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScripts.TabsShim(page, main.NumericId(page)));
            core.WebMessageReceived += (_, e) =>
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);
                    var m = doc.RootElement;
                    var url = m.TryGetProperty("url", out var u) ? u.GetString() : null;
                    switch (m.GetProperty("type").GetString())
                    {
                        case "ext-tab-create": if (!string.IsNullOrEmpty(url)) { main.AddTab(url); w.Close(); } break;
                        case "ext-tab-update": if (!string.IsNullOrEmpty(url) && page != null) main.Go(page, url); break;
                        case "ext-tab-reload": page?.View?.CoreWebView2?.Reload(); break;
                        case "ext-tab-close": if (page != null) main.CloseTab(page); w.Close(); break;
                        case "ext-close": w.Close(); break;
                    }
                }
                catch { }
            };
            core.WindowCloseRequested += (_, _) => w.Close();
            core.NewWindowRequested += (_, e) => { e.Handled = true; main.AddTab(e.Uri); w.Close(); };
            view.CoreWebView2.NavigationCompleted += async (_, _) =>
            {
                // Size the window to the popup's page, as Chrome does.
                try
                {
                    await Task.Delay(150);
                    var size = await view.CoreWebView2.ExecuteScriptAsync(
                        "JSON.stringify([Math.max(document.documentElement.scrollWidth, document.body ? document.body.scrollWidth : 0), Math.max(document.documentElement.scrollHeight, document.body ? document.body.scrollHeight : 0)])");
                    var arr = System.Text.Json.JsonSerializer.Deserialize<double[]>(System.Text.Json.JsonSerializer.Deserialize<string>(size)!);
                    if (arr is { Length: 2 })
                    {
                        var right = w.Left + w.Width;
                        w.Width = Math.Clamp(arr[0] + 2, 160, 800);
                        w.Height = Math.Clamp(arr[1] + 2, 80, 600);
                        w.Left = right - w.Width;
                    }
                }
                catch { }
            };
            view.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            MainWindow.Log(ex);
            w.Close();
        }
    }
}
