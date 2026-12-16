using Microsoft.Win32;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static WindowMix.GrooveParts;

namespace WindowMix;

public partial class MainWindow
{
    private Border GrooveDeck(GrooveParts parts,TempoDeck tempo,string letter,string accent)
    {
        var deck = tempo.Browser;
        var strip = deck.TempoStrip;
        var transport = deck.LocalTransport;
        var record = tempo.Record;
        var panel = GridOf("*","38 45 * 38");
        var heading = GridOf("a * a a a");
        var badge = Text("Deck "+letter,15,accent);
        badge.Margin = new Thickness(4,0,9,0);
        Put(heading,badge);
        var track = Read(deck.Summary.Track,14);
        track.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("Text") { Source = track });
        var captions = new StackPanel { VerticalAlignment=VerticalAlignment.Center };
        captions.Children.Add(track);
        var artist = Read(deck.Summary.Artist,11,"#D8C6AE");
        artist.MinHeight = 0;
        var artistStyle = new Style(typeof(TextBlock));
        var empty = new Trigger { Property = TextBlock.TextProperty,Value="" };
        empty.Setters.Add(new Setter(VisibilityProperty,Visibility.Collapsed));
        artistStyle.Triggers.Add(empty);
        artist.Style = artistStyle;
        captions.Children.Add(artist);
        Put(heading,captions,1);
        var open = Key("Open audio file on deck "+letter,"\uE838",(_,_) =>
        {
            var dialog = new OpenFileDialog { Filter = "Audio|*.wav;*.wave;*.mp3;*.m4a;*.ogg;*.flac;*.aac;*.opus|All files|*.*" };
            if (dialog.ShowDialog(this)==true && !deck.TryOpenLocalAudio(dialog.FileName))
                Status.Text = deck.LocalAudioStatus;
        });
        open.Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M1,6 L1,3 L8,3 L11,6 L21,6 L21,9 M1,6 L1,19 L19,19 L23,9 L5,9 L1,19"), Stroke = Brushes.White, StrokeThickness = 1.6, Width = 22, Height = 20, Stretch = Stretch.Uniform };
        Put(heading,open,2);
        var check = Key("Sound Check · Deck "+letter,"\uE7F6",(_,_) => {
            deck.Folded = false;
            deck.Tone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        Put(heading,check,3);
        var fold = Key("Show browser "+letter,"\uE70D",(_,_) => deck.Folded = !deck.Folded);
        Put(heading,fold,4);
        Put(panel,heading);

        var wave = GridOf("*");
        var clock = Text("",11);
        clock.HorizontalAlignment = HorizontalAlignment.Right;
        clock.VerticalAlignment = VerticalAlignment.Bottom;
        clock.Background = Ink("#D0101010");
        clock.IsHitTestVisible = false;
        parts.Set(deck.Wave,HeightProperty,double.NaN);
        deck.Wave.GrooveInk = Ink(accent);
        parts.Finally(() => deck.Wave.GrooveInk = null);
        var unavailable = Text("Drop WAV, MP3, FLAC or MP4 audio here",12,"#BEB8AF");
        unavailable.HorizontalAlignment = HorizontalAlignment.Center;
        Put(wave,unavailable);
        Put(wave,parts.Slot(deck.Wave));
        Put(wave,clock);
        Put(panel,new Border { Background = Ink("#111112"),Child=wave,CornerRadius=new CornerRadius(4),Margin=new Thickness(2) },0,1);

        var center = GridOf(letter=="A" ? "60 *" : "* 60");
        var speed = GridOf("*","28 16 * 30");
        var bpm = Read(strip.BpmReadout,11,accent);
        bpm.HorizontalAlignment = HorizontalAlignment.Center;
        var tap = Key("Tap BPM · Deck "+letter,"\uE823",(_,_) => { Tap(tempo); Status.Text = tempo.Info.Text; });
        tap.Content = bpm;
        tap.MinHeight = 28;
        tap.Margin = new Thickness(0);
        Put(speed,tap);
        var rate = Read(strip.RateReadout,11);
        rate.HorizontalAlignment = HorizontalAlignment.Center;
        Put(speed,rate,0,1);
        parts.Set(strip.Fader,Control.TemplateProperty,Rail);
        Put(speed,parts.Slot(strip.Fader),0,2);
        Put(speed,parts.Slot(strip.Reset),0,3);
        Put(center,speed,letter=="A" ? 0 : 1);
        var body = GridOf("*");
        var platter = parts.Slot(record);
        record.GrooveFace(Ink(accent));
        parts.Finally(() => record.GrooveFace(null));
        Put(body,platter);

        bool previous = deck.Folded;
        parts.Finally(() => deck.Folded = previous);
        foreach (var child in new FrameworkElement[]{strip,deck.ToggleBrowser,deck.Footer})
            parts.Set(child,VisibilityProperty,Visibility.Collapsed);
        var browser = GridOf("*","34 *");
        var address = GridOf("34 * 34");
        Put(address,Key("Back · "+letter,"\uE72B",(_,_) => deck.Back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
        Put(address,parts.Slot(deck.Address),1);
        Put(address,Key("Search deck "+letter,"\uE721",(_,_) => deck.Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))),2);
        Put(browser,address);
        Put(browser,parts.Slot(deck),0,1);
        Put(body,browser);
        Put(center,body,letter=="A" ? 1 : 0);
        Put(panel,center,0,2);

        var buttons = GridOf("* * * 48 34");
        var play = Key("Play local track "+letter,"\uE768",(_,_) => transport.SetPlaying(!transport.Position.Playing),"Play");
        play.Background = Ink(letter=="A" ? "#204D74" : "#82382F");
        var cue = Key("Pause and cue to start · "+letter,"\uE892",(_,_) => { transport.SetPlaying(false); transport.Seek(0); },"Cue");
        var loop = Key("Loop bars · "+letter,"\uE8EE",async (_,_) => {
            await SendLoopCommand(tempo,"loop-bars");
            Status.Text = tempo.Loop.Info.Text;
        },"Loop");
        loop.ToolTip = "Loop the selected number of bars. Tap the BPM display to set tempo.";
        var exit = Key("Exit loop · "+letter,"\uE711",async (_,_) => {
            await SendLoopCommand(tempo,"loop-clear");
            Status.Text = tempo.Loop.Info.Text;
        });
        Put(buttons,play); Put(buttons,cue,1); Put(buttons,loop,2);
        Put(buttons,parts.Slot(tempo.Loop.Bars),3); Put(buttons,exit,4);
        Put(panel,buttons,0,3);
        bool? lastPlay = null;
        (int elapsed,int total)? previousSecond = null;
        static string Stamp(int value) => $"{value/60}:{value%60:00}";
        void Sync()
        {
            bool local = transport.Position.Duration > 0;
            var seconds = ((int)transport.Position.Seconds,(int)transport.Position.Duration);
            if (seconds != previousSecond)
            {
                clock.Text = local ? $" {Stamp(seconds.Item1)} / {Stamp(seconds.Item2)} " : "";
                previousSecond = seconds;
            }
            if (play.IsEnabled != local) play.IsEnabled = cue.IsEnabled = local;
            var hint = deck.Wave.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (unavailable.Visibility != hint) unavailable.Visibility = hint;
            if (lastPlay == transport.Position.Playing) return;
            lastPlay = transport.Position.Playing;
            var caption = lastPlay.Value ? "Pause" : "Play";
            play.Content = Icon(lastPlay.Value ? "\uE769" : "\uE768",caption);
            play.ToolTip = caption+" local track "+letter;
            AutomationProperties.SetName(play,(string)play.ToolTip);
        }
        parts.Set(deck.Browser,FocusableProperty,false);
        void ShowBrowser()
        {
            // Hidden WebView2 can defer audio metadata indefinitely. Keep the
            // composition surface live, but remove folded content from input.
            deck.Browser.Visibility = Visibility.Visible;
            deck.Browser.Focusable = !deck.Folded;
            deck.Summary.Visibility = Visibility.Collapsed;
            browser.Opacity = deck.Folded ? 0 : 1;
            browser.IsHitTestVisible = !deck.Folded;
            System.Windows.Input.KeyboardNavigation.SetTabNavigation(browser,deck.Folded ?
                System.Windows.Input.KeyboardNavigationMode.None : System.Windows.Input.KeyboardNavigationMode.Continue);
            if (deck.Folded && browser.IsKeyboardFocusWithin) fold.Focus();
            platter.Visibility = deck.Folded ? Visibility.Visible : Visibility.Collapsed;
            fold.Content = Icon(deck.Folded ? "\uE70D" : "\uE70E", deck.Folded ? "Browser" : "Hide browser");
            fold.ToolTip = (deck.Folded ? "Show browser " : "Hide browser ")+letter;
            AutomationProperties.SetName(fold,(string)fold.ToolTip);
        }
        deck.FoldChanged += ShowBrowser;
        deck.LocalPositionChanged += Sync;
        parts.Finally(() => { deck.FoldChanged -= ShowBrowser; deck.LocalPositionChanged -= Sync; });
        deck.Folded = true;
        Sync();
        var rack = Rack(panel);
        deck.AttachDropTarget(rack);
        var hint = deck.DropLabel();
        hint.Visibility = Visibility.Collapsed;
        hint.IsHitTestVisible = false;
        hint.TextWrapping = TextWrapping.Wrap;
        void Feedback(string message)
        {
            hint.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        deck.DropFeedback += Feedback;
        parts.Finally(() => deck.DropFeedback -= Feedback);
        Put(wave,hint);
        return rack;
    }
}
