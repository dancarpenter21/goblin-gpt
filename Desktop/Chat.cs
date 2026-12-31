using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GoblinGPT;

public partial class MainWindow
{
    long? selected;
    Store.Chat? current;
    readonly Dictionary<(string,long?),string> drafts = [];
    string shownSource = "";
    bool narrow;
    static SolidColorBrush Ink(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    void ToggleSide(object sender, RoutedEventArgs e)
    {
        Side.Visibility = Side.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        if (narrow) Tools.Visibility = Visibility.Collapsed;
    }
    void ToggleTools(object sender, RoutedEventArgs e)
    {
        Tools.Visibility = Tools.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        if (ActualWidth < 700) Side.Visibility = Visibility.Collapsed;
    }
    void NewChat(object sender, RoutedEventArgs e) => SelectChat(null);
    void SelectChat(long? id)
    {
        drafts[(shownSource,selected)] = Question.Text;
        if (Thumbnail.Source is System.Windows.Media.Imaging.BitmapSource bitmap)
            imageDrafts[(shownSource,selected)] = bitmap;
        shownSource = source;
        selected = id;
        imageDrafts.Remove((source,id), out var attachment);
        ShowImage(attachment);
        Question.Text = drafts.GetValueOrDefault((source,id),"");
        if (narrow) Side.Visibility = Visibility.Collapsed;
        Tools.Visibility = Visibility.Collapsed;
        Navigation();
        Chat.Children.Clear();
        if (id is long key)
            foreach (var line in db.Transcript(key)) Message(line.Speaker,line.Body,line.Preview);
        else Message("Goblin GPT", source == "demo"
            ? "Try asking what to craft with Firefin Snappers. Demo prices are fictional."
            : "Time is money, friend! What would you like to trade?");
        Scroll.ScrollToEnd();
    }
    long? workingId;
    readonly DispatcherTimer workTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly System.Diagnostics.Stopwatch workTime = new();

    void UpdateElapsed()
    {
        var time = workTime.Elapsed;
        Elapsed.Text = time.TotalMinutes < 1 ? $"{time.Seconds}s" : $"{(int)time.TotalMinutes}m {time.Seconds}s";
    }

    void SetWorking(long? id)
    {
        var moving = workingId ?? id;
        workingId = id;
        if (id != null)
        {
            workTime.Restart();
            UpdateElapsed();
            workTimer.Start();
            WorkingGroup.IsExpanded = true;
        }
        else
        {
            workTimer.Stop();
            workTime.Stop();
        }
        if (!closed) Navigation(moving);
    }

    void Navigation(long? moving = null)
    {
        var positions = new Dictionary<long,double>();
        if (moving != null && ThreadPane.IsVisible && SystemParameters.ClientAreaAnimation)
        {
            ThreadPane.UpdateLayout();
            foreach (var panel in new Panel[] { Active, Working, Settled, ThreadMotion })
                foreach (Grid card in panel.Children)
                    if (card.IsVisible) positions[((Store.Chat)card.Tag).Id] = card.TranslatePoint(new(),ThreadPane).Y;
        }
        ThreadMotion.Children.Clear();
        var chats = db.Chats(source,!playing);
        current = chats.Find(c => c.Id == selected);
        Heading.Text = current?.Title ?? "New chat";
        bool archived = current?.Archived == true;
        Restore.Visibility = archived ? Visibility.Visible : Visibility.Collapsed;
        Composer.Visibility = archived ? Visibility.Collapsed : Visibility.Visible;
        More.Visibility = archived || current == null ? Visibility.Collapsed : Visibility.Visible;
        Settle.Visibility = current?.Settled == true ? Visibility.Collapsed : Visibility.Visible;
        Actions.IsEnabled = Reports.IsEnabled = !busy && !archived;
        Active.Children.Clear();
        Working.Children.Clear();
        Settled.Children.Clear();
        Archived.Children.Clear();
        foreach (var chat in chats)
        {
            bool chosen = chat.Id == selected;
            var panel = chat.Archived ? Archived : chat.Id == workingId ? Working : chat.Settled ? Settled : Active;
            panel.Children.Add(ThreadCard(chat,chosen));
            if (chosen && chat.Archived) ArchiveGroup.IsExpanded = true;
            else if (chosen && panel == Settled) SettledGroup.IsExpanded = true;
        }
        SettledGroup.Tag = Settled.Children.Count.ToString();
        ArchiveGroup.Tag = Archived.Children.Count.ToString();
        WorkingGroup.Visibility = Working.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (moving != null && moving == selected && workingId == null && current?.Settled == false)
            ReadyScroll.ScrollToTop();
        if (moving is long id && ThreadPane.IsVisible && SystemParameters.ClientAreaAnimation)
            AnimateThreads(id,positions);
    }

    void AnimateThreads(long moving, Dictionary<long,double> positions)
    {
        ThreadPane.UpdateLayout();
        foreach (var panel in new[] { Active, Working, Settled })
        foreach (Grid card in panel.Children)
        {
            if (!card.IsVisible) continue;
            var chat = (Store.Chat)card.Tag;
            var end = card.TranslatePoint(new(),ThreadPane);
            if (!positions.TryGetValue(chat.Id,out double start))
            {
                if (chat.Id != moving || panel != Working) continue;
                start = ReadyScroll.TranslatePoint(new(),ThreadPane).Y;
            }
            double offset = start - end.Y;
            if (Math.Abs(offset) < 1) continue;
            var slide = new DoubleAnimation(offset,0,TimeSpan.FromMilliseconds(300))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
            var shift = new TranslateTransform();
            if (chat.Id == moving)
            {
                // The two lists clip their children. Fly a copy above both during the move.
                var copy = ThreadCard(chat,chat.Id == selected);
                copy.Width = card.ActualWidth;
                Canvas.SetLeft(copy,end.X);
                Canvas.SetTop(copy,end.Y - copy.Margin.Top);
                ThreadMotion.Children.Add(copy);
                card.Opacity = 0;
                slide.Completed += (_,_) => { card.Opacity = 1; ThreadMotion.Children.Remove(copy); };
                copy.RenderTransform = shift;
            }
            else card.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.YProperty,slide);
        }
    }
    void ShowMenu(object sender,RoutedEventArgs e)
    {
        More.ContextMenu.PlacementTarget = More;
        More.ContextMenu.IsOpen = true;
    }
    void SettleChat(object sender,RoutedEventArgs e) => ChangeState(true,false);
    void ArchiveChat(object sender,RoutedEventArgs e) => ChangeState(current!.Settled,true);
    void RestoreChat(object sender,RoutedEventArgs e) => ChangeState(current!.Settled,false);
    void ChangeState(bool settled,bool archived)
    {
        if (busy || current == null) return;
        db.State(current.Id,settled,archived);
        Navigation();
    }
    long EnsureChat(string title)
    {
        if (selected == null)
        {
            drafts.Remove((source,null));
            selected = db.Create(source,title.Split('\n')[0].Trim());
        }
        return selected.Value;
    }
    void Append(long id,string speaker,string text,byte[]? preview = null)
    {
        if (closed) return;
        db.Save(id,speaker,text,preview);
        if (selected == id) Message(speaker,text,preview);
        if (id != workingId) Navigation();
    }
    void Message(string speaker,string msg,byte[]? preview = null)
    {
        bool mine = speaker == "You";
        var markers=System.Text.RegularExpressions.Regex.Matches(msg,@"\n\[\[trend:(\d+):(\d+)\]\]");
        if(!mine && markers.Count>0) msg=msg[..markers[0].Index];
        if (!mine) Chat.Children.Add(new TextBlock {
            Text = "◆  " + (speaker == "GoblinGPT" ? "Goblin GPT" : speaker),
            Foreground = Ink("#A8D977"), FontWeight = FontWeights.SemiBold
        });
        var body = new StackPanel();
        if (mine && preview != null && PreviewButton(preview) is Button button)
        {
            body.Children.Add(button);
            if (msg.StartsWith(ImageMarker, StringComparison.Ordinal)) msg = msg[ImageMarker.Length..];
        }
        body.Children.Add(new TextBox { Text = msg, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = Foreground, IsTabStop = false });
        Chat.Children.Add(new Border {
            Background = mine ? Ink("#303533") : Brushes.Transparent,
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(13,13, mine ? 3 : 13,13),
            Padding = new Thickness(mine ? 12 : 0,7,mine ? 12 : 0,7),
            Margin = new Thickness(mine ? 30 : 0,3,0,17),
            Child = body
        });
        if(!mine)
            foreach(System.Text.RegularExpressions.Match m in markers.Take(4))
                if(int.TryParse(m.Groups[1].Value,out var item) && long.TryParse(m.Groups[2].Value,out var at) && at<=Store.Now+86400)
                    AddChart(item,at);
        Scroll.ScrollToEnd();
    }

    // Exercises the real controls only in the temporary --preview database.
    internal void CheckChats()
    {
        Width = 465;
        Height = 655;
        UpdateLayout();
        ToggleTools(this,new());
        UpdateLayout();
        if (Composer.ActualWidth < 250 || !Tools.IsVisible || Scroll.ActualHeight < 30)
            throw new InvalidOperationException("Compact layout failed");
        Width = 850;
        Height = 690;
        UpdateLayout();
        long first = EnsureChat("Flask margins");
        Append(first,"You","Should I craft 20 flasks or sell the herbs?");
        SelectChat(null);
        long second = EnsureChat("Ore prices");
        Append(second,"You","What did ore sell for?");
        int before = Chat.Children.Count;
        Append(first,"GoblinGPT","Craft the flasks. After the auction cut, you would earn 84g more than selling the herbs.\n\n20 flasks at 24g each = 480g\nAuction cut = 24g\nHerb value = 372g\n\nThat leaves 4g 20s extra per flask.");
        if (Chat.Children.Count != before) throw new InvalidOperationException("Misrouted reply");
        ChangeState(true,false);
        ChangeState(true,true);
        UpdateLayout();
        if (!Archived.IsVisible || !Equals(ArchiveGroup.Tag,"1") || !Equals(SettledGroup.Tag,"0"))
            throw new InvalidOperationException("Archived thread group failed");
        if (Composer.IsVisible || !Restore.IsVisible) throw new InvalidOperationException("Archive failed");
        RestoreChat(this,new());
        UpdateLayout();
        if (!Settled.IsVisible || !Equals(SettledGroup.Tag,"1") || !Equals(ArchiveGroup.Tag,"0"))
            throw new InvalidOperationException("Settled thread group failed");
        if (current?.Settled != true || current.Archived) throw new InvalidOperationException("Restore failed");
        const string unicode = "🪙 Gold · Χρυσός · Золото · 金 · 골드";
        Append(first,"GoblinGPT",unicode);
        SelectChat(first);
        var reply = (TextBox)((StackPanel)((Border)Chat.Children[^1]).Child).Children[0];
        if (reply.Text != unicode || !reply.FontFamily.Source.Contains("Segoe UI Emoji"))
            throw new InvalidOperationException("Unicode chat text or emoji fallback missing");
        SettledGroup.IsExpanded = ArchiveGroup.IsExpanded = false;
        Side.Visibility = Visibility.Visible;
    }

    internal void CheckWorkingThreads()
    {
        UpdateLayout();
        long id = selected!.Value;
        bool moved = false, stayed = false;
        Run("Checking thread", () =>
        {
            moved = WorkingGroup.IsVisible && Active.Children.Count == 0 &&
                Working.Children.Count == 1 && Working.TranslatePoint(new(),ThreadPane).Y > ThreadPane.ActualHeight / 2 &&
                (!SystemParameters.ClientAreaAnimation || ThreadMotion.Children.Count == 1);
            SelectChat(null);
            stayed = Working.Children.Count == 1 && ((Store.Chat)((Grid)Working.Children[0]).Tag).Id == id;
            Append(id,"GoblinGPT","Done");
            return Task.CompletedTask;
        },id).GetAwaiter().GetResult();
        if (!moved || !stayed || WorkingGroup.IsVisible || Active.Children.Count != 1 || selected != null)
            throw new InvalidOperationException("Working thread routing failed");
        SelectChat(id);
        Run("Checking failure", () => Task.FromException(new Exception("Offline test")),id).GetAwaiter().GetResult();
        if (WorkingGroup.IsVisible || Active.Children.Count != 1 || workTimer.IsEnabled ||
            (SystemParameters.ClientAreaAnimation && ThreadMotion.Children.Count != 1))
            throw new InvalidOperationException("Working thread did not return after failure");
        Navigation();
    }
}
