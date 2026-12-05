using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Minzero;

public enum PaletteMode { NewTab, Current, Switch, Split, Private }

public class PaletteItem
{
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Hint { get; set; } = "";
    public string? Url { get; set; }
    public TabItem? Tab { get; set; }
    public string Glyph { get; set; } = "";
    public ImageSource? Icon { get; set; }
    public bool HasIcon => Icon != null;
}

/// Floating panels drawn as their own windows, so they sit above the pages
/// (a page is its own window and covers anything drawn in ours).
public static class Floating
{
    public static (Window Window, Border Card) Make(Window owner, double width)
    {
        var w = new Window
        {
            Owner = owner,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height,
            Width = width + 40,
            FontFamily = (FontFamily)Application.Current.Resources["UI"],
            FontSize = 13,
        };
        w.SetResourceReference(Control.ForegroundProperty, "Text");
        var card = new Border
        {
            Margin = new Thickness(20),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.35, Color = Colors.Black },
        };
        card.SetResourceReference(Border.BackgroundProperty, "Popup");
        card.SetResourceReference(Border.BorderBrushProperty, "PopupBorder");
        card.Loaded += (_, _) => Motion.Pop(card, 0, 360, 0.96);
        w.Content = card;
        return (w, card);
    }

    public static ListBox MakeList()
    {
        var list = new ListBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Focusable = false,
            MaxHeight = 460,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.ItemContainerStyle = ItemStyle();
        list.ItemTemplate = Template();
        return list;
    }

    static Style ItemStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        var t = new ControlTemplate(typeof(ListBoxItem));
        var b = new FrameworkElementFactory(typeof(Border), "b");
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        b.SetValue(Border.PaddingProperty, new Thickness(10, 7, 10, 7));
        b.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        b.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        t.VisualTree = b;
        var sel = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Selected"), "b"));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Hover"), "b"));
        t.Triggers.Add(hover);
        t.Triggers.Add(sel);
        style.Setters.Add(new Setter(Control.TemplateProperty, t));
        return style;
    }

    static DataTemplate Template()
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        var c0 = new FrameworkElementFactory(typeof(ColumnDefinition)); c0.SetValue(ColumnDefinition.WidthProperty, new GridLength(28));
        var c1 = new FrameworkElementFactory(typeof(ColumnDefinition)); c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        var c2 = new FrameworkElementFactory(typeof(ColumnDefinition)); c2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        grid.AppendChild(c0); grid.AppendChild(c1); grid.AppendChild(c2);

        var glyph = new FrameworkElementFactory(typeof(TextBlock));
        glyph.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Glyph"));
        glyph.SetValue(TextBlock.FontFamilyProperty, Application.Current.Resources["Icons"]);
        glyph.SetValue(TextBlock.FontSizeProperty, 13.0);
        glyph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        glyph.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding("HasIcon") { Converter = new BoolVis(), ConverterParameter = "not" });
        grid.AppendChild(glyph);

        var icon = new FrameworkElementFactory(typeof(Image));
        icon.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding("Icon"));
        icon.SetValue(FrameworkElement.WidthProperty, 16.0);
        icon.SetValue(FrameworkElement.HeightProperty, 16.0);
        icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        grid.AppendChild(icon);

        var texts = new FrameworkElementFactory(typeof(StackPanel));
        texts.SetValue(Grid.ColumnProperty, 1);
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Title"));
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var detail = new FrameworkElementFactory(typeof(TextBlock));
        detail.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Detail"));
        detail.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        detail.SetValue(TextBlock.FontSizeProperty, 11.5);
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        texts.AppendChild(title);
        texts.AppendChild(detail);
        grid.AppendChild(texts);

        var hint = new FrameworkElementFactory(typeof(TextBlock));
        hint.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Hint"));
        hint.SetValue(Grid.ColumnProperty, 2);
        hint.SetValue(TextBlock.FontSizeProperty, 11.5);
        hint.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 0, 0));
        hint.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        grid.AppendChild(hint);

        return new DataTemplate { VisualTree = grid };
    }

    public static TextBox MakeField(double size)
    {
        var box = new TextBox { FontSize = size, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6) };
        box.Style = (Style)Application.Current.Resources["FieldBox"];
        return box;
    }

    /// Up, Down, Enter and Esc on a field, moving through a list.
    public static void Wire(Window w, TextBox box, ListBox list, Action pick)
    {
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && list.Items.Count > 0) { list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
            else if (e.Key == Key.Up && list.Items.Count > 0) { list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
            else if (e.Key == Key.Enter) { pick(); e.Handled = true; }
            else if (e.Key == Key.Escape) { w.Close(); e.Handled = true; }
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem item)
            {
                list.SelectedItem = item.DataContext;
                pick();
            }
        };
        var closing = false;
        w.Closing += (_, _) => closing = true;
        w.Deactivated += (_, _) => { if (!closing) w.Close(); };
    }

    public static void Place(Window w, Window owner, double fromTop)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        var left = owner.WindowState == WindowState.Maximized ? Native.MonitorBounds(owner).Left : owner.Left;
        var top = owner.WindowState == WindowState.Maximized ? Native.MonitorBounds(owner).Top : owner.Top;
        w.Left = left + (owner.ActualWidth - w.Width) / 2;
        w.Top = top + fromTop;
    }
}

/// The one field: type an address or a few words, or find an open tab.
public static class PaletteWindow
{
    public static void Open(MainWindow main, PaletteMode mode, string initial, Action<PaletteItem> picked)
    {
        var (w, card) = Floating.Make(main, 680);
        var stack = new StackPanel();
        var box = Floating.MakeField(16);
        var list = Floating.MakeList();
        var label = new TextBlock
        {
            Text = mode switch
            {
                PaletteMode.Current => "Go to",
                PaletteMode.Switch => "Switch to a tab",
                PaletteMode.Split => "Open beside this page",
                PaletteMode.Private => "New private tab: nothing is kept when it closes",
                _ => "New tab",
            },
            FontSize = 11.5,
            Margin = new Thickness(6, 2, 0, 6),
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        stack.Children.Add(label);
        stack.Children.Add(box);
        stack.Children.Add(list);
        card.Child = stack;

        void Update()
        {
            var items = Results(main, mode, box.Text);
            list.ItemsSource = items;
            list.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (items.Count > 0) list.SelectedIndex = 0;
        }

        void Pick()
        {
            var item = list.SelectedItem as PaletteItem;
            if (item == null)
            {
                var text = box.Text.Trim();
                if (text.Length == 0) return;
                item = new PaletteItem { Url = Web.ToUrl(text, main.S.SearchEngine) };
            }
            w.Close();
            picked(item);
        }

        box.TextChanged += (_, _) => Update();
        Floating.Wire(w, box, list, Pick);
        box.Text = initial;
        Update();
        Floating.Place(w, main, 70);
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        w.Show();
        w.Activate();
    }

    static List<PaletteItem> Results(MainWindow main, PaletteMode mode, string raw)
    {
        var text = raw.Trim();
        var items = new List<PaletteItem>();
        var seen = new HashSet<string>();
        var engine = main.S.SearchEngine;

        IEnumerable<TabItem> tabs = main.Tabs.Where(t => t != main.Selected || mode == PaletteMode.Switch);
        PaletteItem TabRow(TabItem t) => new()
        {
            Title = t.Label, Detail = Web.Pretty(t.Url), Hint = "Switch to tab", Tab = t, Icon = t.Icon, Glyph = "",
        };

        if (text.Length == 0)
        {
            if (mode is PaletteMode.Switch or PaletteMode.NewTab)
                foreach (var t in tabs.Where(t => t.SpaceId == main.Current.Id || t.Essential).OrderByDescending(t => t.LastActive).Take(mode == PaletteMode.Switch ? 12 : 5))
                    items.Add(TabRow(t));
            if (mode != PaletteMode.Switch)
                foreach (var h in main.History.Values.OrderByDescending(h => h.Visits * Recency(h.LastVisit)).Take(6))
                    if (seen.Add(h.Url)) items.Add(HistoryRow(h));
            return items;
        }

        var lower = text.ToLowerInvariant();
        if (mode != PaletteMode.Switch)
        {
            // What was typed, finished from history: "you" → youtube.com.
            string? completion = null;
            if (!text.Contains(' '))
            {
                var best = main.History.Values
                    .Where(h => Web.Pretty(h.Url).StartsWith(lower, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(h => h.Visits * Recency(h.LastVisit)).FirstOrDefault();
                if (best != null)
                {
                    var pretty = Web.Pretty(best.Url);
                    var slash = pretty.IndexOf('/');
                    if (!text.Contains('/') && slash > 0)
                    {
                        var u = new Uri(best.Url);
                        completion = u.Scheme + "://" + u.Host + "/";
                    }
                    else completion = best.Url;
                }
            }
            var direct = Web.ToUrl(text, engine);
            var isSearch = !direct.StartsWith("http", StringComparison.OrdinalIgnoreCase) || direct == string.Format(Web.Engines.GetValueOrDefault(engine, Web.Engines["Google"]), Uri.EscapeDataString(text));
            var search = new PaletteItem { Title = text, Detail = $"Search {engine}", Url = string.Format(Web.Engines.GetValueOrDefault(engine, Web.Engines["Google"]), Uri.EscapeDataString(text)), Glyph = "" };
            if (completion != null)
            {
                items.Add(new PaletteItem { Title = Web.Pretty(completion), Detail = "Go to", Url = completion, Glyph = "", Icon = Favicons.Load(Web.HostOf(completion)) });
                seen.Add(completion);
                items.Add(search);
            }
            else if (!isSearch)
            {
                items.Add(new PaletteItem { Title = Web.Pretty(direct), Detail = "Go to", Url = direct, Glyph = "" });
                items.Add(search);
            }
            else items.Add(search);
        }

        foreach (var t in tabs.Where(t => MainWindow.Matches(t.Label + " " + t.Url, text)).OrderByDescending(t => t.LastActive).Take(mode == PaletteMode.Switch ? 12 : 4))
            items.Add(TabRow(t));
        foreach (var (d, t) in main.RemoteDevices.SelectMany(d => d.Tabs.Select(t => (d, t)))
                     .Where(x => MainWindow.Matches(x.t.Title + " " + x.t.Url, text)).OrderByDescending(x => x.t.LastUsed).Take(3))
            if (seen.Add(t.Url))
                items.Add(new PaletteItem { Title = t.Title, Detail = Web.Pretty(t.Url), Hint = "On " + d.Name, Url = t.Url, Glyph = "", Icon = Favicons.Load(Web.HostOf(t.Url)) });
        if (mode == PaletteMode.Switch) return items;

        foreach (var b in main.Bookmarks.Where(b => MainWindow.Matches(b.Title + " " + b.Url, text)).Take(4))
            if (seen.Add(b.Url))
                items.Add(new PaletteItem { Title = string.IsNullOrWhiteSpace(b.Title) ? Web.Pretty(b.Url) : b.Title, Detail = Web.Pretty(b.Url), Hint = "Bookmark", Url = b.Url, Glyph = "", Icon = Favicons.Load(Web.HostOf(b.Url)) });

        foreach (var h in main.History.Values.Where(h => MainWindow.Matches(h.Title + " " + h.Url, text))
                     .OrderByDescending(h => h.Visits * Recency(h.LastVisit)).Take(8))
            if (seen.Add(h.Url)) items.Add(HistoryRow(h));
        return items;
    }

    static PaletteItem HistoryRow(HistoryEntry h) => new()
    {
        Title = string.IsNullOrWhiteSpace(h.Title) ? Web.Pretty(h.Url) : h.Title,
        Detail = Web.Pretty(h.Url),
        Url = h.Url,
        Glyph = "",
        Icon = Favicons.Load(Web.HostOf(h.Url)),
    };

    /// Weight that halves every two weeks.
    static double Recency(DateTime t) => Math.Pow(0.5, Math.Max(0, (DateTime.Now - t).TotalDays) / 14.0) + 0.05;
}

/// History and Bookmarks: a searchable list. Enter opens, Delete removes.
public static class ListWindow
{
    public static void Open(MainWindow main, string title, Func<string, IEnumerable<PaletteItem>> query, Action<PaletteItem> open, Action<PaletteItem> remove, string? empty = null)
    {
        var removable = empty == null;
        var (w, card) = Floating.Make(main, 720);
        var stack = new StackPanel();
        var head = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 2, 0, 8) };
        var box = Floating.MakeField(14);
        var list = Floating.MakeList();
        list.MaxHeight = 520;
        var hint = removable ? "Enter or click opens it in a new tab. Delete removes it (Shift+Delete while searching)." : "Enter or click opens it in a new tab.";
        var note = new TextBlock { Text = hint, FontSize = 11.5, Margin = new Thickness(6, 6, 0, 2), TextWrapping = TextWrapping.Wrap };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        stack.Children.Add(head);
        stack.Children.Add(box);
        stack.Children.Add(list);
        stack.Children.Add(note);
        card.Child = stack;

        void Update()
        {
            list.ItemsSource = query(box.Text.Trim()).ToList();
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            note.Text = list.Items.Count == 0 && empty != null && box.Text.Length == 0 ? empty : hint;
        }
        void Pick()
        {
            if (list.SelectedItem is not PaletteItem item) return;
            w.Close();
            open(item);
        }
        box.TextChanged += (_, _) => Update();
        box.PreviewKeyDown += (_, e) =>
        {
            if (removable && (e.Key == Key.Delete && box.Text.Length == 0 || e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                if (list.SelectedItem is PaletteItem item)
                {
                    var i = list.SelectedIndex;
                    remove(item);
                    Update();
                    list.SelectedIndex = Math.Min(i, list.Items.Count - 1);
                }
                e.Handled = true;
            }
        };
        Floating.Wire(w, box, list, Pick);
        Update();
        Floating.Place(w, main, 70);
        w.Loaded += (_, _) => box.Focus();
        w.Show();
        w.Activate();
    }
}
