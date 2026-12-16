using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace WindowMix;

public partial class SamplerView
{
    private sealed class GainControl : StackPanel
    {
        internal readonly Slider Knob = new()
        {
            Minimum=-SamplerGain.Limit, Maximum=SamplerGain.Limit, SmallChange=.5, LargeChange=3,
            TickFrequency=.5, IsSnapToTickEnabled=true, Orientation=Orientation.Vertical,
            Width=32, MaxHeight=32, VerticalAlignment=VerticalAlignment.Stretch, Margin=new Thickness(1,0,1,0)
        };
        internal readonly TextBlock Caption = StemLabel("Gain");
        internal readonly Button Reset = new() { Width=63, FontSize=11, Padding=new Thickness(1,0,1,0),
            Margin=new Thickness(1,0,2,0), MinHeight=0, MaxHeight=24, VerticalAlignment=VerticalAlignment.Stretch };

        internal GainControl(string name,ControlTemplate template)
        {
            Orientation=Orientation.Horizontal;
            Height=34;
            Caption.VerticalAlignment=VerticalAlignment.Center;
            Children.Add(Caption);
            Children.Add(Knob);
            Children.Add(Reset);
            AutomationProperties.SetName(Knob,name+" gain in decibels");
            AutomationProperties.SetName(Reset,"Reset "+name+" gain to zero decibels");
            Knob.ToolTip="Drag vertically or use arrows (0.5 dB). Double-click or press 0 to reset. Boosts may clip.";
            AutomationProperties.SetHelpText(Knob,(string)Knob.ToolTip);
            Reset.ToolTip="Reset gain to 0 dB";
            Reset.Click+=(_,_)=>Knob.Value=0;
            Knob.PreviewMouseDown+=(_,e)=>{
                if (e.ChangedButton==MouseButton.Left && e.ClickCount==2)
                {
                    Knob.Focus();
                    Knob.Value=0;
                    e.Handled=true;
                }
            };
            Knob.PreviewKeyDown+=(_,e)=>{
                if (e.Key is Key.D0 or Key.NumPad0) { Knob.Value=0; e.Handled=true; }
            };
            new Dial(Knob,template).Present(true);
            void Readout() => Reset.Content=Knob.Value.ToString("+0.0;-0.0;0.0")+" dB";
            Knob.ValueChanged+=(_,_)=>Readout();
            Readout();
        }
    }

    private readonly ResourceDictionary gainResources = new() {
        Source=new Uri("/WindowMix;component/Presentation/Knob.xaml",UriKind.Relative) };
    private GainControl rawGain = null!;
    private double RawDb => !StemMixerActive && sample is { } take ? LaneFor(take).GainDb : 0;
    private void InstallRawGain()
    {
        rawGain=new GainControl("Raw take",(ControlTemplate)gainResources["Knob"]);
        ((Panel)PreviewButton.Parent).Children.Add(rawGain);
        rawGain.Knob.ValueChanged+=(_,e)=>{
            if (StemMixerActive || sample is not { } take) return;
            var before=LaneFor(take).GainDb;
            var after=e.NewValue;
            if (before==after) return;
            SetGain(after);
            if (ShouldJournal) History!.Push("Raw take gain",()=>SetGain(before),()=>SetGain(after),rawGain.Knob);
            void SetGain(double db)
            {
                LaneFor(take).GainDb=db;
                if (sample!=take || StemMixerActive) return;
                rawGain.Knob.Value=db;
                previewAudio?.SetRawGain(db);
                lastDrag=null;
                CancelGainRender();
                renderDelay.Stop();
                if (db!=0 || previewResume.HasValue || Speed!=1) renderDelay.Start();
            }
        };
    }

    private void RefreshRawGain(bool available)
    {
        rawGain.Visibility=StemMixerActive ? Visibility.Collapsed : Visibility.Visible;
        rawGain.IsEnabled=available;
        rawGain.Knob.Value=RawDb;
    }

    private (SampleWave Take,SampleRange Range,double Speed,double Db,Task<SamplerRender> Result,CancellationTokenSource Cancel)? gainCache;
    private void CancelGainRender()
    {
        if (gainCache is not { } cached) return;
        gainCache=null;
        cached.Cancel.Cancel();
        cached.Cancel.Dispose();
    }

    // Keep speed-only audio separate for note analysis and real-time knob moves.
    private Task<SamplerRender> GetOutputRender(SampleWave take,SampleRange range,double speed,StemMixPlan? mix)
    {
        var db=RawDb;
        if (mix!=null || db==0) return GetRender(take,range,speed,mix);
        if (gainCache is { } c && c.Take==take && c.Range==range && c.Speed==speed && c.Db==db &&
            !c.Result.IsCanceled && !c.Result.IsFaulted) return c.Result;
        var dry=GetRender(take,range,speed,null);
        CancelGainRender();
        var cancel=new CancellationTokenSource();
        var token=cancel.Token;
        var result=Task.Run(async ()=>SamplerGain.Render(await dry.ConfigureAwait(false),db,token),token);
        gainCache=(take,range,speed,db,result,cancel);
        return result;
    }
}
