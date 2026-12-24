using System.IO;
using System.Net.Http;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Trackr.Native.Models;
using Trackr.Native.Services;

namespace Trackr.Native;

public partial class MainWindow : Window
{
    private readonly TrackrStore _store = new();
    private readonly GmailConnector _gmail;
    private DesktopNotifier? _notifier;
    private readonly DispatcherTimer _reminderTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly DispatcherTimer _gmailSyncTimer = new() { Interval = TimeSpan.FromMinutes(15) };
    private bool _isSyncing;
    private DataGrid? _reviewQueueGrid;
    private DataGrid? _recentActivityGrid;
    private string _page = "Dashboard";
    private string? _currentApplicationFilter;
    private readonly string[] _stages = ["Saved", "Applying", "Applied", "Assessment", "Interview", "Final Stage", "Offer", "Rejected"];

    public MainWindow()
    {
        InitializeComponent();
        _gmail = new GmailConnector(_store);
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => { _reminderTimer.Stop(); _gmailSyncTimer.Stop(); _notifier?.Dispose(); };
        _reminderTimer.Tick += (_, _) => CheckInterviewReminders();
        _gmailSyncTimer.Tick += async (_, _) => await SyncGmailInBackground();
        ShowPage("Dashboard");
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _notifier = new DesktopNotifier(new WindowInteropHelper(this).Handle);
        _reminderTimer.Start();
        CheckInterviewReminders();
        try { await _gmail.RestoreAsync(); }
        catch { /* The user can reconnect from Email Sync if the saved token has expired or been revoked. */ }
        UpdateProfileDisplay();
        if (_gmail.IsConnected) _gmailSyncTimer.Start();
        if (_page == "Email Sync") ShowPage("Email Sync");
    }

    private void UpdateProfileDisplay()
    {
        var name = _store.Data.Profile.Name;
        var email = _store.Data.Gmail.Connected ? _store.Data.Gmail.Email : "Connect Gmail";
        if (string.IsNullOrWhiteSpace(name) || name.Equals("Kimberley", StringComparison.OrdinalIgnoreCase))
            name = _store.Data.Gmail.Connected && !string.IsNullOrWhiteSpace(_store.Data.Gmail.Email)
                ? _store.Data.Gmail.Email.Split('@')[0]
                : "Trackr user";
        ProfileDisplayName.Text = name;
        ProfileDisplayEmail.Text = email;
        var initials = string.Join("", name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(part => part[0])).ToUpperInvariant();
        ProfileInitials.Text = string.IsNullOrWhiteSpace(initials) ? "T" : initials;
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string page) ShowPage(page);
    }

    private void UpdateNavigationSelection(string page)
    {
        var buttons = new[]
        {
            NavDashboard, NavApplications, NavEmail, NavInterviews,
            NavContacts, NavDocuments, NavAnalytics, NavSettings
        };

        foreach (var button in buttons)
        {
            var isSelected = string.Equals(button.Tag?.ToString(), page, StringComparison.Ordinal);
            button.Background = isSelected ? Brush("#7050C8") : Brushes.Transparent;
            button.Foreground = isSelected ? Brushes.White : Brush("#E1DDEC");
            button.FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
        }
    }

    private void ShowPage(string page)
    {
        _page = page;
        UpdateNavigationSelection(page);
        var subtitles = new Dictionary<string, string>
        {
            ["Dashboard"] = "Your career search, organised.", ["Applications"] = "Track every opportunity from saved to offer.",
            ["Email Sync"] = "Let your inbox keep Trackr up to date.", ["Interviews"] = "Stay ready for every conversation.",
            ["Contacts"] = "Keep recruiters and useful connections together.", ["Documents"] = "Manage the versions you apply with.",
            ["Analytics"] = "Understand what is working in your job search.", ["Settings"] = "Manage Trackr and email connection."
        };
        PageTitle.Text = page; PageSubtitle.Text = subtitles[page];
        AddButton.Visibility = page is "Dashboard" or "Applications" or "Interviews" or "Contacts" or "Documents" ? Visibility.Visible : Visibility.Collapsed;
        AddButton.Content = page switch { "Interviews" => "＋  Add interview", "Contacts" => "＋  Add contact", "Documents" => "＋  Upload document", _ => "＋  Add application" };
        PageContent.Children.Clear();
        switch (page)
        {
            case "Dashboard": BuildDashboard(); break;
            case "Applications": BuildApplications(); break;
            case "Email Sync": BuildEmail(); break;
            case "Interviews": BuildInterviews(); break;
            case "Contacts": BuildContacts(); break;
            case "Documents": BuildDocuments(); break;
            case "Analytics": BuildAnalytics(); break;
            case "Settings": BuildSettings(); break;
        }
    }

    private Border Card(UIElement content, Thickness? margin = null)
    {
        var border = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(20), BorderBrush = Brush("#ECEAF1"), BorderThickness = new Thickness(1), Margin = margin ?? new Thickness(0, 0, 0, 16), Child = content };
        border.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = .06 };
        return border;
    }
    private TextBlock Heading(string text, double size = 17) => new() { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = Brush("#17171C"), Margin = new Thickness(0, 0, 0, 14) };
    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    private void BuildDashboard()
    {
        var apps = _store.Data.Applications;
        var row = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 16) };
        AddMetric(row, "Total applications", apps.Count.ToString(), "Across all stages");
        AddMetric(row, "Interviews", apps.Count(a => a.Stage is "Interview" or "Final Stage").ToString(), "Interview or final stage");
        AddMetric(row, "Offers", apps.Count(a => a.Stage == "Offer").ToString(), "Offers received");
        AddMetric(row, "Response rate", ResponseRate() + "%", "Applications with a response");
        PageContent.Children.Add(row);
        PageContent.Children.Add(Card(new StackPanel { Children = { Heading("Recent applications"), BuildRecentApplications(apps.OrderByDescending(a => a.UpdatedAt).Take(8).ToList()) } }));
        var next = _store.Data.Interviews.OrderBy(x => x.Date).FirstOrDefault();
        var text = next is null ? "No interviews scheduled yet." : $"{next.Company} — {next.Role}\n{next.Date} at {next.Time} · {next.Format}";
        PageContent.Children.Add(Card(new StackPanel { Children = { Heading("Next interview"), new TextBlock { Text = text, FontSize = 14, Foreground = Brush("#555563"), TextWrapping = TextWrapping.Wrap } } }));
    }
    private UIElement BuildRecentApplications(List<ApplicationItem> apps)
    {
        var list = new StackPanel();
        if (apps.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = "No applications yet. Add your first opportunity to get started.", Foreground = Brush("#777483"), FontSize = 13, Margin = new Thickness(2, 8, 2, 8) });
            return list;
        }

        foreach (var app in apps)
        {
            var latestEmail = _store.Data.EmailEvents
                .Where(e => e.ApplicationId == app.Id ||
                    (!string.IsNullOrWhiteSpace(e.Company) && e.Company.Contains(app.Company, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(e => e.ReceivedAt)
                .FirstOrDefault();
            var domain = DomainFor(app.Company, app.Link, latestEmail?.From);

            var row = new Grid { MinHeight = 76, Margin = new Thickness(0, 3, 0, 3), Background = Brushes.White, Cursor = System.Windows.Input.Cursors.Hand };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.0, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.6, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            var company = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 8, 10, 8) };
            company.Children.Add(CreateCompanyLogo(app.Company, domain, 44));
            var companyText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            companyText.Children.Add(new TextBlock { Text = app.Company, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Brush("#17151E"), TextTrimming = TextTrimming.CharacterEllipsis });
            companyText.Children.Add(new TextBlock { Text = domain ?? "Company", FontSize = 11, Foreground = Brush("#777483"), TextTrimming = TextTrimming.CharacterEllipsis });
            company.Children.Add(companyText);
            Grid.SetColumn(company, 0); row.Children.Add(company);

            var role = new TextBlock { Text = app.Role, FontSize = 13, Foreground = Brush("#34313D"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 8, 12, 8) };
            Grid.SetColumn(role, 1); row.Children.Add(role);

            var palette = StagePalette(app.Stage);
            var badge = new Border
            {
                Background = Brush(palette.Background), BorderBrush = Brush(palette.Border), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6, 10, 6),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = app.Stage, Foreground = Brush(palette.Foreground), FontSize = 11, FontWeight = FontWeights.SemiBold }
            };
            Grid.SetColumn(badge, 2); row.Children.Add(badge);

            var date = new TextBlock { Text = string.IsNullOrWhiteSpace(app.DateApplied) ? "—" : app.DateApplied, FontSize = 12, Foreground = Brush("#777483"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 4, 0) };
            Grid.SetColumn(date, 3); row.Children.Add(date);

            row.MouseLeftButtonUp += (_, _) => _ = ShowApplicationDetailsAsync(app);
            row.ToolTip = "Open application details and related emails";
            list.Children.Add(row);
            list.Children.Add(new Border { Height = 1, Background = Brush("#F0EEF4"), Margin = new Thickness(0, 2, 0, 2) });
        }
        return list;
    }

    private void AddMetric(Panel parent, string title, string value, string note)
    {
        var stack = new StackPanel { Children = { new TextBlock { Text = title, Foreground = Brush("#777887"), FontSize = 12 }, new TextBlock { Text = value, FontSize = 28, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 7, 0, 3) }, new TextBlock { Text = note, Foreground = Brush("#777887"), FontSize = 11 } } };
        parent.Children.Add(Card(stack, new Thickness(0, 0, 12, 0)));
    }
    private int ResponseRate()
    {
        var total = _store.Data.Applications.Count(a => a.Stage != "Saved" && a.Stage != "Applying");
        if (total == 0) return 0;
        return (int)Math.Round(100.0 * _store.Data.Applications.Count(a => a.Stage is "Assessment" or "Interview" or "Final Stage" or "Offer" or "Rejected") / total);
    }
    private void BuildApplications() => RenderApplications(null);

    private void RenderApplications(string? stageFilter)
    {
        _currentApplicationFilter = stageFilter;
        PageContent.Children.Clear();
        if (stageFilter is null)
        {
            PageTitle.Text = "Applications";
            PageSubtitle.Text = "Track every opportunity from saved to offer.";
        }
        else
        {
            PageTitle.Text = stageFilter + " Applications";
            PageSubtitle.Text = $"All applications currently in {stageFilter.ToLowerInvariant()} ({_store.Data.Applications.Count(a => a.Stage == stageFilter)}).";
            var back = ActionButton("←  Back to all applications", "#EEEAFE", "#6746E8");
            back.HorizontalAlignment = HorizontalAlignment.Left;
            back.Margin = new Thickness(0, 0, 0, 14);
            back.Click += (_, _) => ShowPage("Applications");
            PageContent.Children.Add(back);
        }

        var pipeline = new WrapPanel { Margin = new Thickness(0, 0, 0, 18), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var item in _stages)
        {
            var count = _store.Data.Applications.Count(a => a.Stage == item);
            var palette = StagePalette(item);
            var icon = item switch { "Saved" => "▱", "Applying" => "▯", "Applied" => "➤", "Assessment" => "▱", "Interview" => "▦", "Final Stage" => "♜", "Offer" => "◇", _ => "⊗" };
            var body = new StackPanel();
            body.Children.Add(new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Brush(palette.Background), HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = icon, Foreground = Brush(palette.Foreground), FontSize = 19, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            body.Children.Add(new TextBlock { Text = item, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brush("#4C4958"), Margin = new Thickness(0, 8, 0, 2) });
            body.Children.Add(new TextBlock { Text = count.ToString(), FontSize = 25, FontWeight = FontWeights.Bold, Foreground = Brush("#17151E") });
            body.Children.Add(new TextBlock { Text = count == 1 ? "Application" : "Applications", FontSize = 11, Foreground = Brush("#777483") });
            var button = new Button { Content = body, Width = 145, MinHeight = 150, Background = stageFilter == item ? Brush(palette.Background) : Brushes.White, BorderBrush = stageFilter == item ? Brush(palette.Foreground) : Brush("#ECEAF1"), BorderThickness = new Thickness(stageFilter == item ? 1.5 : 1), Padding = new Thickness(12, 14, 8, 12), Margin = new Thickness(0, 0, 10, 10), HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top, ToolTip = $"Show {item} applications" };
            button.Click += (_, _) => RenderApplications(item);
            pipeline.Children.Add(button);
        }
        PageContent.Children.Add(pipeline);

        var all = _store.Data.Applications.Where(a => stageFilter is null || a.Stage == stageFilter).ToList();
        var tools = new Grid { Margin = new Thickness(0, 0, 0, 14), MinWidth = 760 };
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var search = new TextBox { Height = 42, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Search by company or role" };
        Grid.SetColumn(search, 0); tools.Children.Add(search);
        var companyFilter = new ComboBox { Height = 42, Margin = new Thickness(12, 0, 0, 0), ItemsSource = new[] { "All Companies" }.Concat(all.Select(a => a.Company).Distinct().OrderBy(x => x)).ToList(), SelectedIndex = 0 };
        Grid.SetColumn(companyFilter, 1); tools.Children.Add(companyFilter);
        var sort = new ComboBox { Height = 42, Margin = new Thickness(12, 0, 0, 0), ItemsSource = new[] { "Newest First", "Oldest First", "Company A–Z" }, SelectedIndex = 0 };
        Grid.SetColumn(sort, 2); tools.Children.Add(sort);
        PageContent.Children.Add(tools);
        var tableHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        PageContent.Children.Add(tableHost);
        void RefreshTable()
        {
            IEnumerable<ApplicationItem> filtered = all;
            if (!string.IsNullOrWhiteSpace(search.Text)) filtered = filtered.Where(a => (a.Company + " " + a.Role).Contains(search.Text, StringComparison.OrdinalIgnoreCase));
            if (companyFilter.SelectedItem?.ToString() is string company && company != "All Companies") filtered = filtered.Where(a => a.Company == company);
            filtered = sort.SelectedItem?.ToString() switch { "Oldest First" => filtered.OrderBy(a => a.UpdatedAt), "Company A–Z" => filtered.OrderBy(a => a.Company), _ => filtered.OrderByDescending(a => a.UpdatedAt) };
            BuildApplicationTable(tableHost, filtered.ToList());
        }
        search.TextChanged += (_, _) => RefreshTable();
        companyFilter.SelectionChanged += (_, _) => RefreshTable();
        sort.SelectionChanged += (_, _) => RefreshTable();
        RefreshTable();
    }

    private void BuildApplicationTable(Panel host, List<ApplicationItem> apps)
    {
        host.Children.Clear();
        var outer = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), BorderBrush = Brush("#ECEAF1"), BorderThickness = new Thickness(1), Padding = new Thickness(0), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        var content = new StackPanel();
        var header = new Grid { Background = Brush("#F8F7FB"), Height = 48, HorizontalAlignment = HorizontalAlignment.Stretch };
        AddAppColumns(header);
        AddHeaderCell(header, "Company", 0); AddHeaderCell(header, "Status", 1); AddHeaderCell(header, "Applied On", 2); AddHeaderCell(header, "Email (Application)", 3); AddHeaderCell(header, "Actions", 4);
        content.Children.Add(header);
        if (apps.Count == 0)
            content.Children.Add(new TextBlock { Text = "No applications found.", Foreground = Brush("#777483"), Padding = new Thickness(22), FontSize = 14 });
        foreach (var app in apps)
        {
            var row = new Grid { MinHeight = 82, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            AddAppColumns(row);
            var companyStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 8, 8, 8) };
            var latestEmail = _store.Data.EmailEvents.Where(e => e.ApplicationId == app.Id || (!string.IsNullOrWhiteSpace(e.Company) && e.Company.Contains(app.Company, StringComparison.OrdinalIgnoreCase))).OrderByDescending(e => e.ReceivedAt).FirstOrDefault();
            var logoDomain = DomainFor(app.Company, app.Link, latestEmail?.From);
            companyStack.Children.Add(CreateCompanyLogo(app.Company, logoDomain, 46));
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            name.Children.Add(new TextBlock { Text = app.Company, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Brush("#17151E"), TextTrimming = TextTrimming.CharacterEllipsis });
            name.Children.Add(new TextBlock { Text = logoDomain ?? "Company", FontSize = 11, Foreground = Brush("#777483"), TextTrimming = TextTrimming.CharacterEllipsis }); companyStack.Children.Add(name);
            AddCell(row, companyStack, 0);
            var pal = StagePalette(app.Stage);
            AddCell(row, new Border { Background = Brush(pal.Background), BorderBrush = Brush(pal.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 5, 9, 5), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), Child = new TextBlock { Text = app.Stage, Foreground = Brush(pal.Foreground), FontWeight = FontWeights.SemiBold, FontSize = 11 } }, 1);
            AddCell(row, new TextBlock { Text = string.IsNullOrWhiteSpace(app.DateApplied) ? "—" : app.DateApplied, FontSize = 12, Foreground = Brush("#34313D"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis }, 2);
            var emailText = latestEmail is null ? "No email linked" : (!string.IsNullOrWhiteSpace(latestEmail.From) ? latestEmail.From : latestEmail.To);
            AddCell(row, new TextBlock { Text = emailText, FontSize = 12, Foreground = Brush("#34313D"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), ToolTip = emailText }, 3);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var view = new Button { Content = "◉", Width = 34, Height = 34, Background = Brushes.White, Foreground = Brush("#555263"), BorderBrush = Brush("#E3E0E9"), BorderThickness = new Thickness(1), ToolTip = "View application and full emails", Margin = new Thickness(0, 0, 5, 0) };
            view.Click += (_, _) => _ = ShowApplicationDetailsAsync(app);
            var edit = new Button { Content = "✎", FontSize = 16, Width = 34, Height = 34, Background = Brush("#EEEAFE"), Foreground = Brush("#6746E8"), BorderBrush = Brush("#D8CFFC"), BorderThickness = new Thickness(1), ToolTip = "Edit application", Margin = new Thickness(0, 0, 5, 0) };
            edit.Click += (_, _) => OpenApplicationEditor(app);
            var delete = new Button { Content = "×", FontSize = 22, Width = 34, Height = 34, Background = Brush("#FDEBEC"), Foreground = Brush("#B42332"), BorderBrush = Brush("#F4C7CB"), BorderThickness = new Thickness(1), ToolTip = "Delete application" };
            delete.Click += (_, _) => DeleteApplication(app, stageFilter: _currentApplicationFilter);
            actions.Children.Add(view); actions.Children.Add(edit); actions.Children.Add(delete); AddCell(row, actions, 4);
            row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not Button) _ = ShowApplicationDetailsAsync(app); };
            content.Children.Add(row);
            content.Children.Add(new Border { Height = 1, Background = Brush("#F0EEF4") });
        }
        outer.Child = content;
        host.Children.Add(outer);
    }

    private static void AddAppColumns(Grid grid)
    {
        foreach (var width in new[] { 2.0, 1.0, 1.1, 2.0, .9 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star), MinWidth = 0 });
    }

    private static void AddHeaderCell(Grid grid, string text, int column)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("#625E6D"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(label, column);
        grid.Children.Add(label);
    }

    private static void AddCell(Grid grid, FrameworkElement content, int column)
    {
        Grid.SetColumn(content, column);
        content.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(content);
    }
    private static readonly HttpClient LogoHttp = new() { Timeout = TimeSpan.FromSeconds(5) };

    private string? DomainFor(string company, string? jobLink = null, string? emailAddress = null)
    {
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Amazon"] = "amazon.com", ["Google"] = "google.com", ["Microsoft"] = "microsoft.com", ["Meta"] = "meta.com",
            ["Apple"] = "apple.com", ["Intel"] = "intel.com", ["Qualcomm"] = "qualcomm.com", ["Stripe"] = "stripe.com",
            ["Deloitte"] = "deloitte.com", ["EY"] = "ey.com", ["Ernst & Young"] = "ey.com", ["KPMG"] = "kpmg.com",
            ["Accenture"] = "accenture.com", ["MongoDB"] = "mongodb.com", ["Myworkday"] = "myworkdayjobs.com",
            ["Workday"] = "workday.com", ["HubSpot"] = "hubspot.com", ["ServiceNow"] = "servicenow.com",
            ["Autodesk"] = "autodesk.com", ["Pinterest"] = "pinterest.com", ["IBM"] = "ibm.com", ["Cisco"] = "cisco.com",
            ["HP"] = "hp.com", ["Arista"] = "arista.com", ["Qualtrics"] = "qualtrics.com", ["Globalization Partners"] = "g-p.com",
            ["Activision Blizzard"] = "activisionblizzard.com", ["Booking.com"] = "booking.com", ["LinkedIn"] = "linkedin.com",
            ["NVIDIA"] = "nvidia.com", ["Samsung"] = "samsung.com", ["Salesforce"] = "salesforce.com", ["TikTok"] = "tiktok.com"
        };
        if (known.TryGetValue(company.Trim(), out var domain)) return domain;
        if (!string.IsNullOrWhiteSpace(jobLink) && Uri.TryCreate(jobLink, UriKind.Absolute, out var jobUri)) return jobUri.Host.Replace("www.", "", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(emailAddress))
        {
            var address = emailAddress.Trim();
            var at = address.LastIndexOf('@');
            if (at >= 0 && at < address.Length - 1)
            {
                var host = address[(at + 1)..].TrimEnd('>', ')', ']');
                if (host.Contains('.') && !host.Equals("gmail.com", StringComparison.OrdinalIgnoreCase) && !host.Equals("outlook.com", StringComparison.OrdinalIgnoreCase)) return host;
            }
        }
        return null;
    }

    private Border CreateCompanyLogo(string company, string? domain, double size)
    {
        var fallback = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(company) ? "?" : company.Trim()[..1].ToUpperInvariant(),
            FontSize = size * .43, FontWeight = FontWeights.Bold, Foreground = Brush("#3B3549"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var image = new Image { Width = size - 12, Height = size - 12, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        var grid = new Grid(); grid.Children.Add(fallback); grid.Children.Add(image);
        var border = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(10), Background = Brushes.White,
            BorderBrush = Brush("#EEEAF4"), BorderThickness = new Thickness(1), Padding = new Thickness(5),
            Child = grid, ToolTip = domain is null ? company : $"{company} · {domain}"
        };
        if (!string.IsNullOrWhiteSpace(domain)) _ = LoadCompanyLogoAsync(domain, image, fallback);
        return border;
    }

    private async Task LoadCompanyLogoAsync(string domain, Image image, TextBlock fallback)
    {
        try
        {
            var cacheDirectory = System.IO.Path.Combine(_store.DataDirectory, "CompanyLogos");
            System.IO.Directory.CreateDirectory(cacheDirectory);
            var safeName = string.Concat(domain.Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_'));
            var cachePath = System.IO.Path.Combine(cacheDirectory, safeName + ".png");
            if (!System.IO.File.Exists(cachePath))
            {
                var bytes = await LogoHttp.GetByteArrayAsync($"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(domain)}&sz=128");
                if (bytes.Length == 0) return;
                await System.IO.File.WriteAllBytesAsync(cachePath, bytes);
            }
            var bitmap = new BitmapImage();
            using (var stream = System.IO.File.OpenRead(cachePath))
            {
                bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
            }
            await Dispatcher.InvokeAsync(() => { image.Source = bitmap; image.Visibility = Visibility.Visible; fallback.Visibility = Visibility.Collapsed; });
        }
        catch { /* Keep the company initial visible if a logo cannot be downloaded. */ }
    }

    private (string Background, string Foreground, string Border) StagePalette(string stage) => stage switch
    {
        "Rejected" => ("#FDEBEC", "#B42332", "#F4C7CB"),
        "Offer" => ("#E7F6EE", "#16804A", "#B9E6CC"),
        "Interview" or "Final Stage" => ("#EAF2FF", "#2459A6", "#C9DAF8"),
        "Assessment" => ("#FFF3E3", "#A85B12", "#F3D6B5"),
        "Applied" => ("#F0ECFF", "#6547C8", "#D8CFFC"),
        "Applying" => ("#E9F5FC", "#236A91", "#C7E4F2"),
        _ => ("#F0F0F3", "#626270", "#DDDEE4")
    };

    private void ShowStageCategory(string stage) => RenderApplications(stage);

    private async Task ShowApplicationDetailsAsync(ApplicationItem app)
    {
        PageContent.Children.Clear(); PageTitle.Text = app.Company; PageSubtitle.Text = app.Role; AddButton.Visibility = Visibility.Collapsed;
        var detailActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var back = ActionButton("← Back to applications", "#EEEAFE", "#6C55E8"); back.Click += (_, _) => ShowPage("Applications");
        var editApplication = ActionButton("✎  Edit application", "#6746E8", "White"); editApplication.Click += (_, _) => OpenApplicationEditor(app);
        detailActions.Children.Add(back); detailActions.Children.Add(editApplication); PageContent.Children.Add(detailActions);
        var info = new StackPanel();
        var companyHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        var firstRelatedEmail = _store.Data.EmailEvents.FirstOrDefault(e => e.ApplicationId == app.Id || (!string.IsNullOrWhiteSpace(e.Company) && e.Company.Contains(app.Company, StringComparison.OrdinalIgnoreCase)));
        companyHeader.Children.Add(CreateCompanyLogo(app.Company, DomainFor(app.Company, app.Link, firstRelatedEmail?.From), 58));
        companyHeader.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { new TextBlock { Text = app.Company, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Brush("#17151E") }, new TextBlock { Text = app.Role, FontSize = 13, Foreground = Brush("#777483"), TextWrapping = TextWrapping.Wrap } } });
        info.Children.Add(companyHeader);
        info.Children.Add(Heading("Application details"));
        var palette = StagePalette(app.Stage);
        info.Children.Add(new Border { Background = Brush(palette.Background), BorderBrush = Brush(palette.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = app.Stage, Foreground = Brush(palette.Foreground), FontWeight = FontWeights.SemiBold } });
        info.Children.Add(new TextBlock { Text = app.Role, FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 8), Foreground = Brush("#17171C") });
        info.Children.Add(new TextBlock { Text = $"Location: {app.Location}\nSalary: {app.Salary}\nDate applied: {app.DateApplied}\nDeadline: {app.Deadline}\nJob link: {app.Link}\nNotes: {app.Notes}", TextWrapping = TextWrapping.Wrap, Foreground = Brush("#555563"), LineHeight = 24 });
        PageContent.Children.Add(Card(info));
        var related = _store.Data.EmailEvents.Where(e => e.ApplicationId == app.Id || (!string.IsNullOrWhiteSpace(e.Company) && e.Company.Contains(app.Company, StringComparison.OrdinalIgnoreCase))).OrderByDescending(e => e.ReceivedAt).ToList();
        PageContent.Children.Add(Heading($"Company emails ({related.Count})"));
        if (related.Count == 0) PageContent.Children.Add(Card(new TextBlock { Text = _store.Data.Gmail.Connected ? "No matching emails have been synced yet. Go to Email Sync and select Sync now." : "Connect Gmail and sync your inbox to see the full company emails here.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("#777887") }));
        foreach (var ev in related)
        {
            if (string.IsNullOrWhiteSpace(ev.ApplicationId)) ev.ApplicationId = app.Id;
            if (string.IsNullOrWhiteSpace(ev.Body) && _gmail.IsConnected && !string.IsNullOrWhiteSpace(ev.GmailMessageId))
            {
                try { await _gmail.LoadFullEmailAsync(ev); } catch { /* Keep the synced snippet visible if Gmail cannot return this message. */ }
            }
            var emailCard = new StackPanel();
            emailCard.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(ev.Subject) ? "(No subject)" : ev.Subject, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush("#17171C") });
            emailCard.Children.Add(new TextBlock { Text = $"From: {ev.From}\nTo: {ev.To}\nReceived: {ev.ReceivedAt}", Foreground = Brush("#777887"), FontSize = 12, Margin = new Thickness(0, 7, 0, 10), TextWrapping = TextWrapping.Wrap });
            emailCard.Children.Add(new Border { Height = 1, Background = Brush("#E5E5EC"), Margin = new Thickness(0, 0, 0, 12) });
            emailCard.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(ev.Body) ? (string.IsNullOrWhiteSpace(ev.Snippet) ? "Full message unavailable. Check Gmail connection and sync again." : ev.Snippet) : ev.Body, Foreground = Brush("#33333D"), TextWrapping = TextWrapping.Wrap, LineHeight = 21, MaxHeight = 520 });
            var view = ActionButton("Open email in separate window", "#EEEAFE", "#6C55E8"); view.Margin = new Thickness(0, 12, 0, 0); view.HorizontalAlignment = HorizontalAlignment.Left; view.Click += async (_, _) => await ShowEmailDetailsAsync(ev, app); emailCard.Children.Add(view);
            PageContent.Children.Add(Card(emailCard));
        }
        _store.Save();
    }

    private async Task ShowEmailDetailsAsync(EmailEvent ev, ApplicationItem app)
    {
        try { if (string.IsNullOrWhiteSpace(ev.Body)) await _gmail.LoadFullEmailAsync(ev); }
        catch (Exception ex) { MessageBox.Show("Couldn't load the full email. Check that Gmail is connected.\n\n" + ex.Message, "Trackr email", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var window = new Window { Title = ev.Subject, Owner = this, Width = 850, Height = 700, MinWidth = 600, MinHeight = 450, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush("#F7F7FB") };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(Heading(ev.Subject, 22));
        panel.Children.Add(new TextBlock { Text = $"From: {ev.From}\nTo: {ev.To}\nCc: {ev.Cc}\nReceived: {ev.ReceivedAt}", Foreground = Brush("#666675"), TextWrapping = TextWrapping.Wrap, LineHeight = 23, Margin = new Thickness(0, 0, 0, 18) });
        panel.Children.Add(new Border { Height = 1, Background = Brush("#E5E5EC"), Margin = new Thickness(0, 0, 0, 16) });
        panel.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(ev.Body) ? ev.Snippet : ev.Body, TextWrapping = TextWrapping.Wrap, Foreground = Brush("#292933"), FontSize = 14, LineHeight = 22 });
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; window.Content = scroll; window.ShowDialog();
    }

    private DataGrid MakeGrid<T>(IEnumerable<T> rows)
    {
        var grid = new DataGrid { ItemsSource = rows.ToList(), MaxHeight = 430, MinHeight = 150, IsReadOnly = true, AutoGenerateColumns = true };
        return grid;
    }
    private DataGrid? FindGrid(DependencyObject? root)
    {
        if (root is DataGrid d) return d;
        if (root is Panel p) foreach (UIElement child in p.Children) { var found = FindGrid(child); if (found != null) return found; }
        if (root is Decorator dec) return FindGrid(dec.Child);
        return null;
    }
    private void DeleteApplication(ApplicationItem item, string? stageFilter = null)
    {
        if (MessageBox.Show($"Delete the {item.Company} application? This will keep the synced Gmail messages but unlink them from this application.", "Confirm delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _store.Data.Applications.RemoveAll(a => a.Id == item.Id);
        foreach (var email in _store.Data.EmailEvents.Where(e => e.ApplicationId == item.Id)) email.ApplicationId = null;
        _store.Save();
        RenderApplications(stageFilter);
    }

    private void DeleteSelectedInterview(DataGrid grid)
    {
        if (grid.SelectedItem is not InterviewItem interview) { MessageBox.Show("Select an interview first.", "Trackr"); return; }
        if (MessageBox.Show($"Delete the {interview.Company} interview?", "Confirm delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _store.Data.Interviews.RemoveAll(i => i.Id == interview.Id);
        _store.Save();
        ShowPage("Interviews");
    }
    private void UpdateSelectedStage(string stage)
    {
        var grid = FindGrid(PageContent);
        if (grid?.SelectedItem is not ApplicationItem item) { MessageBox.Show("Select an application first.", "Trackr"); return; }
        item.Stage = stage; item.UpdatedAt = DateTime.Now.ToString("s"); _store.Save(); ShowPage("Applications");
    }
    private Button ActionButton(string text, string bg, string fg) => new() { Content = text, Background = Brush(bg), Foreground = Brush(fg), Margin = new Thickness(0, 0, 4, 0) };

    private void BuildEmail()
    {
        var g = _store.Data.Gmail;
        var panel = new StackPanel();
        panel.Children.Add(Heading("Gmail connection"));
        panel.Children.Add(new TextBlock { Text = g.Connected ? $"Connected to {g.Email}" : "Gmail is not connected yet. Connect your Google account to scan recruitment emails.", Foreground = Brush("#555563"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new TextBlock { Text = g.LastSync is null ? "Last sync: Never" : $"Last sync: {g.LastSync}", Foreground = Brush("#777887"), Margin = new Thickness(0, 0, 0, 16) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var connect = ActionButton(g.Connected ? "Reconnect Gmail" : "Connect Gmail", "#6C55E8", "White"); connect.Click += async (_, _) => await ConnectGmail();
        var sync = ActionButton("Sync now", "#EEEAFE", "#6C55E8"); sync.IsEnabled = g.Connected; sync.Click += async (_, _) => await SyncGmail();
        var disconnect = ActionButton("Disconnect", "#FCEDEF", "#B83B4B"); disconnect.IsEnabled = g.Connected; disconnect.Click += async (_, _) => await DisconnectGmail();
        buttons.Children.Add(connect); buttons.Children.Add(sync); buttons.Children.Add(disconnect); panel.Children.Add(buttons);
        panel.Children.Add(new TextBlock { Text = "Privacy: Trackr requests Gmail read-only access. It cannot send, delete or modify messages. Your OAuth token is stored locally in your Windows user profile.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("#777887"), Margin = new Thickness(0, 18, 0, 0) });
        PageContent.Children.Add(Card(panel));
        var review = _store.Data.EmailEvents.Where(e => e.Status == "review").ToList();
        _reviewQueueGrid = MakeGrid(review);
        _reviewQueueGrid.SelectionMode = DataGridSelectionMode.Extended;
        _reviewQueueGrid.SelectionUnit = DataGridSelectionUnit.FullRow;
        var reviewCard = new StackPanel();
        reviewCard.Children.Add(Heading($"Review queue ({review.Count})"));
        reviewCard.Children.Add(new TextBlock { Text = "Select multiple emails using Ctrl or Shift, then approve or ignore them together.", Foreground = Brush("#777887"), Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
        reviewCard.Children.Add(_reviewQueueGrid);
        var reviewActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var approve = ActionButton("Approve selected", "#E7F6EE", "#168C5B"); approve.Click += (_, _) => ReviewSelected(true);
        var ignore = ActionButton("Ignore selected", "#F2F2F6", "#555563"); ignore.Click += (_, _) => ReviewSelected(false);
        reviewActions.Children.Add(approve); reviewActions.Children.Add(ignore);
        reviewCard.Children.Add(reviewActions);
        PageContent.Children.Add(Card(reviewCard));
        _recentActivityGrid = MakeGrid(_store.Data.EmailEvents.Take(25));
        _recentActivityGrid.SelectionMode = DataGridSelectionMode.Extended;
        _recentActivityGrid.SelectionUnit = DataGridSelectionUnit.FullRow;
        var activityCard = new StackPanel();
        activityCard.Children.Add(Heading("Recent email activity"));
        activityCard.Children.Add(new TextBlock { Text = "You can also select multiple emails here and approve or ignore pending review items. Emails already processed are shown for reference.", Foreground = Brush("#777887"), Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
        activityCard.Children.Add(_recentActivityGrid);
        var activityActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var approveActivity = ActionButton("Approve selected", "#E7F6EE", "#168C5B"); approveActivity.Click += (_, _) => ReviewSelected(true, _recentActivityGrid);
        var ignoreActivity = ActionButton("Ignore selected", "#F2F2F6", "#555563"); ignoreActivity.Click += (_, _) => ReviewSelected(false, _recentActivityGrid);
        activityActions.Children.Add(approveActivity); activityActions.Children.Add(ignoreActivity);
        activityCard.Children.Add(activityActions);
        PageContent.Children.Add(Card(activityCard));
    }
    private async Task ConnectGmail()
    {
        var picker = new OpenFileDialog { Title = "Select Google OAuth desktop credentials", Filter = "JSON credentials (credentials.json)|*.json|All files (*.*)|*.*", FileName = "credentials.json" };
        if (picker.ShowDialog() != true) return;
        try { var email = await _gmail.ConnectAsync(picker.FileName); UpdateProfileDisplay(); _gmailSyncTimer.Start(); MessageBox.Show($"Connected to {email}. Trackr will check for recruitment emails every 15 minutes while it is running.", "Gmail connected"); ShowPage("Email Sync"); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Gmail connection failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
    private async Task<int> SyncGmailCoreAsync()
    {
        var knownIds = _store.Data.EmailEvents.Select(e => e.GmailMessageId).Where(id => !string.IsNullOrWhiteSpace(id)).ToHashSet();
        var count = await _gmail.SyncAsync();
        var newEvents = _store.Data.EmailEvents
            .Where(e => !knownIds.Contains(e.GmailMessageId) && (e.Status == "applied" || e.Status == "review"))
            .ToList();
        foreach (var ev in newEvents.Take(4))
        {
            var app = _store.Data.Applications.FirstOrDefault(a => a.Id == ev.ApplicationId);
            var company = app?.Company ?? ev.Company;
            var stage = !string.IsNullOrWhiteSpace(ev.SuggestedStage) ? ev.SuggestedStage : "New recruitment email";
            _notifier?.Show($"{company} · {stage}", app is not null ? app.Role : ev.Subject);
        }
        return count;
    }

    private async Task SyncGmail()
    {
        if (_isSyncing) return;
        _isSyncing = true;
        try
        {
            var count = await SyncGmailCoreAsync();
            MessageBox.Show($"Sync complete. {count} new emails processed.", "Trackr Gmail");
            ShowPage("Email Sync");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Gmail sync failed", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { _isSyncing = false; }
    }

    private async Task SyncGmailInBackground()
    {
        if (_isSyncing || !_gmail.IsConnected) return;
        _isSyncing = true;
        try { await SyncGmailCoreAsync(); }
        catch { /* Background checks stay quiet; manual sync shows errors to the user. */ }
        finally { _isSyncing = false; }
    }

    private void CheckInterviewReminders()
    {
        var now = DateTime.Now;
        foreach (var interview in _store.Data.Interviews)
        {
            if (!DateTime.TryParse(interview.Date, out var date)) continue;
            var time = TimeSpan.Zero;
            if (!string.IsNullOrWhiteSpace(interview.Time)) TimeSpan.TryParse(interview.Time, out time);
            var interviewAt = date.Date.Add(time);
            var remaining = interviewAt - now;
            if (remaining < TimeSpan.Zero || remaining > TimeSpan.FromHours(24)) continue;
            var reminderKey = interviewAt.ToString("yyyy-MM-dd HH:mm");
            if (interview.LastReminderKey == reminderKey) continue;
            var when = remaining.TotalHours < 1 ? $"in {Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))} minutes" : "within 24 hours";
            _notifier?.Show($"Upcoming interview · {interview.Company}", $"{interview.Role} is {when} ({interviewAt:g}).");
            interview.LastReminderKey = reminderKey;
            _store.Save();
        }
    }
    private async Task DisconnectGmail()
    {
        if (MessageBox.Show("Disconnect Gmail and remove the locally stored OAuth token?", "Disconnect Gmail", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await _gmail.DisconnectAsync(); _gmailSyncTimer.Stop(); UpdateProfileDisplay(); ShowPage("Email Sync");
    }
    private void ReviewSelected(bool approve, DataGrid? sourceGrid = null)
    {
        var grid = sourceGrid ?? _reviewQueueGrid;
        var selected = grid?.SelectedItems.Cast<object>().OfType<EmailEvent>().ToList() ?? new List<EmailEvent>();
        if (selected.Count == 0)
        {
            MessageBox.Show("Select one or more emails first. Use Ctrl or Shift to select multiple rows.", "Trackr");
            return;
        }

        // Only pending review items can be approved or ignored. Other recent activity is read-only history.
        var pending = selected.Where(e => e.Status == "review").ToList();
        if (pending.Count == 0)
        {
            MessageBox.Show("None of the selected emails are waiting for review. Only pending review items can be approved or ignored.", "Trackr");
            return;
        }

        var processed = 0;
        foreach (var ev in pending)
        {
            if (approve)
            {
                var app = _store.Data.Applications.FirstOrDefault(a => a.Id == ev.ApplicationId);
                if (app is null || string.IsNullOrWhiteSpace(ev.SuggestedStage)) continue;
                app.Stage = ev.SuggestedStage;
                app.UpdatedAt = DateTime.Now.ToString("s");
                app.Source = "Email Sync";
                ev.Status = "applied";
                processed++;
            }
            else
            {
                ev.Status = "ignored";
                processed++;
            }
        }

        _store.Save();
        ShowPage("Email Sync");
        MessageBox.Show(approve
            ? $"Approved {processed} of {pending.Count} selected pending email(s). Items without a linked application or suggested stage remain in the review queue."
            : $"Ignored {processed} selected pending email(s).", "Trackr email activity");
    }
    private void BuildAnalytics()
    {
        var total = _store.Data.Applications.Count;
        var rows = new StackPanel(); rows.Children.Add(Heading("Application analytics"));
        rows.Children.Add(new TextBlock { Text = $"Total applications: {total}\nResponse rate: {ResponseRate()}%\nInterviews: {_store.Data.Applications.Count(a => a.Stage is "Interview" or "Final Stage")}\nOffers: {_store.Data.Applications.Count(a => a.Stage == "Offer")}\nRejections: {_store.Data.Applications.Count(a => a.Stage == "Rejected")}", FontSize = 16, LineHeight = 30, Foreground = Brush("#555563") });
        foreach (var stage in _stages)
        {
            var count = _store.Data.Applications.Count(a => a.Stage == stage);
            var line = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
            line.Children.Add(new TextBlock { Text = $"{stage}  ·  {count}", FontWeight = FontWeights.SemiBold });
            line.Children.Add(new ProgressBar { Height = 9, Maximum = Math.Max(1, total), Value = count, Foreground = Brush("#6C55E8"), Background = Brush("#EEEAFE") });
            rows.Children.Add(line);
        }
        PageContent.Children.Add(Card(rows));
    }
    private void BuildSettings()
    {
        var stack = new StackPanel(); stack.Children.Add(Heading("Workspace settings"));
        stack.Children.Add(new TextBlock { Text = $"Profile: {_store.Data.Profile.Name}\nApplication goal: {_store.Data.Profile.Goal}\nLocal data file: {_store.DataPath}\nGmail: {(_store.Data.Gmail.Connected ? _store.Data.Gmail.Email : "Not connected")}", TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 26, Foreground = Brush("#555563") });
        var open = ActionButton("Open data folder", "#EEEAFE", "#6C55E8"); open.Margin = new Thickness(0, 16, 0, 0); open.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = _store.DataDirectory, UseShellExecute = true });
        stack.Children.Add(open); PageContent.Children.Add(Card(stack));
    }
    private void BuildInterviews()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Upcoming interviews"));
        var grid = new DataGrid
        {
            ItemsSource = _store.Data.Interviews.ToList(), MaxHeight = 520, MinHeight = 150,
            IsReadOnly = true, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow, CanUserAddRows = false,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AddTextColumn(grid, "Company", "Company", 1.2);
        AddTextColumn(grid, "Role", "Role", 1.8);
        AddTextColumn(grid, "Date", "Date", 1);
        AddTextColumn(grid, "Time", "Time", .8);
        AddTextColumn(grid, "Format", "Format", 1);
        AddTextColumn(grid, "Notes", "Notes", 1.5);
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock { Text = "Select an interview to edit or delete it. You can also add a new interview using the button above.", Foreground = Brush("#777483"), FontSize = 12, Margin = new Thickness(2, 8, 0, 0) });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        var edit = ActionButton("Edit selected interview", "#EEEAFE", "#6C55E8");
        edit.Click += (_, _) => { if (grid.SelectedItem is InterviewItem item) OpenInterviewEditor(item); else MessageBox.Show("Select an interview first.", "Trackr"); };
        var delete = ActionButton("Delete selected interview", "#FCEDEF", "#B42332");
        delete.Click += (_, _) => DeleteSelectedInterview(grid);
        actions.Children.Add(edit); actions.Children.Add(delete); panel.Children.Add(actions);
        PageContent.Children.Add(Card(panel));
    }

    private void BuildContacts()
    {
        var panel = new StackPanel(); panel.Children.Add(Heading("Your contacts"));
        var grid = new DataGrid { ItemsSource = _store.Data.Contacts.ToList(), MaxHeight = 520, MinHeight = 150, IsReadOnly = true, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow, CanUserAddRows = false };
        AddTextColumn(grid, "Name", "Name", 1.2); AddTextColumn(grid, "Company", "Company", 1.2); AddTextColumn(grid, "Title", "Title", 1.2); AddTextColumn(grid, "Email", "Email", 1.5); AddTextColumn(grid, "Notes", "Notes", 1.5);
        panel.Children.Add(grid);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        var edit = ActionButton("Edit selected contact", "#EEEAFE", "#6C55E8"); edit.Click += (_, _) => { if (grid.SelectedItem is ContactItem item) OpenContactEditor(item); else MessageBox.Show("Select a contact first.", "Trackr"); };
        var delete = ActionButton("Delete selected contact", "#FCEDEF", "#B42332"); delete.Click += (_, _) => DeleteContact(grid);
        actions.Children.Add(edit); actions.Children.Add(delete); panel.Children.Add(actions); PageContent.Children.Add(Card(panel));
    }

    private void BuildDocuments()
    {
        var panel = new StackPanel(); panel.Children.Add(Heading("Your documents"));
        panel.Children.Add(new TextBlock { Text = "Upload and keep your CVs, cover letters, certificates and other application files in one place.", Foreground = Brush("#777887"), Margin = new Thickness(0, -6, 0, 14), TextWrapping = TextWrapping.Wrap });
        var grid = new DataGrid { ItemsSource = _store.Data.Documents.ToList(), MaxHeight = 520, MinHeight = 150, IsReadOnly = true, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow, CanUserAddRows = false };
        AddTextColumn(grid, "Document", "Name", 1.5); AddTextColumn(grid, "Type", "Type", .8); AddTextColumn(grid, "Version", "Version", .7); AddTextColumn(grid, "Updated", "Updated", .8);
        grid.Columns.Add(new DataGridTextColumn { Header = "File", Binding = new System.Windows.Data.Binding("FileName"), Width = new DataGridLength(1.2, DataGridLengthUnitType.Star) });
        // FileName is exposed as a display-only convenience property on the model.
        panel.Children.Add(grid);
        var actions = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        var upload = ActionButton("＋  Upload document", "#6C55E8", "White"); upload.Click += (_, _) => UploadDocument();
        var open = ActionButton("Open selected file", "#EEEAFE", "#6C55E8"); open.Click += (_, _) => OpenSelectedDocument(grid);
        var edit = ActionButton("Edit details", "#EEEAFE", "#6C55E8"); edit.Click += (_, _) => { if (grid.SelectedItem is DocumentItem item) OpenDocumentEditor(item); else MessageBox.Show("Select a document first.", "Trackr"); };
        var delete = ActionButton("Delete", "#FCEDEF", "#B42332"); delete.Click += (_, _) => DeleteDocument(grid);
        foreach (var button in new[] { upload, open, edit, delete }) { button.Margin = new Thickness(0, 0, 8, 8); actions.Children.Add(button); }
        panel.Children.Add(actions);
        PageContent.Children.Add(Card(panel));
    }

    private void UploadDocument()
    {
        var picker = new OpenFileDialog
        {
            Title = "Choose a document to add to Trackr",
            Filter = "Documents|*.pdf;*.doc;*.docx;*.txt;*.rtf;*.odt;*.xls;*.xlsx;*.ppt;*.pptx|All files|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var folder = Path.Combine(_store.DataDirectory, "Documents");
            Directory.CreateDirectory(folder);
            var extension = Path.GetExtension(picker.FileName);
            var safeName = Path.GetFileNameWithoutExtension(picker.FileName);
            var destinationName = $"{safeName}_{Guid.NewGuid():N}{extension}";
            var destination = Path.Combine(folder, destinationName);
            File.Copy(picker.FileName, destination, false);
            var info = new FileInfo(destination);
            var item = new DocumentItem
            {
                Name = Path.GetFileName(picker.FileName),
                Type = extension.TrimStart('.').ToUpperInvariant(),
                Version = "Original",
                Updated = DateTime.Now.ToString("yyyy-MM-dd"),
                FilePath = Path.Combine("Documents", destinationName),
                FileSize = info.Length
            };
            _store.Data.Documents.Add(item);
            _store.Save();
            ShowPage("Documents");
        }
        catch (Exception ex) { MessageBox.Show("Trackr couldn't upload that file.\n\n" + ex.Message, "Upload failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OpenSelectedDocument(DataGrid grid)
    {
        if (grid.SelectedItem is not DocumentItem item) { MessageBox.Show("Select a document first.", "Trackr"); return; }
        if (string.IsNullOrWhiteSpace(item.FilePath)) { MessageBox.Show("This is an older document entry with no uploaded file attached. Use Upload document to add the file.", "Trackr"); return; }
        var path = Path.GetFullPath(Path.Combine(_store.DataDirectory, item.FilePath));
        if (!path.StartsWith(Path.GetFullPath(_store.DataDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        { MessageBox.Show("The uploaded file could not be found in Trackr's local Documents folder.", "Trackr"); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("Couldn't open the document.\n\n" + ex.Message, "Trackr"); }
    }

    private static void AddTextColumn(DataGrid grid, string header, string binding, double width)
        => grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new System.Windows.Data.Binding(binding), Width = new DataGridLength(width, DataGridLengthUnitType.Star) });

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        switch (_page)
        {
            case "Interviews": OpenInterviewEditor(null); break;
            case "Contacts": OpenContactEditor(null); break;
            case "Documents": UploadDocument(); break;
            default: OpenApplicationEditor(null); break;
        }
    }

    private void OpenInterviewEditor(InterviewItem? existing)
    {
        var fields = ShowEntityEditor(existing is null ? "Add interview" : "Edit interview", new[] { "Company", "Role", "Date", "Time", "Format", "Notes" },
            new[] { existing?.Company, existing?.Role, existing?.Date, existing?.Time, existing?.Format, existing?.Notes }, new[] { "Company", "Role", "Date" });
        if (fields is null) return;
        var item = existing ?? new InterviewItem();
        item.Company=fields[0]; item.Role=fields[1]; item.Date=fields[2]; item.Time=fields[3]; item.Format=fields[4]; item.Notes=fields[5];
        if (existing is null) _store.Data.Interviews.Add(item); _store.Save(); ShowPage("Interviews");
    }

    private void OpenContactEditor(ContactItem? existing)
    {
        var fields = ShowEntityEditor(existing is null ? "Add contact" : "Edit contact", new[] { "Name", "Company", "Title", "Email", "Notes" },
            new[] { existing?.Name, existing?.Company, existing?.Title, existing?.Email, existing?.Notes }, new[] { "Name" });
        if (fields is null) return;
        var item = existing ?? new ContactItem(); item.Name=fields[0]; item.Company=fields[1]; item.Title=fields[2]; item.Email=fields[3]; item.Notes=fields[4];
        if (existing is null) _store.Data.Contacts.Add(item); _store.Save(); ShowPage("Contacts");
    }

    private void OpenDocumentEditor(DocumentItem? existing)
    {
        var fields = ShowEntityEditor(existing is null ? "Add document" : "Edit document", new[] { "Name", "Type", "Version", "Updated" },
            new[] { existing?.Name, existing?.Type, existing?.Version, existing?.Updated }, new[] { "Name" });
        if (fields is null) return;
        var item = existing ?? new DocumentItem(); item.Name=fields[0]; item.Type=fields[1]; item.Version=fields[2]; item.Updated=fields[3];
        if (existing is null) _store.Data.Documents.Add(item); _store.Save(); ShowPage("Documents");
    }

    private string[]? ShowEntityEditor(string title, string[] labels, string?[] values, string[] required)
    {
        var dialog = new Window { Title=title, Owner=this, Width=500, Height=620, MinWidth=420, MinHeight=400, WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=Brush("#F7F7FB"), ResizeMode=ResizeMode.CanResize };
        var panel = new StackPanel { Margin=new Thickness(24) }; panel.Children.Add(Heading(title, 22));
        var boxes = new List<TextBox>();
        foreach (var label in labels)
        {
            panel.Children.Add(new TextBlock { Text=label, Foreground=Brush("#555563"), Margin=new Thickness(0, 8, 0, 3) });
            var box = new TextBox { Text=values[boxes.Count] ?? "", Padding=new Thickness(8), MinHeight=34, AcceptsReturn=label=="Notes", TextWrapping=TextWrapping.Wrap, Height=label=="Notes" ? 90 : 34 };
            boxes.Add(box); panel.Children.Add(box);
        }
        var buttons = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0, 18, 0, 0) };
        var cancel=ActionButton("Cancel", "#EEEAF2", "#555563"); cancel.Click += (_,_) => { dialog.DialogResult=false; dialog.Close(); };
        var save=ActionButton("Save", "#6C55E8", "White"); save.MinWidth=100;
        save.Click += (_,_) => { foreach (var key in required) { var idx=Array.IndexOf(labels,key); if (string.IsNullOrWhiteSpace(boxes[idx].Text)) { MessageBox.Show($"{key} is required.", "Trackr"); return; } } dialog.DialogResult=true; dialog.Close(); };
        buttons.Children.Add(cancel); buttons.Children.Add(save); panel.Children.Add(buttons); dialog.Content=new ScrollViewer { Content=panel, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        return dialog.ShowDialog()==true ? boxes.Select(b=>b.Text.Trim()).ToArray() : null;
    }

    private void DeleteContact(DataGrid grid)
    {
        if (grid.SelectedItem is not ContactItem item) { MessageBox.Show("Select a contact first.", "Trackr"); return; }
        if (MessageBox.Show($"Delete contact {item.Name}?", "Confirm delete", MessageBoxButton.YesNo, MessageBoxImage.Warning)!=MessageBoxResult.Yes) return;
        _store.Data.Contacts.RemoveAll(x=>x.Id==item.Id); _store.Save(); ShowPage("Contacts");
    }
    private void DeleteDocument(DataGrid grid)
    {
        if (grid.SelectedItem is not DocumentItem item) { MessageBox.Show("Select a document first.", "Trackr"); return; }
        if (MessageBox.Show($"Delete document {item.Name}?", "Confirm delete", MessageBoxButton.YesNo, MessageBoxImage.Warning)!=MessageBoxResult.Yes) return;
        if (!string.IsNullOrWhiteSpace(item.FilePath))
        {
            var storedPath = Path.GetFullPath(Path.Combine(_store.DataDirectory, item.FilePath));
            var documentsRoot = Path.GetFullPath(Path.Combine(_store.DataDirectory, "Documents")) + Path.DirectorySeparatorChar;
            if (storedPath.StartsWith(documentsRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(storedPath))
            {
                try { File.Delete(storedPath); }
                catch (Exception ex) { MessageBox.Show("The document record will be removed, but its stored file could not be deleted: " + ex.Message, "Trackr"); }
            }
        }
        _store.Data.Documents.RemoveAll(x=>x.Id==item.Id); _store.Save(); ShowPage("Documents");
    }

    private void BuildGrid<T>(IEnumerable<T> rows, string title) => PageContent.Children.Add(Card(new StackPanel { Children = { Heading(title), MakeGrid(rows) } }));

    private void AddApplication_Click(object sender, RoutedEventArgs e) => OpenApplicationEditor(null);

    private void OpenApplicationEditor(ApplicationItem? existing)
    {
        bool isEditing = existing is not null;
        string? originalStage = existing?.Stage;
        var dialog = new Window
        {
            Title = isEditing ? "Edit application" : "Add application",
            Width = 500, Height = 650, MinWidth = 440, MinHeight = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this, Background = Brush("#F7F7FB"), ResizeMode = ResizeMode.CanResize
        };
        var fields = new Dictionary<string, TextBox>();
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(Heading(isEditing ? "Edit application" : "Add application", 22));
        var values = new Dictionary<string, string>
        {
            ["Company"] = existing?.Company ?? "", ["Role"] = existing?.Role ?? "",
            ["Location"] = existing?.Location ?? "", ["Salary"] = existing?.Salary ?? "",
            ["Date applied"] = existing?.DateApplied ?? "", ["Deadline"] = existing?.Deadline ?? "",
            ["Job link"] = existing?.Link ?? "", ["Notes"] = existing?.Notes ?? ""
        };
        foreach (var name in new[] { "Company", "Role", "Location", "Salary", "Date applied", "Deadline", "Job link", "Notes" })
        {
            panel.Children.Add(new TextBlock { Text = name, Foreground = Brush("#555563"), Margin = new Thickness(0, 8, 0, 3) });
            var box = new TextBox { Padding = new Thickness(8), Height = name == "Notes" ? 90 : 34, AcceptsReturn = name == "Notes", TextWrapping = TextWrapping.Wrap, Text = values[name] };
            fields[name] = box;
            panel.Children.Add(box);
        }
        var stage = new ComboBox { ItemsSource = _stages, SelectedItem = existing?.Stage ?? "Saved", Padding = new Thickness(6), Margin = new Thickness(0, 8, 0, 12) };
        panel.Children.Add(new TextBlock { Text = "Stage", Foreground = Brush("#555563") });
        panel.Children.Add(stage);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var cancel = ActionButton("Cancel", "#EEEAF2", "#555563");
        cancel.Click += (_, _) => { dialog.DialogResult = false; dialog.Close(); };
        var save = ActionButton(isEditing ? "Save changes" : "Save application", "#6C55E8", "White");
        save.MinWidth = 130;
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(fields["Company"].Text) || string.IsNullOrWhiteSpace(fields["Role"].Text))
            {
                MessageBox.Show("Company and role are required.", "Trackr", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var target = existing ?? new ApplicationItem();
            target.Company = fields["Company"].Text.Trim();
            target.Role = fields["Role"].Text.Trim();
            target.Location = fields["Location"].Text.Trim();
            target.Salary = fields["Salary"].Text.Trim();
            target.DateApplied = fields["Date applied"].Text.Trim();
            target.Deadline = fields["Deadline"].Text.Trim();
            target.Link = fields["Job link"].Text.Trim();
            target.Notes = fields["Notes"].Text.Trim();
            target.Stage = stage.SelectedItem?.ToString() ?? "Saved";
            target.UpdatedAt = DateTime.Now.ToString("s");
            if (!isEditing) _store.Data.Applications.Add(target);
            _store.Save();
            dialog.DialogResult = true;
            dialog.Close();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        panel.Children.Add(buttons);
        dialog.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (dialog.ShowDialog() == true)
        {
            if (isEditing && _page == "Applications")
            {
                var selectedStage = stage.SelectedItem?.ToString();
                RenderApplications(_currentApplicationFilter is not null && originalStage == selectedStage
                    ? _currentApplicationFilter
                    : (originalStage != selectedStage ? selectedStage : null));
            }
            else
                ShowPage(_page);
        }
    }

}
