using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    // Inject at the endpoint boundary. Never enumerate or open a real device.
    private sealed class GeneratedOutput : WindowsOutput
    {
        internal volatile string Id = "A";
        internal volatile bool Silent, Lost;
        internal int Opens, Active;
        internal override OutputEndpoint Default() => new(Id,"Fixture "+Id);
        internal override void Read(OutputEndpoint requested,WaitHandle stop,Action ready,ProcessLoopback.PacketHandler packet)
        {
            CheckEndpoint(requested,Id);
            Interlocked.Increment(ref Active);
            Interlocked.Increment(ref Opens);
            try
            {
                var start = ProcessLoopback.ClockSeconds;
                ready();
                var pcm = new short[882];
                int frame = 0;
                while (!stop.WaitOne(5))
                {
                    if (Lost) throw new InvalidOperationException("Device removed");
                    CheckEndpoint(requested,Id);
                    while (frame+441 <= (ProcessLoopback.ClockSeconds-start)*44100 && !stop.WaitOne(0))
                    {
                        for (int i=0;i<441;i++)
                        {
                            double angle = (frame+i)*2*Math.PI/44100;
                            pcm[2*i] = (short)(Silent ? 0 : 14000*Math.Sin(330*angle));
                            pcm[2*i+1] = (short)(Silent ? 0 : 9000*Math.Sin(550*angle));
                        }
                        packet(pcm,441,start+frame/44100d,false);
                        frame += 441;
                    }
                }
            }
            finally { Interlocked.Decrement(ref Active); }
        }
    }

    private async Task<object> CheckOutput(string folder,SamplerHost host)
    {
        var input = new GeneratedOutput();
        outputInput = input;
        EnableCaptureControls();
        void Expect(bool condition,string detail)
        {
            if (!condition) throw new InvalidOperationException(detail+" · "+SamplerStatus.Text);
        }
        void Confirm()
        {
            OutputPermission.IsChecked = true;
            OutputPermission.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        void Arm()
        {
            Expect(ArmRecent.IsEnabled,"Arm disabled");
            ArmRecent.IsChecked = true;
            ArmRecent.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        async Task Record()
        {
            Expect(RecordButton.IsEnabled,"Record disabled");
            ClickStemButton(RecordButton);
            await WaitForCondition(()=>connecting==null);
        }
        async Task<int> VerifyWave(string name)
        {
            var take = sample!;
            Expect(takeSource==SampleCaptureSource.WindowsOutput && take.Channels==2 && take.SampleRate==44100 &&
                take.FrameCount>8820 && output==null,"Stereo format or monitoring");
            var range = new SampleRange(441, take.FrameCount-441);
            SetSelectionFrames(take,range.StartFrame,range.EndFrame);
            string file = Path.Combine(folder,name+".wav");
            await WriteSelectionWav(take,file);
            Expect(SamplerFileDropCheck.Matches(CreateFileDrop(file),take,range) &&
                SamplerFileDropCheck.Matches(PrepareSelectionDrag(take,name+"-drag.wav"),take,range),"WAV mismatch");
            using var reader = new BinaryReader(File.OpenRead(file));
            reader.BaseStream.Position = 44;
            var crossing = new int[2];
            var previous = new short[2];
            for (int i=0;i<range.FrameCount;i++)
                for (int c=0;c<2;c++)
                {
                    var value = reader.ReadInt16();
                    if (previous[c]<=0 && value>0) crossing[c]++;
                    previous[c]=value;
                }
            Expect(Math.Abs(crossing[0]*44100d/range.FrameCount-330)<35 &&
                Math.Abs(crossing[1]*44100d/range.FrameCount-550)<45,"Channel order or timing");
            return range.FrameCount;
        }

        CaptureSource.SelectedIndex = (int)SampleCaptureSource.WindowsOutput;
        Expect(!ArmRecent.IsEnabled && !RecordButton.IsEnabled && OutputName.Text.Contains("Fixture A"),"Idle controls");
        await BeginRecording();
        await StartRolling();
        Expect(recording==null && ring==null && input.Opens==0,"Unconfirmed capture");
        Confirm();
        Expect(input.Opens==0 && OutputState.Text=="Idle","Idle capture");
        await Record();
        await WaitForCondition(()=>recording?.ElapsedSeconds>.45 && OutputLevel.Value>.2);
        Expect(!ArmRecent.IsEnabled && OutputState.Text.Contains("REC"),"Recording indicator");
        await Record();
        await WaitForCondition(()=>!finishing && input.Active==0);
        int manual = await VerifyWave("manual");
        var first = sample;
        input.Silent = true;
        Confirm();
        await Record();
        await Task.Delay(180);
        await Record();
        await WaitForCondition(()=>!finishing);
        Expect(sample==first && SamplerStatus.Text.Contains("No signal"),"Silent manual take");
        Confirm();
        Arm();
        await WaitForCondition(()=>GrabRecentButton.IsEnabled);
        await Task.Delay(130);
        await GrabRecentSample();
        Expect(sample==first && SamplerStatus.Text.Contains("No signal"),"Silent Grab");
        input.Silent=false;
        await WaitForCondition(()=>OutputLevel.Value>.2);
        await Task.Delay(400);
        Expect(!RecordButton.IsEnabled && !PreviewButton.IsEnabled && OutputState.Text.Contains("ARMED"),"Arm state");
        ClickStemButton(GrabRecentButton);
        await WaitForCondition(()=>!grabbing);
        Expect(sample!=first && showingGrab,"Grab failed");
        // Inspect only the sounding tail after the initial silent packets.
        var grabbed=sample!;
        Expect(ToneAmplitude(new(grabbed,new(grabbed.FrameCount-11025,grabbed.FrameCount)),330)>.3,"Grab tone");
        input.Id="B";
        await WaitForCondition(()=>ring==null && input.Active==0);
        Expect(!GrabRecentButton.IsEnabled && !OutputAllowed && sample==grabbed,"Default switch");
        ClickStemButton(RefreshEndpoint);
        Expect(OutputName.Text.Contains("Fixture B"),"Device refresh");
        Confirm();
        await Record();
        input.Lost=true;
        await WaitForCondition(()=>recording==null && !finishing && input.Active==0);
        Expect(sample==grabbed && SamplerStatus.Text.Contains("Device removed"),"Lost device");
        input.Lost=false;
        Confirm();
        Arm();
        await WaitForCondition(()=>OutputLevel.Value>.2);
        await Task.Delay(460);
        await GrabRecentSample();
        int rolling = await VerifyWave("rolling");
        PlaceCue(.5);
        await StartPreview();
        await OpenNotes(null);
        Expect(!CanTogglePreview && !FromHereButton.IsEnabled && output==null &&
            SamplerStatus.Text.Contains("Disarm Windows Output"),"Preview lockout");
        var oldRing = ring!;
        var beforeDisarm = sample;
        ArmRecent.IsChecked = false;
        ArmRecent.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        await WaitForCondition(()=>input.Active==0);
        Expect(!OutputAllowed && ring==null && grabFromHistory==null && sample==beforeDisarm,"Disarm");
        try { oldRing.Snapshot(SampleCaptureSource.WindowsOutput); throw new Exception("Stale ring"); }
        catch (ObjectDisposedException) { }
        Confirm();
        Arm();
        await WaitForCondition(()=>OutputLevel.Value>.2);
        CaptureSource.SelectedIndex = 0;
        await WaitForCondition(()=>input.Active==0);
        Expect(ring==null && PreviewButton.IsEnabled && OutputPanel.Visibility==Visibility.Collapsed,"Source change");
        CaptureSource.SelectedIndex = (int)SampleCaptureSource.WindowsOutput;
        Confirm();
        await Record();
        host.ToggleVisibility();
        await WaitForCondition(()=>input.Active==0);
        Expect(recording==null && !OutputAllowed && output==null,"Hidden capture");
        host.Dock();
        host.PopOut();
        Confirm();
        Arm();
        await WaitForCondition(()=>OutputLevel.Value>.2 && GrabRecentButton.IsEnabled);
        Window.GetWindow(this)!.Close();
        await WaitForCondition(()=>input.Active==0);
        Expect(!OutputAllowed && ring==null && grabFromHistory==null,"Floating close retained capture");
        host.Dock();
        double now = 0;
        using var timed = new SamplerRollingCapture(SampleCaptureSource.WindowsOutput,()=>now);
        timed.Push(false,[999,999],0);
        now = 31;
        try { timed.Snapshot(SampleCaptureSource.WindowsOutput); throw new Exception("Expired signal survived"); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("No signal")) { }
        timed.Push(false,[300,400],31*44100-1);
        Expect(timed.Snapshot(SampleCaptureSource.WindowsOutput).FrameCount==30*44100,"Window length");
        return new {passed=true,manual,rolling,input.Opens,input.Active,stereo=true,silent=true,
            disarmed=true,expired=true,previewLocked=true,floatClosed=true,
            defaultSwitch=true,loss=true,sourceChange=true,hidden=true,nativeDrop=true,realEndpoint=false};
    }
}
