using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

public partial class MainWindow
{
    private static void WriteMeterTone(string path,bool reverse)
    {
        const int rate=44100, frames=rate*40;
        using var w=new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36+frames*4); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate*4);
        w.Write((short)4); w.Write((short)16); w.Write("data"u8); w.Write(frames*4);
        for (int i=0;i<frames;i++)
        {
            double phase=Math.Tau*i/rate;
            w.Write((short)((reverse?1100:6000)*Math.Sin(phase*440)));
            w.Write((short)((reverse?5200:1400)*Math.Sin(phase*660)));
        }
    }

    private static int NeedleDegrees(GrooveMeter meter)
    {
        static IEnumerable<LineGeometry> Lines(Drawing drawing)
        {
            if (drawing is GeometryDrawing { Geometry: LineGeometry line }) yield return line;
            if (drawing is DrawingGroup group)
                foreach (var child in group.Children)
                    foreach (var l in Lines(child)) yield return l;
        }
        var needle=Lines(VisualTreeHelper.GetDrawing(meter)).Single(x=>(x.EndPoint-x.StartPoint).Length>50);
        var d=needle.EndPoint-needle.StartPoint;
        return (int)Math.Round(Math.Atan2(d.X,-d.Y)*180/Math.PI);
    }

    private async Task CheckNeedleMotion()
    {
        meterClock.Stop();
        try
        {
            await WaitForDeckCheck(()=>Task.FromResult(!meterPending),"Meter read pending");
            var trace=new List<object>();
            async Task<int> Sweep(bool rise)
            {
                var clock=System.Diagnostics.Stopwatch.StartNew();
                leftMeter.Update(rise ? .2 : null);
                rightMeter.Update(rise ? .05 : 0);
                var readings=new HashSet<int>();
                int previous=rise ? -44 : 30, t90=-1;
                while (clock.ElapsedMilliseconds < (rise ? 570 : 1050))
                {
                    await Task.Delay(14);
                    int ms=(int)clock.ElapsedMilliseconds;
                    int l=NeedleDegrees(leftMeter),r=NeedleDegrees(rightMeter);
                    trace.Add(new {rise,ms,l,r});
                    RequireDeckCheck(l>=-44 && l<=30 && (rise ? l>=previous : l<=previous),"Needle reversal or overshoot");
                    previous=l;
                    readings.Add(l);
                    if (t90<0 && (rise ? l>=23 : l<=-37)) t90=ms;
                }
                RequireDeckCheck(readings.Count>=5 && previous==(rise ? 30 : -44) &&
                    NeedleDegrees(rightMeter)==(rise ? -13 : -44) &&
                    leftMeter.Available==rise && rightMeter.Available,"Needle settling / N/A");
                return t90;
            }
            int riseMs=await Sweep(true),fallMs=await Sweep(false);
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"motion.json"),
                JsonSerializer.Serialize(new{riseMs,fallMs,trace}));
            RequireDeckCheck(riseMs is >=150 and <330 && fallMs>riseMs+75 && fallMs<600,"Needle response time");
            foreach(int goal in new[]{30,-44})
            {
                double start=goal==30 ? -44 : 30;
                var once=GrooveMeter.Step(start,0,goal,.2);
                var (angle,speed)=(start,0d);
                foreach(double dt in new[]{.009,.041,.016,.079,.055})
                    (angle,speed)=GrooveMeter.Step(angle,speed,goal,dt);
                RequireDeckCheck(Math.Abs(once.Angle-angle)<1e-8 && Math.Abs(once.Speed-speed)<1e-8,"Cadence changed motion");
            }
        }
        finally { meterClock.Start(); }
    }

    private async Task CheckLiveMeters()
    {
        RequireDeckCheck(SilentDeckTest && a.Browser.CoreWebView2.IsMuted && b.Browser.CoreWebView2.IsMuted &&
            recentDeckCapture==null,"Fixture requires muted decks without capture");
        Width=1180; Height=770;
        await SettleDeckLayout();
        var rows=new List<object>();
        mixingStarted=true;
        a.Trim.Value=b.Trim.Value=Master.Value=1;
        Crossfader.Value=0;
        PublishMixTargets();
        async Task<(int l,int r)> Observe(string name,Func<int,int,bool> valid)
        {
            await Task.Delay(870);
            (int l,int r) read=default;
            for(int i=0;i<30;i++)
            {
                read=(NeedleDegrees(leftMeter),NeedleDegrees(rightMeter));
                if(valid(read.l,read.r)) break;
                await Task.Delay(65);
            }
            rows.Add(new {name,left=read.l,right=read.r,currentA,currentB});
            SaveGrooveShot("vu-"+name+".png");
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"angles.json"),JsonSerializer.Serialize(rows));
            RequireDeckCheck(valid(read.l,read.r),$"{name} angles {read} at gains {currentA}/{currentB}");
            return read;
        }
        await Observe("rest",(l,r)=>l==-44 && r==-44);
        foreach(var deck in new[]{a,b})
            await deck.Browser.ExecuteScriptAsync("void audio.play()");
        await WaitForDeckCheck(async ()=>await ReadDeckAudioNumber(a,"currentTime")>2.2 &&
            await ReadDeckAudioNumber(b,"currentTime")>4.2,"Muted player clocks");
        var first=await Observe("left",(l,r)=>l>r+15 && r> -44);
        a.Folded=false;
        await Observe("expanded",(l,r)=>Math.Abs(l-first.l)<4 && Math.Abs(r-first.r)<4);
        a.Folded=true;
        Master.Value=.5;
        await Observe("master",(l,r)=>l<first.l-8 && l>r && r<first.r-8);
        Master.Value=1; a.Trim.Value=.5;
        await Observe("trim",(l,r)=>l<first.l-8 && l>r && r<first.r-8);
        a.Trim.Value=1; Crossfader.Value=1;
        await Observe("right",(l,r)=>r>l+15 && l> -44);
        b.Muted.IsChecked=true;
        await Observe("mute",(l,r)=>l==-44 && r==-44);
        b.Muted.IsChecked=false;
        Crossfader.Value=.5;
        await Observe("both",(l,r)=>l>0 && r>0);
        await CheckBandClicks();
        SetEqKnobs(a,0,0,0); SetEqKnobs(b,0,0,0);
        foreach(var deck in new[]{a,b}) await deck.Browser.ExecuteScriptAsync("audio.pause()");
        SetGroove(true);
        await Observe("pause",(l,r)=>l==-44 && r==-44);
        Crossfader.Value=0;
        a.ShowDemo();
        await WaitForDeckCheck(async ()=>!a.IsLocalAudioPage(a.Browser.Source) && a.TempoStrip.EqLow.IsEnabled &&
            await a.Browser.ExecuteScriptAsync("typeof start")=="\"function\"","Owned Sound Check page");
        RequireDeckCheck(a.Browser.CoreWebView2.IsMuted,"Sound Check must stay muted");
        await a.Browser.ExecuteScriptAsync("void start()");
        await Observe("demo",(l,r)=>l> -44 && Math.Abs(l-r)<=1);
        // App-owned browser page only. Both WebViews remain muted at the device boundary.
        await a.Browser.ExecuteScriptAsync("""
            gain.gain.value=0;
            const stereoTest=ctx.createChannelMerger(2);
            const testL=ctx.createGain(),testR=ctx.createGain();
            testL.gain.value=.28; testR.gain.value=.08;
            osc.connect(testL); osc.connect(testR);
            testL.connect(stereoTest,0,0); testR.connect(stereoTest,0,1);
            stereoTest.connect(WindowMixDeckEq.input(ctx));
            """);
        await Observe("web-left",(l,r)=>l>20 && l>r+20);
        await a.Browser.ExecuteScriptAsync("testL.gain.value=.08; testR.gain.value=.28");
        await Observe("web-right",(l,r)=>r>20 && r>l+20);
        await a.Browser.ExecuteScriptAsync("testL.gain.value=testR.gain.value=0");
        await Observe("silence",(l,r)=>l==-44 && r==-44);
        await a.Browser.ExecuteScriptAsync("stop()");
        await Observe("stop",(l,r)=>l==-44 && r==-44);
        await CheckNeedleMotion();
        mixingStarted=false;
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"deck-self-test.json"),
            JsonSerializer.Serialize(new{passed=true,rows,isolatedBandResets=24}));
        Close();
    }

    private async Task CheckBandClicks()
    {
        Slider[] bands=[a.TempoStrip.EqLow,a.TempoStrip.EqMid,a.TempoStrip.EqHigh,
            b.TempoStrip.EqLow,b.TempoStrip.EqMid,b.TempoStrip.EqHigh];
        static IEnumerable<TextBlock> Labels(DependencyObject parent)
        {
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            {
                var child=VisualTreeHelper.GetChild(parent,i);
                if (child is TextBlock text) yield return text;
                else foreach (var label in Labels(child)) yield return label;
            }
        }
        async Task CheckGraph(BrowserDeck deck)
        {
            await WaitForDeckCheck(async ()=>{
                var json=await deck.Browser.ExecuteScriptAsync("WindowMixDeckEq.getState().active[0]");
                var actual=JsonSerializer.Deserialize<double[]>(json);
                return actual!=null && actual.Zip(ReadEqKnobs(deck)).Count(p=>Math.Abs(p.First-p.Second)<.01)==3;
            },"Active EQ graph mismatch");
        }
        foreach(bool grooveView in new[]{true,false})
        foreach(bool knob in new[]{true,false})
        {
            SetGroove(grooveView);
            controlViews.Choices[(ParameterGroup.DeckEq,knob)].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await SettleDeckLayout();
            foreach(var band in bands)
            {
                SetEqKnobs(a,-6,3,-4); SetEqKnobs(b,2,-5,4);
                await CheckGraph(a); await CheckGraph(b);
                var expected=bands.Select(x=>x==band?0:x.Value).ToArray();
                RequireDeckCheck(band.IsEnabled && (band.Template.FindName("Pointer",band)!=null)==knob,"EQ view");
                band.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                    { RoutedEvent=Control.PreviewMouseDoubleClickEvent });
                RequireDeckCheck(bands.Select(x=>x.Value).SequenceEqual(expected),"Double click isolation");
                RequireDeckCheck(Labels(Shell).Any(x=>x.GetBindingExpression(TextBlock.TextProperty)?.DataItem==band &&
                    x.Text=="0"),"Reset label "+grooveView+"/"+knob);
                await CheckGraph(a); await CheckGraph(b);
            }
        }
    }
}
