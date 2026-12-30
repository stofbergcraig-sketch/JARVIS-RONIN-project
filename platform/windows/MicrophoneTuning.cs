using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Hermes.Storage;

namespace Hermes.Platform
{
    // Publish one immutable snapshot. A running turn never switches input halfway
    // through. The default snapshot is deliberately identical to the old path.
    internal sealed class MicrophoneTuning
    {
        internal static volatile MicrophoneTuning Current=new MicrophoneTuning(new ListeningProfile());
        internal readonly string Key;
        internal readonly int Gain,Noise,Sensitivity;
        internal bool Custom {get{return Key!="" || Gain!=100 || Noise!=0;}}
        internal MicrophoneTuning(ListeningProfile prefs)
        {
            prefs.Check(); Key=prefs.Device;Gain=prefs.Gain;Noise=prefs.Noise;Sensitivity=prefs.Sensitivity;
        }
        internal sealed class Input
        {
            internal string Name,Key;
            internal int Number;
            public override string ToString(){return Name;}
        }
        internal static Input[] Inputs()
        {
            var rows=new List<Input> { new Input {Name="Windows default microphone",Number=-1,Key=""} };
            if(VoicePolicy.PrivateReview)return rows.ToArray();
            try
            {
                for(int n=0;n<WaveIn.DeviceCount && n<64;n++)
                {
                    var item=WaveIn.GetCapabilities(n);
                    string label=item.ProductName.Trim();
                    if(label.Length==0 || item.Channels<1)continue;
                    rows.Add(new Input { Name=label, Key=item.NameGuid.ToString("N")+"."+item.ProductGuid.ToString("N")+"."+label,Number=n });
                }
            }
            catch(NAudio.MmException){return rows.Take(1).ToArray();}
            return rows.ToArray();
        }
        internal int Resolve(Input[] devices)
        {
            if(Key.Length==0)return -1;
            var matches=devices.Where(d=>d.Key==Key).ToArray();
            if(matches.Length!=1 || matches[0].Number<0)throw new SelectedMicrophoneException();
            return matches[0].Number;
        }
        internal int Number(){return Key==""?-1:Resolve(Inputs());}
        internal double Trigger(double threshold)
        {
            return Sensitivity==1 ? threshold : threshold*(Sensitivity==2?.78:1.32);
        }
        internal double Onset(double threshold)
        {
            return Noise==0 ? threshold : threshold*(Noise==1?1.38:1.85);
        }
        internal bool ClearVoice(double rms){return Noise==0 || rms>=(Noise==1?95:180);}
        internal void Adjust(byte[] buffer,int count)
        {
            if(Gain==100)return;
            for(int i=0;i+1<count;i+=2)
            {
                int value=(short)(buffer[i]|buffer[i+1]<<8);
                int sample=Math.Max(short.MinValue,Math.Min(short.MaxValue,value*Gain/100));
                buffer[i]=(byte)sample;buffer[i+1]=(byte)(sample>>8);
            }
        }
    }
    internal sealed class SelectedMicrophoneException : IOException
    {
        internal SelectedMicrophoneException():base("Selected microphone missing or ambiguous."){}
    }

    // Only accumulate signal statistics. No Wave stream, recogniser, journal
    // or speaker enrolment ever receives audio from this check. dBFS values
    // describe digital input, not sound pressure in the user's room.
    internal sealed class MicrophoneMeter
    {
        private const int Rate=16000, Block=Rate/10, Room=Rate, Total=Rate*5;
        private int count,peak,voiced;
        private double roomEnergy,blockEnergy,loudest;
        internal bool Done {get{return count>=Total;}}
        internal bool SpeakNow {get{return count>=Room;}}
        internal int Level {get;private set;}
        internal Action<int,bool> Progress;

        private static int Db(double amplitude)
        {
            return (int)Math.Round(20*Math.Log10(Math.Max(1,amplitude)/32768.0));
        }
        internal void Observe(byte[] data,int bytes)
        {
            for(int i=0;i+1<bytes && !Done;i+=2)
            {
                int pcm=(short)(data[i]|(data[i+1]<<8));
                int square=pcm*pcm;
                if(count<Room)roomEnergy+=square;
                peak=Math.Max(peak,Math.Abs(pcm));
                blockEnergy+=square;
                if(++count%Block!=0)continue;
                double rms=Math.Sqrt(blockEnergy/Block);
                Level=Math.Min(100,Math.Max(0,(Db(rms)+60)*100/60));
                if(count>Room)
                {
                    loudest=Math.Max(loudest,rms);
                    if(rms>Math.Max(50,Math.Sqrt(roomEnergy/Room)*2.5))voiced++;
                }
                blockEnergy=0;
            }
        }
        internal string Report()
        {
            if(!Done)return "Level check stopped. Try again when the microphone is available.";
            if(peak==0)return "No input detected. Check your microphone and its permissions.";
            string advice=peak>=32500?"Peaks at the limit. Lower the input level.":
                voiced<3?"Little change. Pause first, then speak closer to the mic.":
                Db(loudest)<-39?"Speech is quiet. Move closer or raise the level.":
                Db(loudest)-Db(Math.Sqrt(roomEnergy/Room))<13?"Try a quieter spot or moderate noise handling.":
                "Clear rise above the background.";
            return "Room "+Db(Math.Sqrt(roomEnergy/Room))+" dBFS   ·   Speech "+Db(loudest)+" dBFS   ·   Peak "+Db(peak)+" dBFS\r\n"+advice;
        }
        internal async Task<AudioOutcome> Capture(CancellationToken token,Action<int,bool> level)
        {
            token.ThrowIfCancellationRequested();
            VoicePolicy.RequireLiveAudio();
            var tuning=MicrophoneTuning.Current;
            var finished=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using(var input=new WaveInEvent {DeviceNumber=tuning.Number(),WaveFormat=new WaveFormat(Rate,16,1),BufferMilliseconds=50})
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            using(timeout.Token.Register(()=>finished.TrySetResult(false)))
            {
                var gate=new object();
                input.DataAvailable+=delegate(object sender,WaveInEventArgs e) {
                    lock(gate)
                    {
                        if(finished.Task.IsCompleted || token.IsCancellationRequested || e.BytesRecorded<2)return;
                        int previous=count/Block;
                        tuning.Adjust(e.Buffer,e.BytesRecorded);
                        Observe(e.Buffer,e.BytesRecorded);
                        Array.Clear(e.Buffer,0,e.BytesRecorded);
                        if(!Done && previous!=count/Block)level(Level,SpeakNow);
                        if(Done)finished.TrySetResult(true);
                    }
                };
                input.RecordingStopped+=delegate {finished.TrySetResult(false);};
                timeout.CancelAfter(7500);
                token.ThrowIfCancellationRequested();
                input.StartRecording();
                bool complete=await finished.Task.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new AudioOutcome(null,complete?Report():"Input stopped before the check finished. Check the selected microphone.",!complete);
            }
        }
    }

    // System.Speech normally uses the Windows default. A deliberate override
    // feeds the same 16 kHz input as Talk, without opening a second microphone.
    internal sealed class RecognitionInput : IDisposable
    {
        private readonly CancellationTokenSource life;
        private readonly LivePcmStream stream;
        private readonly WaveInEvent input;
        private readonly object gate=new object();
        private bool closed;
        internal RecognitionInput(SpeechRecognitionEngine engine,MicrophoneTuning profile,CancellationToken token)
        {
            VoicePolicy.RequireLiveAudio();
            int number=profile.Number();
            life=CancellationTokenSource.CreateLinkedTokenSource(token);
            stream=new LivePcmStream(life.Token);
            try
            {
                input=new WaveInEvent{DeviceNumber=number,WaveFormat=new WaveFormat(16000,16,1),BufferMilliseconds=32};
                input.DataAvailable+=delegate(object sender,WaveInEventArgs e){
                    lock(gate)
                    {
                        if(closed || life.IsCancellationRequested || e.BytesRecorded<2)return;
                        var block=new byte[e.BytesRecorded];
                        Buffer.BlockCopy(e.Buffer,0,block,0,block.Length);
                        profile.Adjust(block,block.Length);
                        if(!stream.Offer(block))life.Cancel();
                    }
                };
                input.RecordingStopped+=delegate {lock(gate){if(!closed)life.Cancel();}};
                engine.SetInputToAudioStream(stream,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                token.ThrowIfCancellationRequested();
                input.StartRecording();
            }
            catch{Dispose();throw;}
        }
        public void Dispose()
        {
            lock(gate){if(closed)return;closed=true;life.Cancel();}
            if(input!=null)input.Dispose();
            stream.Dispose();life.Dispose();
        }
    }
}
