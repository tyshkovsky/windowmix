using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace WindowMix;

public sealed class AccountsWindow : Window
{
    private const int YouTubeIndex = 0, DeezerIndex = 1, OtherIndex = 2;
    private readonly CoreWebView2Environment environment;
    private readonly CoreWebView2 source, destination;
    private readonly AccountSession sessions;
    private readonly Action<string> openBothDecks;
    private readonly Action showSignedInTabs;
    private readonly WebView2CompositionControl browser = new();
    private readonly ComboBox service = new() { MinWidth = 210, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox customUrl = new() { MinWidth = 200, ToolTip = "Example: https://example.com" };
    private readonly TextBox address = new() { IsReadOnly = true };
    private readonly Grid embeddedSignIn = new();
    private readonly StackPanel browserInstructions = new();
    private readonly StackPanel sharing = new();
    private readonly TextBlock browserMessage = new()
    {
        TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, Margin = new Thickness(18),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock scope = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, Margin = new Thickness(0, 7, 0, 7) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button apply = new() { Content = "Use this session in both decks", IsEnabled = false };
    private readonly Button forget = new() { Content = "Disable sharing for this platform", IsEnabled = false };
    private readonly Button go = new() { Content = "Open platform", IsEnabled = false };
    private readonly List<Window> popups = new();
    private AccountService? openedService;
    private bool closed, applying, browserReady, pageReady;
    private ulong navigationId;

    public AccountsWindow(CoreWebView2Environment environment, CoreWebView2 source, CoreWebView2 destination,
        AccountSession sessions, Action<string> openBothDecks, Action showSignedInTabs)
    {
        this.environment = environment; this.source = source; this.destination = destination;
        this.sessions = sessions; this.openBothDecks = openBothDecks; this.showSignedInTabs = showSignedInTabs;
        Title = "WindowMix - music accounts"; Width = 1040; Height = 820; MinWidth = 720; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(16, 22, 32)); Foreground = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(14) }; Content = root;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(new TextBlock { Text = "Music accounts", FontSize = 23, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        var choices = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; top.Children.Add(choices);
        DockPanel.SetDock(service, Dock.Left); choices.Children.Add(service);
        DockPanel.SetDock(go, Dock.Right); choices.Children.Add(go);
        choices.Children.Add(customUrl);
        service.Items.Add("YouTube / YouTube Music (Chrome or Edge)");
        service.Items.Add("Deezer (inside WindowMix)");
        service.Items.Add("Other HTTPS platform");
        System.Windows.Automation.AutomationProperties.SetName(service, "Platform");
        System.Windows.Automation.AutomationProperties.SetName(customUrl, "Platform website");
        System.Windows.Automation.AutomationProperties.SetName(address, "Current sign-in website");
        top.Children.Add(scope);
        top.Children.Add(address);

        var bottom = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        sharing.Children.Add(new TextBlock { Text = "After signing in, use this session in both decks. This stops the current tracks and opens the platform in both decks using Deck A's session.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, Margin = new Thickness(0, 0, 0, 8) });
        var buttons = new WrapPanel(); buttons.Children.Add(apply); buttons.Children.Add(forget); sharing.Children.Add(buttons);
        bottom.Children.Add(sharing);
        bottom.Children.Add(status);

        embeddedSignIn.Children.Add(browser);
        embeddedSignIn.Children.Add(browserMessage);
        browserInstructions.Margin = new Thickness(20, 28, 20, 20);
        browserInstructions.Children.Add(new TextBlock
        {
            Text = "Sign in to YouTube in Chrome or Edge", FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        browserInstructions.Children.Add(new TextBlock
        {
            Text = "Google blocks sign-in in embedded apps. Sign in once in Chrome or Edge and use Tab Crossfader there. This does not sign in the desktop decks.",
            Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 14)
        });
        var setup = new Button { Content = "Set up Tab Crossfader", HorizontalAlignment = HorizontalAlignment.Left };
        setup.Click += (_, _) => this.showSignedInTabs();
        browserInstructions.Children.Add(setup);
        var body = new Grid();
        body.Children.Add(embeddedSignIn);
        body.Children.Add(browserInstructions);
        root.Children.Add(body);

        service.SelectionChanged += (_, _) => UpdatePlatform();
        customUrl.TextChanged += (_, _) => { if (service.SelectedIndex == OtherIndex) UpdatePlatform(false); };
        customUrl.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            OpenSelected();
        };
        service.SelectedIndex = DeezerIndex;
        go.Click += (_, _) => OpenSelected();
        apply.Click += async (_, _) => await Apply();
        forget.Click += (_, _) => Forget();
        Loaded += async (_, _) => await Initialize();
        Closing += (_, e) => { if (applying) { e.Cancel = true; status.Text = "Please wait for the session to finish applying."; } };
        Closed += (_, _) => { closed = true; foreach (var popup in popups.ToArray()) popup.Close(); browser.Dispose(); };
    }
    // Exposed internally so the local UI self-test can switch provider modes without loading a website.
    internal void SelectAccountPlatform(string platform) => service.SelectedIndex = platform switch
    {
        "youtube" => YouTubeIndex, "deezer" => DeezerIndex, "other" => OtherIndex,
        _ => throw new ArgumentOutOfRangeException(nameof(platform))
    };
    internal uint? AccountBrowserProcess => browserReady ? browser.CoreWebView2.BrowserProcessId : null;
    internal (bool Embedded, bool BrowserInstructions, bool Sharing) AccountView =>
        (embeddedSignIn.Visibility == Visibility.Visible, browserInstructions.Visibility == Visibility.Visible, sharing.Visibility == Visibility.Visible);

    private AccountService Selected() => service.SelectedIndex switch
    {
        DeezerIndex => AccountService.Deezer, OtherIndex => AccountService.Custom(customUrl.Text),
        _ => throw new InvalidOperationException("This platform opens in your browser.")
    };

    private void UpdatePlatform(bool navigate = true)
    {
        openedService = null;
        pageReady = false;
        status.Text = "";
        var inBrowser = service.SelectedIndex == YouTubeIndex;
        var visibility = inBrowser ? Visibility.Collapsed : Visibility.Visible;
        embeddedSignIn.Visibility = sharing.Visibility = address.Visibility = scope.Visibility = go.Visibility = visibility;
        browserInstructions.Visibility = inBrowser ? Visibility.Visible : Visibility.Collapsed;
        customUrl.Visibility = service.SelectedIndex == OtherIndex ? Visibility.Visible : Visibility.Collapsed;
        RefreshControls();
        if (inBrowser) return;

        address.Text = "";
        browser.Visibility = Visibility.Hidden;
        browserMessage.Visibility = Visibility.Visible;
        if (service.SelectedIndex == DeezerIndex)
        {
            scope.Text = "Sign in to Deezer below with your Deezer account.";
            browserMessage.Text = browserReady ? "Open Deezer to begin." : "Starting the sign-in browser...";
            if (browserReady && navigate) OpenSelected();
        }
        else
        {
            scope.Text = "Enter the HTTPS address of a platform that supports sign-in inside an app.";
            browserMessage.Text = "Enter a website above and choose Open site.";
        }
    }
    private async Task Initialize()
    {
        try
        {
            await browser.EnsureCoreWebView2Async(environment);
            if (closed) return;
            Configure(browser.CoreWebView2, this, address);
            browserReady = true;
            UpdatePlatform();
        }
        catch (Exception)
        {
            if (closed) return;
            browserMessage.Text = "Could not start the sign-in browser. Close Accounts and try again.";
            browserMessage.Visibility = Visibility.Visible;
        }
    }
    private void OpenSelected()
    {
        if (closed || applying || !browserReady || service.SelectedIndex == YouTubeIndex) return;
        try
        {
            var selected = Selected();
            var url = service.SelectedIndex == OtherIndex ? customUrl.Text.Trim() : selected.Url;
            if (DeckAddress.IsGoogleSignIn(url))
                throw new ArgumentException("Google sign-in uses your regular browser. Select YouTube / YouTube Music for setup.");
            openedService = selected;
            pageReady = false;
            browser.Visibility = Visibility.Visible;
            browserMessage.Visibility = Visibility.Collapsed;
            address.Text = DisplaySite(url);
            scope.Text = "Sign in below. Session sharing covers " + selected.ScopeDescription + ".";
            status.Text = "Opening " + selected.Name + "...";
            RefreshControls();
            browser.CoreWebView2.Navigate(url);
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        catch (Exception)
        {
            status.Text = "Could not open this site. Check the address and choose Open site again.";
            pageReady = false;
            RefreshControls();
        }
    }
    private async Task Apply()
    {
        if (openedService == null || !pageReady || applying) return;
        applying = true; RefreshControls(); status.Text = "Applying this session to both decks...";
        try
        {
            // Share the profile of the platform actually opened, not an un-opened selection.
            var count = await sessions.ApplyAsync(source, destination, openedService);
            openBothDecks(openedService.Url);
            status.Text = count == 0 ? "No matching cookies were found. Both decks were opened, but you may still need to sign in."
                : "Session applied and both decks opened. Check that the platform shows your account in each deck.";
        }
        catch (Exception)
        {
            status.Text = "The session could not be fully applied or saved. It may have been partly copied. Close Accounts and try again; your passwords are not exported.";
        }
        finally { applying = false; if (!closed) RefreshControls(); }
    }
    private void Forget()
    {
        if (openedService == null) return;
        try
        {
            sessions.Forget(openedService);
            status.Text = "Startup sharing is disabled. To end an existing session, sign out on the platform.";
            RefreshControls();
        }
        catch (Exception) { status.Text = "Could not save this change. Sharing remains enabled; try again."; }
    }
    private void RefreshControls()
    {
        service.IsEnabled = customUrl.IsEnabled = !applying;
        go.Content = service.SelectedIndex == DeezerIndex ? "Open Deezer" : "Open site";
        go.IsEnabled = !applying && browserReady && service.SelectedIndex != YouTubeIndex;
        apply.IsEnabled = !applying && pageReady && openedService != null;
        forget.IsEnabled = !applying && openedService is { } current
            && sessions.EnabledServices.Any(item => item.Id == current.Id && item.Url == current.Url);
    }

    private static string DisplaySite(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var address) && address.Scheme == "https"
        ? address.GetLeftPart(UriPartial.Authority) : "";

    private void Configure(CoreWebView2 core, Window window, TextBox url)
    {
        core.Settings.AreDevToolsEnabled = false; core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.IsMuted = true;
        core.NavigationStarting += (_, e) =>
        {
            if (DeckAddress.IsGoogleSignIn(e.Uri))
            {
                e.Cancel = true;
                status.Text = "Google sign-in opens in Chrome or Edge. Use this platform's own sign-in method here if available.";
            }
            else if (!AllowedAddress(e.Uri)) { e.Cancel = true; status.Text = "Only secure web sign-in pages are allowed here."; }
            else if (window == this && openedService != null)
            {
                navigationId = e.NavigationId;
                pageReady = false;
                RefreshControls();
            }
        };
        core.SourceChanged += (_, _) => { if (!closed) url.Text = DisplaySite(core.Source); };
        if (window == this) core.NavigationCompleted += (_, e) =>
        {
            if (closed || openedService == null || e.NavigationId != navigationId) return;
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
            pageReady = e.IsSuccess;
            status.Text = pageReady ? "Sign in on the website, then choose Use this session in both decks."
                : "This page could not load (" + e.WebErrorStatus + "). Check your connection and try opening it again.";
            if (!pageReady)
            {
                browser.Visibility = Visibility.Hidden;
                browserMessage.Text = "Could not load the sign-in website.";
                browserMessage.Visibility = Visibility.Visible;
            }
            RefreshControls();
        };
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.NewWindowRequested += async (_, e) => await OpenPopup(e, window);
        core.WindowCloseRequested += (_, _) => { if (window != this) window.Close(); };
    }
    private static bool AllowedAddress(string value) => value == "about:blank" ||
        (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0);
    private async Task OpenPopup(CoreWebView2NewWindowRequestedEventArgs args, Window owner)
    {
        args.Handled = true;
        if (closed || applying || !AllowedAddress(args.Uri)) return;
        if (DeckAddress.IsGoogleSignIn(args.Uri))
        {
            status.Text = "Google sign-in opens in Chrome or Edge. Use this platform's own sign-in method here if available.";
            return;
        }
        using var deferral = args.GetDeferral();
        var view = new WebView2CompositionControl(); var location = new TextBox { IsReadOnly = true };
        var panel = new DockPanel(); DockPanel.SetDock(location, Dock.Top); panel.Children.Add(location); panel.Children.Add(view);
        var popup = new Window { Title = "WindowMix - platform sign-in", Owner = owner, Width = 760, Height = 760, MinWidth = 480, MinHeight = 400, Content = panel, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var popupClosed = false;
        popup.Closed += (_, _) => { popupClosed = true; popups.Remove(popup); view.Dispose(); };
        try
        {
            popups.Add(popup); popup.Show(); await view.EnsureCoreWebView2Async(environment);
            if (closed || popupClosed) return;
            Configure(view.CoreWebView2, popup, location);
            // Preserve the opener and same-profile OAuth flow instead of navigating a deck.
            args.NewWindow = view.CoreWebView2;
        }
        catch (Exception) { if (!popupClosed) popup.Close(); if (!closed) status.Text = "Could not open the platform's sign-in window. Try again or use the browser extension."; }
        finally { deferral.Complete(); }
    }
}
