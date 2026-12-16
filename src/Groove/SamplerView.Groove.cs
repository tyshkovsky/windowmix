using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using static WindowMix.GrooveParts;

namespace WindowMix;

public partial class SamplerView
{
    private GrooveParts? cassetteParts;
    private readonly Dictionary<SamplerStem,(Button mute,Button solo)> grooveRouting = [];
    private bool grooveDock;
    internal void GrooveMode(bool enabled)
    {
        grooveDock = enabled;
        ShowCassette(enabled && Tag as string == "Docked");
    }

    private void ReturnToCassette(object sender,RoutedEventArgs e) => ShowCassette(true);

    private void ShowCassette(bool enabled)
    {
        CassetteReturn.Visibility = !enabled && grooveDock && Tag as string == "Docked" ? Visibility.Visible : Visibility.Collapsed;
        StandardSampler.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        TapeHost.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if ((cassetteParts != null) == enabled) return;
        if (!enabled)
        {
            cassetteParts?.Dispose();
            cassetteParts = null;
            RefreshGrooveRows();
            TapeHost.Children.Clear();
            return;
        }
        var parts = cassetteParts = new GrooveParts();
        var tape = GridOf("24* 76*");
        var left = GridOf("* *","34 * 38");
        var input = GridOf("* a");
        parts.Set(CaptureSource,WidthProperty,double.NaN);
        Put(input,parts.Slot(CaptureSource));
        Put(input,Read(RecordingTime,12,"#EDB361"),1);
        Put(left,input,0,0,2);
        parts.Set(Cassette,VisibilityProperty,Visibility.Visible);
        parts.Set(Cassette,WidthProperty,double.NaN);
        parts.Set(Cassette,MaxHeightProperty,185d);
        parts.Set(Cassette,MarginProperty,new Thickness(4));
        Put(left,parts.Slot(Cassette),0,1,2);
        parts.Set(ContinueButton,ContentControl.ContentProperty,"Continue");
        foreach (var button in new[]{RecordButton,ContinueButton})
        {
            parts.Set(button,Control.PaddingProperty,new Thickness(2));
            parts.Set(button,MarginProperty,new Thickness(2));
        }
        Put(left,parts.Slot(RecordButton),0,2);
        Put(left,parts.Slot(ContinueButton),1,2);
        Put(tape,Rack(left));

        var right = GridOf("*","36 * 28");
        var tools = GridOf("* 36 36 36 36 36 a a");
        var nameAndGain = new DockPanel();
        var rawSlot = parts.Slot(rawGain);
        DockPanel.SetDock(rawSlot,Dock.Right);
        nameAndGain.Children.Add(rawSlot);
        nameAndGain.Children.Add(parts.Slot(SampleName));
        Put(tools,nameAndGain);
        Button Proxy(Button original,string name,string icon,string? caption = null)
        {
            var key = Key(name,icon,(_,_) => original.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),caption);
            key.SetBinding(IsEnabledProperty,new Binding("IsEnabled") { Source = original });
            return key;
        }
        var listen = Proxy(PreviewButton,"Play selection","\uE768");
        void PreviewState(object? sender,EventArgs e)
        {
            var playing = output != null;
            listen.Content = Icon(playing ? "\uE71A" : "\uE768");
            listen.ToolTip = playing ? "Stop preview" : "Play selection";
            AutomationProperties.SetName(listen,(string)listen.ToolTip);
        }
        var desc = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty,typeof(Button));
        desc.AddValueChanged(PreviewButton,PreviewState);
        parts.Finally(() => desc.RemoveValueChanged(PreviewButton,PreviewState));
        PreviewState(null,EventArgs.Empty);
        Put(tools,listen,1);
        Put(tools,Proxy(FromHereButton,"Play from cue","\uE892"),2);
        parts.Set(LoopToggle,ContentControl.ContentProperty,Icon("\uE8EE"));
        parts.Set(LoopToggle,MarginProperty,new Thickness(1));
        parts.Set(LoopToggle,AutomationProperties.NameProperty,"Loop selection");
        Put(tools,parts.Slot(LoopToggle),3);
        Put(tools,Key("Trim selection · In and Out", "\uE8C6",(_,_) => { ShowCassette(false); UpdateLayout(); TrimStart.BringIntoView(); TrimStart.Focus(); }),4);
        var undo = new Button { Content=Icon("\uE7A7"),ToolTip="Undo",Padding=new Thickness(2),Margin=new Thickness(2),
            Command=System.Windows.Input.ApplicationCommands.Undo };
        AutomationProperties.SetName(undo,"Undo");
        Put(tools,undo,5);
        Put(tools,Proxy(SaveButton,"Export WAV","\uE74E","Export WAV"),6);
        Put(tools,Key("All sampler tools, stems and clip editing","\uE712",(_,_) => ShowCassette(false),"Tools"),7);
        Put(right,tools);
        var waves = GridOf("*");
        Put(waves,parts.Slot(OriginalWaveformFrame));
        Put(waves,parts.Slot(StemLanesFrame));
        Put(right,waves,0,1);
        var info = GridOf("a a * a a a");
        Put(info,Read(StartTime,12,"#EDB361"));
        var end = Read(EndTime,12,"#EDB361");
        end.Margin = new Thickness(9,0,14,0);
        Put(info,end,1);
        var status = Read(SamplerStatus,11);
        status.ToolTip = "Open Tools for full recording and stem controls.";
        Put(info,status,2);
        parts.Set(GrabRecentButton, Control.PaddingProperty, new Thickness(5, 1, 5, 1));
        parts.Set(GrabRecentButton, MarginProperty, new Thickness(2, 0, 0, 0));
        parts.Set(GrabRecentButton, ContentControl.ContentProperty, "Grab last 30 s");
        Put(info,parts.Slot(ArmRecent),3);
        Put(info,parts.Slot(GrabRecentButton),4);
        Put(info,parts.Slot(CancelRecordButton),5);
        Put(right,info,0,2);
        Put(tape,Rack(right),1);
        TapeHost.Children.Add(tape);
        StemLanesFrame.SizeChanged += SizeGrooveRows;
        parts.Finally(() => StemLanesFrame.SizeChanged -= SizeGrooveRows);
        RefreshGrooveRows();
    }

    private void SizeGrooveRows(object sender,SizeChangedEventArgs e) => RefreshGrooveRows();

    private void RefreshGrooveRows()
    {
        bool compact = cassetteParts != null;
        var height = compact ? Math.Clamp(Math.Floor((StemLanesFrame.ActualHeight-10)/4)-3,18,64) : 42;
        foreach (var (stem,lane) in stemLanes)
        {
            if (cassetteParts is { } parts && !grooveRouting.ContainsKey(stem))
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal,HorizontalAlignment = HorizontalAlignment.Right };
                var column = lane.Row.ColumnDefinitions[0];
                parts.Set(column,ColumnDefinition.WidthProperty,new GridLength(218));
                parts.Set(lane.Gain.Caption,VisibilityProperty,Visibility.Collapsed);
                parts.Set(lane.Gain,HeightProperty,double.NaN);
                panel.Children.Add(parts.Slot(lane.Gain));
                Button Route(string symbol, Button target)
                {
                    var key = new Button { Content = symbol,Width=28,Margin=new Thickness(1),Padding=new Thickness(0),
                        MaxHeight=30,VerticalAlignment=VerticalAlignment.Center };
                    key.Click += (_,_) => target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    key.SetBinding(IsEnabledProperty,new Binding("IsEnabled") { Source=target });
                    panel.Children.Add(key);
                    return key;
                }
                var mute = Route("M",lane.Mute);
                var solo = Route("S",lane.Solo);
                grooveRouting[stem] = (mute,solo);
                Grid.SetRow(panel,1);
                lane.Row.Children.Add(panel);
                parts.Finally(() => { lane.Row.Children.Remove(panel); grooveRouting.Remove(stem); });
            }
            if (grooveRouting.TryGetValue(stem,out var routing))
            {
                foreach (var (key,source) in new[]{(routing.mute,lane.Mute),(routing.solo,lane.Solo)})
                {
                    key.ToolTip = AutomationProperties.GetName(source);
                    AutomationProperties.SetName(key,(string)key.ToolTip);
                    bool active = source.Content is "Unmute" or "Unsolo";
                    key.Content = (key == routing.mute ? "M" : "S") + (active ? "✓" : "");
                    if (active) key.Background = Ink("#95542F");
                    else key.ClearValue(Control.BackgroundProperty);
                }
            }
            var stripHeight = lane.Strip.Visibility == Visibility.Visible ? 27 : 0;
            // A spanning control can expand the auto row and push the waveform below the lane.
            lane.Row.RowDefinitions[0].Height = compact ? new GridLength(stripHeight) : GridLength.Auto;
            lane.Row.Height = height + stripHeight;
            lane.Row.RowDefinitions[1].Height = new GridLength(height);
        }
    }
}
