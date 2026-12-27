using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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
    void Navigation()
    {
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
        Settled.Children.Clear();
        Archived.Children.Clear();
        foreach (var chat in chats)
        {
            bool chosen = chat.Id == selected;
            var panel = chat.Archived ? Archived : chat.Settled ? Settled : Active;
            panel.Children.Add(ThreadCard(chat,chosen));
            if (chosen && chat.Archived) ArchiveGroup.IsExpanded = true;
            else if (chosen && chat.Settled) SettledGroup.IsExpanded = true;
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
        Navigation();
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
        if (Composer.IsVisible || !Restore.IsVisible) throw new InvalidOperationException("Archive failed");
        RestoreChat(this,new());
        if (current?.Settled != true || current.Archived) throw new InvalidOperationException("Restore failed");
        SelectChat(first);
        SettledGroup.IsExpanded = ArchiveGroup.IsExpanded = false;
        Side.Visibility = Visibility.Visible;
    }
}
