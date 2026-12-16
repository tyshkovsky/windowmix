using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using static WindowMix.GrooveParts;

namespace WindowMix;

public partial class MainWindow
{
    private readonly ControlTemplate Rail = (ControlTemplate)new ResourceDictionary
        { Source = new Uri("/WindowMix;component/Groove/Faders.xaml",UriKind.Relative) }["Rail"];
    private bool grooveActive;
    private string groovePath = "";
    private GrooveParts? groove;
    private bool samplerWasHidden;
    private readonly DispatcherTimer meterClock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(65) };
    private readonly GrooveMeter leftMeter = new("L"), rightMeter = new("R");

    private void InitializeGroove(string folder)
    {
        groovePath = Path.Combine(folder,"groove-layout.txt");
        meterClock.Tick += ReadGrooveMeters;
        Closed += (_,_) => meterClock.Stop();
    }

    private bool meterPending;
    private async void ReadGrooveMeters(object? sender,EventArgs args)
    {
        if (closed || !grooveActive || meterPending) return;
        meterPending=true;
        try
        {
            var generations=(a.NavigationGeneration,b.NavigationGeneration);
            var pair=await Task.WhenAll(a.ReadEqLevels(),b.ReadEqLevels()).WaitAsync(TimeSpan.FromMilliseconds(400));
            if (closed || !grooveActive || generations!=(a.NavigationGeneration,b.NavigationGeneration)) return;
            var sessions=mixer.RequestLevels(pair[0]==null && currentA>0,pair[1]==null && currentB>0);
            var first=pair[0] ?? sessions.A;
            var second=pair[1] ?? sessions.B;
            // Independent sources add in power. Session peaks are a fallback, not PCM.
            if ((currentA<=0 || first==null) && (currentB<=0 || second==null))
            {
                leftMeter.Update(currentA==0 && currentB==0 ? 0 : null);
                rightMeter.Update(currentA==0 && currentB==0 ? 0 : null);
                return;
            }
            double Level(double x,double y) => Math.Sqrt(Math.Pow(x*currentA,2)+Math.Pow(y*currentB,2));
            leftMeter.Update(Level(first?.L??0,second?.L??0));
            rightMeter.Update(Level(first?.R??0,second?.R??0));
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or System.Text.Json.JsonException or System.Runtime.InteropServices.COMException or OperationCanceledException)
        {
            leftMeter.Update(null); rightMeter.Update(null);
        }
        finally { meterPending=false; }
    }

    private void RestoreGroove()
    {
        GrooveButton.IsEnabled = GrooveMenu.IsEnabled = true;
        try
        {
            if (File.Exists(groovePath) && File.ReadAllText(groovePath) == "In the Groove") SetGroove(true,false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Status.Text = "Could not read the selected layout."; }
    }

    private void ToggleGroove(object sender,RoutedEventArgs e) => SetGroove(!grooveActive);

    private void SetGroove(bool active,bool save = true)
    {
        if (active == grooveActive || (active && board.Editing)) return;
        grooveActive = GrooveMenu.IsChecked = active;
        GrooveButton.Content = active ? "Mixer tiles" : "In the Groove";
        if (active) Status.Text = "In the Groove   ·   Open a local file or expand a browser. Tap the BPM display to set the loop tempo.";
        LayoutScroll.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        GrooveHost.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        MixerAppearance.Apply(active ? MixerTheme.StudioRack : Appearance);
        if (active)
        {
            var session = groove = new GrooveParts();
            session.Set(Shell,Panel.BackgroundProperty,Ink("#151516"));
            session.Set(Shell,MarginProperty,new Thickness(6));
            session.Set(BrandTitle,TextBlock.TextProperty,"WindowMix");
            session.Set(BrandTitle,MarginProperty,new Thickness(3,0,9,0));
            session.Set(BrandTitle,TextBlock.FontSizeProperty,20d);
            foreach (var button in new[]{ GrooveButton,LibraryToolbarButton,SamplerToolbarButton })
                session.Set(button,Control.PaddingProperty,new Thickness(8,7,8,7));
            session.Set(BrandTitle,VerticalAlignmentProperty,VerticalAlignment.Center);
            session.Set(BrandStack,StackPanel.OrientationProperty,Orientation.Horizontal);
            session.Set(AppMenu,VerticalAlignmentProperty,VerticalAlignment.Center);
            session.Set(BeatmatchToolbarButton,VisibilityProperty,Visibility.Collapsed);
            session.Set(SamplerToolbarButton,AutomationProperties.NameProperty,"Sampler");
            session.Set(LibraryToolbarButton,AutomationProperties.NameProperty,"Library");
            session.Set(SamplerToolbarButton,ContentControl.ContentProperty,Icon("\uE80A","Sampler"));
            session.Set(LibraryToolbarButton,ContentControl.ContentProperty,Icon("\uE8F1","Library"));
            session.Set(Status,TextBlock.TextWrappingProperty,TextWrapping.NoWrap);
            session.Set(Status,TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);
            foreach (var item in new FrameworkElement[] { HistoryToolbarButton,AccountsButton,
                (FrameworkElement)AppearancePicker.Parent,EditLayoutButton })
                session.Set(item,VisibilityProperty,Visibility.Collapsed);
            session.Set(GrooveMaster,VisibilityProperty,Visibility.Visible);
            var master = session.Slot(Master);
            master.Width = 78; master.Height = 36;
            session.Set(Master,FontSizeProperty,16d);
            GrooveMaster.Children.Add(master);
            session.Finally(() => GrooveMaster.Children.Remove(master));
            var rack = GridOf("37* 26* 37*");
            GrooveHost.Children.Add(rack);
            Put(rack,GrooveDeck(session,tempoA,"A","#66B7FF"));
            Put(rack,GrooveMixer(session),1);
            Put(rack,GrooveDeck(session,tempoB,"B","#FF7962"),2);
            samplerWasHidden = SamplerDock.Visibility != Visibility.Visible && samplerHost?.IsPoppedOut != true;
            if (samplerHost == null) OpenSampler(this,new RoutedEventArgs());
            else if (samplerWasHidden) samplerHost.Dock();
            samplerHost!.View.GrooveMode(true);
            leftMeter.Update(null); rightMeter.Update(null);
            meterClock.Start();
        }
        else
        {
            meterClock.Stop();
            samplerHost?.View.GrooveMode(false);
            if (samplerWasHidden && SamplerDock.Visibility == Visibility.Visible) samplerHost?.ToggleVisibility();
            groove?.Dispose();
            groove = null;
            GrooveHost.Children.Clear();
        }
        SizeSampler(Workspace.ActualHeight);
        if (!active && Status.Text.StartsWith("In the Groove",StringComparison.Ordinal)) Status.Text = "Mixer tiles";
        if (!save) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(groovePath)!);
            File.WriteAllText(groovePath + ".tmp",active ? "In the Groove" : "Mixer tiles");
            File.Move(groovePath + ".tmp",groovePath,true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Status.Text = "The selected layout could not be saved."; }
    }

    private Border GrooveMixer(GrooveParts parts)
    {
        var mix = GridOf("* *","23* 39* 25* 13*");
        foreach (var (deck,index,letter,accent,meter) in new[] {
            (a,0,"A","#66B7FF",leftMeter),(b,1,"B","#FF7962",rightMeter) })
        {
            AutomationProperties.SetName(meter,index==0 ? "Left mix meter" : "Right mix meter");
            var meterSlot = new Border { Child = meter, Margin = new Thickness(2),
                ToolTip = "Estimated stereo mix · 0 VU at −14 dBFS local RMS or −3 dBFS session peak · excludes unavailable sources" };
            parts.Finally(() => meterSlot.Child = null);
            Put(mix,meterSlot,index);
            var strip = deck.TempoStrip;
            var eq = GridOf("a * a","* * *");
            eq.Margin = new Thickness(4);
            var sliders = new[] {strip.EqHigh,strip.EqMid,strip.EqLow};
            for (int i=0;i<3;i++)
            {
                var control = sliders[i];
                var value = Text("",11,accent);
                value.Width = 22;
                value.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Value")
                    { Source = control, StringFormat = "{0:+0;-0;0}" });
                var name = Text(new[]{"High","Mid","Low"}[i],11);
                Put(eq,name,index==0 ? 0 : 2,i);
                Put(eq,parts.Slot(control),1,i);
                Put(eq,value,index==0 ? 2 : 0,i);
            }
            Put(mix,eq,index,1);
            var level = GridOf(index==0 ? "50 *" : "* 50","*");
            level.Margin = new Thickness(1,0,1,0);
            var buttons = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            parts.Set(deck.Muted,FontSizeProperty,11d);
            var mute = parts.Slot(deck.Muted);
            buttons.Children.Add(mute);
            var reset = Key("Reset deck "+letter+" EQ","\uE777",(_,_) => strip.EqReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            reset.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled") { Source = strip.EqLow });
            buttons.Children.Add(reset);
            Put(level,buttons,index==0 ? 0 : 1);
            var slider = deck.Trim;
            var style = new Style(typeof(Slider));
            style.Setters.Add(new Setter(Control.TemplateProperty,Rail));
            style.Setters.Add(new Setter(Control.BackgroundProperty,Ink(accent)));
            parts.Set(slider,StyleProperty,style);
            parts.Set(slider,Slider.OrientationProperty,Orientation.Vertical);
            Put(level,parts.Slot(slider),index==0 ? 1 : 0);
            var readout = Text("",11,accent);
            readout.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Value") { Source=slider,StringFormat=letter+"  {0:0%}" });
            buttons.Children.Insert(0,readout);
            Put(mix,level,index,2);
        }
        var fadeRow = GridOf("a * a");
        Put(fadeRow,Text("A",15,"#66B7FF"));
        parts.Set(Crossfader,Control.TemplateProperty,Rail);
        parts.Set(Crossfader,AutomationProperties.NameProperty,"Crossfader");
        parts.Set(Crossfader,ToolTipProperty,"Crossfader");
        Put(fadeRow,parts.Slot(Crossfader),1);
        Put(fadeRow,Text("B",15,"#FF7962"),2);
        Put(mix,fadeRow,0,3,2);
        return Rack(mix);
    }
}
