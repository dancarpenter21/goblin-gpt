using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualBasic;

namespace GoblinGPT;

public partial class MainWindow : Window
{
    readonly Store db;
    readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        @"World of Warcraft\_forever_\WTF\Account");
    const string Disclaimer = "ChatGPT receives messages, attached images, thread context and requested game data.";
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(10) };
    FileSystemWatcher? watcher;
    Ledger ledger = null!;
    Advisor? bot;
    bool busy, online, adjusted, updating, closed;
    string source = "";
    string gameplay="", browsing="";
    bool playing;
    long nextMaintenance, minute;
    bool? simulatedGame;
    static bool Running()
    {
        bool found=false;
        foreach(var process in System.Diagnostics.Process.GetProcessesByName("Wow"))
        {
            using(process)
            {
                try { found |= process.MainModule?.FileName.Contains(@"\_forever_\",StringComparison.OrdinalIgnoreCase)==true; }
                catch(System.ComponentModel.Win32Exception) { found=true; }
                catch(InvalidOperationException) {}
            }
        }
        return found;
    }
    List<string> sources = [], items = [];

    public MainWindow(string? preview = null)
    {
        db = new(preview ?? Program.Home);
        if (preview != null) root = preview;
        InitializeComponent();
        workTimer.Tick += (_, _) => UpdateElapsed();
        SizeChanged += (_,_) => {
            if ((ActualWidth < 660) != narrow) Side.Visibility = ActualWidth < 660 ? Visibility.Collapsed : Visibility.Visible;
            narrow = ActualWidth < 660;
            if (ActualWidth < 700 && Tools.IsVisible) Side.Visibility = Visibility.Collapsed;
        };
        Units.ItemsSource = new[] { "Stack buyout", "Unit buyout" };
        Fees.ItemsSource = new[] { "5% cut", "15% cut" };
        Units.SelectedIndex=db.Preference("unit")=="1"?1:0;
        Fees.SelectedIndex=db.Preference("fee")=="1"?1:0;
        Question.TextChanged += (_, _) => Hint.Visibility = Question.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        gameplay=db.Preference("gameplay");
        Refresh();
        foreach (var selector in new[] { Characters, Fees, Units })
            selector.SelectionChanged += (_, _) => { if (!updating) {
                if(selector==Units || selector==Fees)
                    db.Preference(selector==Units?"unit":"fee",selector.SelectedIndex.ToString());
                if(selector==Characters) {
                    browsing="";
                    gameplay=Characters.SelectedIndex<=0?"":SelectedSource;
                    db.Preference("gameplay",gameplay);
                }
                LoadSnapshot();
            } };
        if (preview == null) Loaded += Connect;
        else { Auth.Content = "ChatGPT ✓"; Note.Text = Disclaimer; }
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        if (Directory.Exists(root))
        {
            watcher = new(root, "GoblinGPT.lua") { IncludeSubdirectories = true };
            watcher.Created += Change;
            watcher.Changed += Change;
            watcher.Renamed += Change;
            watcher.EnableRaisingEvents = true;
        }
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            workTimer.Stop();
            watcher?.Dispose();
            bot?.Dispose();
            db.Dispose();
        };
    }

    void Change(object sender, FileSystemEventArgs e) => Dispatcher.InvokeAsync(Refresh);
    void Refresh()
    {
        if (busy || closed) return;
        bool wasPlaying=playing;
        playing=simulatedGame??Running();
        if(playing) browsing="";
        bool expired=false;
        if(Store.Now>=nextMaintenance) { expired=db.Expire(); nextMaintenance=Store.Now+60; }
        HashSet<string> changed = [];
        try
        {
            if (Directory.Exists(root))
                foreach (var file in Directory.EnumerateFiles(root, "GoblinGPT.lua", SearchOption.AllDirectories))
                {
                    var parts = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar);
                    if (parts.Length != 5 || parts[3] != "SavedVariables") continue;
                    try { if (db.Import(file)) changed.Add(file); }
                    catch (Exception) { Note.Text = "Incomplete sync. Keeping the last usable snapshot."; }
                }
        }
        catch (IOException) { Note.Text = "Could not read WoW files. Retrying shortly."; }
        if (source == "" || changed.Count > 0 || playing!=wasPlaying || expired)
        {
            updating = true;
            string desired=browsing!=""?browsing:gameplay;
            sources = db.Sources();
            Characters.ItemsSource = sources.Select(s => s == "demo" ? "Demo · sample prices" :
                $"{Directory.GetParent(s)!.Parent!.Name} · {Directory.GetParent(s)!.Parent!.Parent!.Name}").Prepend("Auto · last synced").ToList();
            Characters.SelectedIndex = sources.IndexOf(desired) + 1;
            updating = false;
            if (source != SelectedSource || changed.Contains(source) || expired) LoadSnapshot();
            if(expired) SelectChat(db.Chats(source).Any(x=>x.Id==selected)?selected:null);
            if(playing!=wasPlaying) Navigation();
            foreach(var card in Chat.Children.OfType<Expander>()) UpdateCard(card);
        }
        if(minute!=Store.Now/60) { minute=Store.Now/60; Navigation(); }
        UpdateStatus();
    }
    string SelectedSource => sources[Math.Max(0, Characters.SelectedIndex - 1)];
    string CharacterLabel => source == "demo" ? "Demo · sample prices" : ledger.Character;
    void UpdateStatus() => Status.Text = (source == "demo" ? "" :
        (Characters.SelectedIndex == 0 ? "Last synced · " : "Selected · ") + CharacterLabel + "\n") +
        ledger.Status + (adjusted ? "   •   Adjusted" : "");
    void LoadSnapshot()
    {
        bool switched = source != SelectedSource;
        source = SelectedSource;
        bool unit = Units.SelectedIndex == 1;
        string owner=source;
        Ledger snapshot=null!;
        ledger = snapshot = new Ledger(db.Snapshot(source), unit, Fees.SelectedIndex == 0 ? 5 : 15)
        {
            PriceHistory = id => Dispatcher.Invoke(() => db.PriceHistory(owner, id, unit)),
            Analyze = (action,term,offset,patch) => {
                using var read=db.OpenReader();
                return snapshot.Analytics(read,owner,unit,action,term,offset,patch);
            }
        };
        adjusted = false;
        UpdateStatus();
        if (bot != null) bot.ThreadId = null;
        var ids = ledger.Bags.Keys.OrderBy(ledger.Label).ToList();
        items = [.. ids.Select(i => i.ToString()), "all"];
        Items.ItemsSource = ids.Select(ledger.Label).Append("All bags").ToList();
        Items.SelectedIndex = 0;

        Profile.Content = new TextBlock { Text = CharacterLabel, TextTrimming = TextTrimming.CharacterEllipsis };
        if (switched) SelectChat(db.Chats(source).FirstOrDefault(c => !c.Archived && !c.Settled)?.Id);
    }
    internal void CheckCharacterSelection()
    {
        var stamp = DateTime.UtcNow.AddMinutes(-1);
        void Sync(string name)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "account", "realm", name, "SavedVariables"));
            var file = Path.Combine(dir.FullName, "GoblinGPT.lua");
            File.WriteAllText(file, Ledger.Demo.Replace("|Demo|", $"|{name}|"));
            File.SetLastWriteTimeUtc(file, stamp = stamp.AddSeconds(2));
            Refresh();
        }
        simulatedGame=true;
        Sync("Alice");
        long first=EnsureChat("Alice trading");
        Append(first,"You","Check stock");
        Sync("Bob");
        if (!CharacterLabel.StartsWith("Bob ")) throw new Exception("Auto selection failed");
        Characters.SelectedIndex = 1;
        Sync("Alice");
        if (!CharacterLabel.StartsWith("Bob ")) throw new Exception("Manual selection changed");
        long second=EnsureChat("Bob trade");
        Append(second,"You","Review herbs");
        if(Active.Children.Count!=1) throw new Exception("Online filter");
        simulatedGame=false;
        Refresh();
        if(Active.Children.Count!=2) throw new Exception("Offline threads");
        var card=(Grid)Active.Children[1];
        ((Button)card.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(selected!=first || !CharacterLabel.StartsWith("Alice ")) throw new Exception("Offline chat context");
        simulatedGame=true;
        Refresh();
        if(selected!=second || !CharacterLabel.StartsWith("Bob ")) throw new Exception("Gameplay selection");
        Characters.SelectedIndex = 0;
        Append(first,"GoblinGPT",$"History\n[[trend:6359:{ledger.ScanTime}]]");
        var chart=Chat.Children.OfType<Expander>().Single();
        chart.IsExpanded=true;
        UpdateLayout();
        if (!CharacterLabel.StartsWith("Alice ")) throw new Exception("Returning to Auto failed");
    }
    void TogglePin(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        Pin.Content = Topmost ? "Unpin" : "Pin";
    }
    void Reset(object sender, RoutedEventArgs e) => LoadSnapshot();
    void Adjust(object sender, RoutedEventArgs e)
    {
        bool gold = items[Items.SelectedIndex] == "all";
        int id = gold ? 0 : int.Parse(items[Items.SelectedIndex]);
        busy = true;
        var value = Interaction.InputBox(gold ? "Available copper" : ledger.Label(id), "Working inventory",
            (gold ? ledger.Gold : ledger.Bags[id]).ToString());
        busy = false;
        if (!long.TryParse(value, out var n) || n < 0 || n > (gold ? 100000000000L : 1000000)) return;
        if (gold) ledger.Gold = n; else ledger.Bags[id] = n;
        adjusted = true;
        if (bot != null) bot.ThreadId = null;
        UpdateStatus();
    }
    async Task Run(string status, Func<Task> job, long? thread = null)
    {
        if (busy) return;
        busy = true;
        More.IsEnabled = false;
        var origin = selected;
        Note.Text = status;
        Reports.IsEnabled = Actions.IsEnabled = Selectors.IsEnabled = Send.IsEnabled = Auth.IsEnabled = false;
        try
        {
            if (thread != null) SetWorking(thread);
            await job();
        }
        catch (Exception ex)
        {
            if (closed) return;
            string error = ex is OperationCanceledException ? "ChatGPT timed out. Reconnect to retry." : ex.Message;
            if (origin == selected) Message("GoblinGPT",error);
            else MessageBox.Show(this,error,"Request failed");
            bot?.Dispose();
            bot = null;
            online = false;
        }
        finally
        {
            busy = false;
            Reports.IsEnabled = Actions.IsEnabled = Selectors.IsEnabled = Send.IsEnabled = Auth.IsEnabled = true;
            Auth.Content = online ? "ChatGPT ✓" : bot == null ? "Reconnect" : "Sign in";
            More.IsEnabled = true;
            SetWorking(null);
            Note.Text = online ? Disclaimer : "Open settings to sign in or reconnect to ChatGPT.";
        }
    }
    async void Connect(object sender, RoutedEventArgs e)
    {
        await Run("Checking ChatGPT sign-in…", async () =>
        {
            bool login = bot != null && !online;
            if (bot == null)
            {
                bot = new Advisor(Program.Home);
                await bot.Initialize();
            }
            online = await bot.SignedIn() || (login && await bot.Login());
        });
    }
    async void Report(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        string query = (string)button.Tag;
        await Run("Checking snapshot…", async () =>
        {
            long budget = -1;
            if (query == "invest")
            {
                string amount = Interaction.InputBox("Maximum spend in gold (limited to available gold)", "Investment plan",
                    Math.Min(100m, ledger.Gold / 10000m).ToString());
                if (amount == "") return;
                if (!decimal.TryParse(amount, out var gold) || gold < 0 || gold > long.MaxValue / 10000m)
                {
                    Message("Budget", "Enter a positive amount in gold or zero.");
                    return;
                }
                budget = (long)(gold * 10000m);
                var choice = MessageBox.Show(this, "Include your bag materials? Choose No to buy all ingredients at auction.",
                    "Investment plan", MessageBoxButton.YesNoCancel);
                if (choice == MessageBoxResult.Cancel) return;
                query = choice == MessageBoxResult.Yes ? "combined" : "market";
            }
            else if (query is "recipes" or "prices")
            {
                var filter = Interaction.InputBox(query == "recipes" ? "Output or ingredient (leave blank for all)" : "Item name or ID", "Search");
                if (query == "prices" && string.IsNullOrWhiteSpace(filter)) return;
                query += " " + filter;
            }
            var target = selected;
            if (target != null) SetWorking(target);
            var report = await Task.Run(() => ledger.Plan(query, budget));
            if (closed || target != selected) return;
            int first = Chat.Children.Count;
            Tools.Visibility = Visibility.Collapsed;
            Message(button.Content.ToString()!, report);
            if(query.StartsWith("prices ") && ledger.Resolve(query[7..]) is int match && match>0)
                AddChart(match,ledger.ScanTime);
            Chat.UpdateLayout();
            ((FrameworkElement)Chat.Children[first]).BringIntoView();
        });
    }
    async void Plan(object sender, RoutedEventArgs e)
    {
        if (busy || current?.Archived == true) return;
        long target = EnsureChat("Crafting plan: " + Items.Text);
        Tools.Visibility = Visibility.Collapsed;
        string item = items[Items.SelectedIndex];
        await Run("Comparing crafts with raw sales…", async () =>
        {
            var plan = await Task.Run(() => ledger.Plan(item));
            Append(target,"Crafting plan",plan);
        }, target);
    }
    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; Ask(sender, e); }
    }
    async void Ask(object sender, RoutedEventArgs e)
    {
        string q = Question.Text.Trim();
        var bitmap = Thumbnail.Source as System.Windows.Media.Imaging.BitmapSource;
        if (busy || current?.Archived == true || (q == "" && bitmap == null)) return;
        if (!online) { Connect(sender, e); return; }
        if (q == "") q = "What can you tell me about this image?";
        ShowImage(null);
        Question.Clear();
        long target = EnsureChat(q);
        await Run("Consulting your goblin…", async () =>
        {
            var memory = db.Recall(target);
            var context = (source == "demo" ? "Fictional demo. " : "") + (adjusted ? "Working estimates. " : "");
            var advisor = bot!;
            var request=ledger;
            byte[]? png = null, preview = null;
            if (bitmap != null)
            {
                (png, preview) = await Task.Run(() => PrepareImage(bitmap));
                if (closed) return;
            }
            Append(target,"You",bitmap == null ? q : ImageMarker + q, preview);
            var reply = await Task.Run(() => advisor.Ask(context + q, request, memory, png));
            foreach(int item in advisor.Inspected.Take(4))
                reply+=$"\n[[trend:{item}:{request.ScanTime}]]";
            Append(target,"GoblinGPT",reply);
        }, target);
    }
}
