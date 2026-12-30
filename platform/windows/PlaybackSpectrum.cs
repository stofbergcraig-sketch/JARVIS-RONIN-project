using System;
using System.IO;
using System.Threading;
using NAudio.Wave;
using NAudio.Dsp;

namespace Hermes.Platform
{
    internal sealed class SpectrumFrame
    {
        internal readonly int[] Bands;
        internal readonly int Level, PeakHz;
        internal SpectrumFrame(int[] bands,int level,int peakHz)
        { Bands=bands; Level=level; PeakHz=peakHz; }
        internal static readonly SpectrumFrame Silence=new SpectrumFrame(new int[24],0,0);
    }

    // Analyse a single block in memory. Retain only 24 logarithmic levels, RMS
    // and the strongest bin. Opposite stereo phases must not cancel one another.
    internal sealed class PlaybackSpectrum
    {
        private readonly BeatOnset format;
        private readonly int channels,step,rate,stride,size,order;
        private readonly Complex[] bins;
        private readonly float[] window;
        private readonly double[] power;
        internal readonly int BlockBytes;
        internal PlaybackSpectrum(WaveFormat f)
        {
            var ext=f as WaveFormatExtensible;
            if(ext!=null)f=ext.ToStandardWaveFormat();
            format=new BeatOnset(f);
            rate=f.SampleRate;step=f.BlockAlign;channels=f.Channels;stride=f.BitsPerSample/8;
            if(rate<8000 || rate>192000 || channels>8 || step!=channels*stride)
                throw new NotSupportedException("Use PCM or float WAV, 8 to 192 kHz and up to eight channels.");
            order=rate<=24000?10:rate<=48000?11:12;
            size=1<<order;BlockBytes=size*step;bins=new Complex[size];
            window=new float[size];power=new double[channels];
            for(int i=0;i<size;i++)window[i]=(float)FastFourierTransform.HammingWindow(i,size);
        }
        internal SpectrumFrame Measure(byte[] bytes,int count)
        {
            if(count<step || count>bytes.Length)return SpectrumFrame.Silence;
            count-=count%step;
            int n=Math.Min(size,count/step),start=count-n*step,loud=0;
            Array.Clear(power,0,power.Length);
            for(int ch=0;ch<channels;ch++)
            {
                double sum=0;
                for(int i=start+ch*stride;i<count;i+=step)
                {
                    double v=format.Read(bytes,i);sum+=v*v;
                }
                power[ch]=sum;
                if(sum>power[loud])loud=ch;
            }
            double rms=Math.Sqrt(power[loud]/n);
            if(rms<.00012)return SpectrumFrame.Silence;
            for(int j=0;j<n;j++)
                bins[j].X=(float)(format.Read(bytes,start+j*step+loud*stride)*window[j]);
            FastFourierTransform.FFT(true,order,bins);
            var levels=new int[24];int hz=0;double peak=0;
            for(int k=1;k<=size/2;k++)
            {
                double f=(double)rate*k/size;
                if(f>20000)break;
                double amplitude=Math.Sqrt(bins[k].X*bins[k].X+bins[k].Y*bins[k].Y);
                if(amplitude>peak){peak=amplitude;hz=(int)Math.Round(f);}
                int ix=Math.Max(0,Math.Min(23,(int)(Math.Log(f/32,2)*2.6)));
                levels[ix]=Math.Max(levels[ix],Scale(amplitude*3.7));
            }
            Array.Clear(bins,0,bins.Length);
            return new SpectrumFrame(levels,Scale(rms),hz);
        }
        private static int Scale(double v)
        { return (int)Math.Round(100*Math.Max(0,Math.Min(1,1+Math.Log10(Math.Max(1e-6,v))/3.4))); }
    }

    // Seek by elapsed samples. No playback device, microphone or recording
    // permission is needed to inspect an explicitly selected local track.
    internal sealed class SpectrumFile : IDisposable
    {
        private readonly LocalWave source;
        private readonly WaveFileReader wave;
        private readonly PlaybackSpectrum meter;
        private readonly byte[] block;
        private readonly int align,rate;
        internal readonly double Duration;
        internal SpectrumFile(string path)
        {
            if(!".wav".Equals(Path.GetExtension(path),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Select a local WAV.");
            source=new LocalWave(path);wave=source.Audio;
            try
            {
                var f=wave.WaveFormat;meter=new PlaybackSpectrum(f);
                align=f.BlockAlign;rate=f.SampleRate;
                Duration=wave.Length/(double)align/rate;
                if(wave.Length%align!=0 || Duration<=0 || Duration>10800 || wave.Length>new FileInfo(path).Length)
                    throw new InvalidDataException("Invalid WAV duration.");
                block=new byte[meter.BlockBytes];
            }
            catch{source.Dispose();throw;}
        }
        internal SpectrumFrame Sample(double elapsed)
        {
            if(!(elapsed>=0) || elapsed>=Duration)return SpectrumFrame.Silence;
            wave.Position=(long)(rate*elapsed)*align;
            int read=wave.Read(block,0,block.Length);
            try{return meter.Measure(block,read);}
            finally{Array.Clear(block,0,read);}
        }
        public void Dispose(){source.Dispose();}
    }

    // One user-authorised Windows output tap shared by the orb and the studio.
    // Owning one view never silently opens the other view or keeps its lease.
    internal sealed class OutputMeter
    {
        private PlaybackBeat driver;
        private Action<float> beat;
        private Action<SpectrumFrame> bands;
        private Action noBeat,noBands;
        private sealed class Lease : IDisposable
        {
            internal Action Close;
            public void Dispose(){var action=Interlocked.Exchange(ref Close,null);if(action!=null)action();}
        }
        private void Ensure()
        {
            if(VoicePolicy.Isolated)throw new InvalidOperationException("Live sound disabled in silent review.");
            if(driver==null)driver=new PlaybackBeat(value=>{
                var emit=Volatile.Read(ref beat);if(emit!=null)emit(value);
            },()=>{
                var a=Volatile.Read(ref noBeat);var b=Volatile.Read(ref noBands);
                if(a!=null)a();if(b!=null)b();
            });
        }
        private void Release()
        {
            if(beat==null && bands==null && driver!=null){var old=driver;driver=null;old.Dispose();}
        }
        internal IDisposable Pulse(Action<float> show,Action lost)
        {
            if(beat!=null)throw new InvalidOperationException("Music reaction already open.");
            noBeat=lost;beat=show;
            try{Ensure();}
            catch{beat=null;noBeat=null;Release();throw;}
            return new Lease{Close=()=>{beat=null;noBeat=null;Release();}};
        }
        internal IDisposable Spectrum(Action<SpectrumFrame> show,Action lost)
        {
            if(bands!=null)throw new InvalidOperationException("Visualiser already open.");
            noBands=lost;bands=show;
            try{Ensure();driver.Listen(show);}
            catch{bands=null;noBands=null;Release();throw;}
            return new Lease{Close=()=>{driver.Listen(null);bands=null;noBands=null;Release();}};
        }
    }
}
