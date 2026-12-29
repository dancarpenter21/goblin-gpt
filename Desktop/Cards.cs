using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
namespace GoblinGPT;

public partial class MainWindow
{
    Grid ThreadCard(Store.Chat chat, bool chosen)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2), Tag = chat };
        bool working = chat.Id == workingId;
        var folder = chat.Source == "demo" ? null : Directory.GetParent(Store.FileSource(chat.Source))?.Parent;
        var body = new StackPanel();
        var muted = Ink("#A1ABA5");
        body.Children.Add(new TextBlock
        {
            Text = folder == null ? "Demo" : folder.Name + " · " + Store.House(chat.Source),
            Margin = new Thickness(0, 0, 65, 4),
            Foreground = muted,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        body.Children.Add(new TextBlock
        {
            Text = chat.Title,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        body.Children.Add(new TextBlock
        {
            Text = folder?.Parent?.Name ?? "Sample prices",
            FontSize = 12,
            Foreground = muted,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var open = new Button
        {
            Content = body,
            ToolTip = chat.Title,
            Padding = new Thickness(9, 7, 9, 7),
            Background = chosen ? Ink("#2A3431") : Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        open.Click += (_, _) =>
        {
            if (busy) return;
            if (!playing && chat.Source != source)
            {
                int index = sources.IndexOf(chat.Source);
                if (index < 0) return;
                browsing = chat.Source;
                updating = true;
                Characters.SelectedIndex = index + 1;
                updating = false;
                LoadSnapshot();
            }
            if (chat.Source == source) SelectChat(chat.Id);
        };
        grid.Children.Add(open);
        if (working)
        {
            var rotation = new RotateTransform();
            var ring = new Ellipse
            {
                Width = 11, Height = 11, Stroke = Ink("#8ACBFF"), StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 15, 6 },
                RenderTransformOrigin = new Point(.5,.5), RenderTransform = rotation,
                Margin = new Thickness(0,0,4,0)
            };
            if (SystemParameters.ClientAreaAnimation)
                rotation.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(0,360,TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
            var status = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,7,8,0),
                IsHitTestVisible = false
            };
            status.Children.Add(ring);
            status.Children.Add(new TextBlock { Text = "Working", FontSize = 12, Foreground = ring.Stroke });
            grid.Children.Add(status);
            return grid;
        }
        long age = Math.Max(0, Store.Now - chat.Last);
        string time = age < 60 ? "now" : age < 3600 ? $"{age / 60}m" : age < 86400 ? $"{age / 3600}h" : $"{age / 86400}d";
        var action = new Button
        {
            Content = time,
            FontSize = 12,
            Foreground = muted,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            Width = 65,
            Padding = new Thickness(0, 6, 8, 4),
            ToolTip = "Settle thread",
            IsHitTestVisible = !chat.Archived && !chat.Settled,
            Focusable = !chat.Archived && !chat.Settled
        };
        void Reveal() => action.Content = action.IsMouseOver || action.IsKeyboardFocused ? "✓ Settle" : time;
        action.MouseEnter += (_, _) => Reveal();
        action.MouseLeave += (_, _) => Reveal();
        action.IsKeyboardFocusedChanged += (_, _) => Reveal();
        action.Click += (_, _) => { if (!busy) { db.State(chat.Id, true, false); Navigation(); } };
        grid.Children.Add(action);
        return grid;
    }

    void UpdateCard(Expander card)
    {
        if (card.Tag is not ValueTuple<int, long> tag) return;
        var (item, at) = tag;
        string hint = at < Store.Cutoff ? "Original scan expired" : ledger.ScanTime > at ? "New scan · compare" : "Price history";
        card.Header = $"{ledger.Label(item)} · {hint}";
    }
    void AddChart(int item, long at)
    {
        var card = new Expander { Tag = (item, at), Foreground = Foreground, Margin = new Thickness(0, 0, 0, 14) };
        UpdateCard(card);
        var panel = new StackPanel();
        var controls = new WrapPanel();
        var chart = new Canvas { Height = 90, Background = Ink("#111817"), Margin = new Thickness(0, 6, 0, 4) };
        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Foreground };
        var table = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            CanUserReorderColumns = false,
            MaxHeight = 190,
            Background = Ink("#191C1D"),
            RowBackground = Ink("#23302B"),
            AlternatingRowBackground = Ink("#202626"),
            Foreground = Foreground,
            BorderThickness = new Thickness(0),
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.None
        };
        foreach (var key in new[] { "Time", "Ask", "Supply" })
            table.Columns.Add(new DataGridTextColumn
            {
                Header = key,
                Binding = new System.Windows.Data.Binding(key),
                Width = new DataGridLength(key == "Time" ? 2 : 1, DataGridLengthUnitType.Star)
            });
        var expand = new Expander { Header = "Scan table", Content = table, Foreground = Foreground, Margin = new Thickness(0, 8, 0, 0) };
        int days = 7;
        void Draw()
        {
            if (chart.ActualWidth < 10 || !card.IsExpanded || !Chat.Children.Contains(card)) return;
            var points = db.Series(source, item, Units.SelectedIndex == 1);
            var visible = points.Where(p => p.At >= Store.Now - days * 86400).ToList();
            chart.Children.Clear();
            table.ItemsSource = visible.AsEnumerable().Reverse().Select(p => new
            {
                Time = DateTimeOffset.FromUnixTimeSeconds(p.At).LocalDateTime,
                Ask = Ledger.Money(p.Ask),
                Supply = p.Quantity
            }).ToList();
            if (visible.Count == 0) { detail.Text = "No observed buyouts in this window."; return; }
            long min = visible.Min(p => p.Ask), max = visible.Max(p => p.Ask);
            var line = new Polyline { Stroke = Ink("#B9E494"), StrokeThickness = 1.6 };
            chart.Children.Add(line);
            var original = points.LastOrDefault(x => x.At == at);
            string Label(Store.Point p) => $"{DateTimeOffset.FromUnixTimeSeconds(p.At).LocalDateTime:MMM d HH:mm}   {Ledger.Money(p.Ask)} each   ·   {p.Quantity} listed";
            detail.Text = (original == null ? "" : "Original  " + Label(original) + "\n") + "Latest observed  " + Label(visible.Last());
            var bins = visible.GroupBy(p => (int)((chart.ActualWidth - 10) * (p.At - visible[0].At) / Math.Max(1, visible.Last().At - visible[0].At) / 6));
            foreach (var bin in bins)
            {
                var p = bin.Last();
                double x = 5 + bin.Key * 6, y = 84 - 78d * (p.Ask - min) / Math.Max(1, max - min);
                line.Points.Add(new Point(x, y));
                var dot = new Ellipse { Width = 8, Height = 8, Fill = Ink("#CBF39F"), ToolTip = Label(p) };
                Canvas.SetLeft(dot, x - 4);
                Canvas.SetTop(dot, y - 4);
                chart.Children.Add(dot);
            }
        }
        foreach (int period in new[] { 1, 7, 30, 60 })
        {
            var b = new Button { Content = period + "d", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(2) };
            b.Click += (_, _) => { days = period; Draw(); };
            controls.Children.Add(b);
        }
        var compare = new Button { Content = "Refresh & compare", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(2) };
        compare.Click += (_, _) =>
        {
            Draw();
            detail.Text += "\n" + ledger.Value(item, db.Series(source, item, Units.SelectedIndex == 1), Store.House(source)=="Unknown" ? db.Entries(source).Where(e => e.Item == item) : []).Text;
        };
        controls.Children.Add(compare);
        panel.Children.Add(controls);
        panel.Children.Add(chart);
        panel.Children.Add(detail);
        panel.Children.Add(expand);
        card.Content = panel;
        chart.SizeChanged += (_, _) => Draw();
        card.Expanded += (_, _) => Draw();
        Chat.Children.Add(card);
    }
}
