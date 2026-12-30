using System;
using System.Threading;
using NAudio.Wave;
using Windows.Foundation;
using Windows.Media.Devices;

namespace Hermes.Platform
{
    internal sealed class PlaybackBeat : IDisposable
    {
        private readonly WasapiLoopbackCapture capture;
        private readonly TypedEventHandler<object, DefaultAudioRenderDeviceChangedEventArgs> renderChanged;
        private readonly BeatOnset detector;
        private readonly Action<float> pulse;
        private readonly Action disconnected;
        private int stopped;
        private Action<byte[],int> analyse;
        internal void Listen(Action<SpectrumFrame> show)
        {
            if(show==null){Interlocked.Exchange(ref analyse,null);return;}
            var fft=new PlaybackSpectrum(capture.WaveFormat);
            var throttle=System.Diagnostics.Stopwatch.StartNew();
            Interlocked.Exchange(ref analyse,(bytes,count)=>{
                if(throttle.ElapsedMilliseconds<32)return;
                throttle.Restart();
                show(fft.Measure(bytes,count));
            });
        }

        internal PlaybackBeat(Action<float> pulse, Action disconnected)
        {
            VoicePolicy.RequireLiveAudio();
            this.pulse = pulse;
            this.disconnected = disconnected;
            capture = new WasapiLoopbackCapture();
            try
            {
                var format = capture.WaveFormat as WaveFormatExtensible;
                detector = new BeatOnset(format == null ? capture.WaveFormat : format.ToStandardWaveFormat());
                renderChanged = (_, __) => Disconnect();
                capture.DataAvailable += ReadMix;
                capture.RecordingStopped += Stopped;
                MediaDevice.DefaultAudioRenderDeviceChanged += renderChanged;
                capture.StartRecording();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void ReadMix(object sender, WaveInEventArgs e)
        {
            if (Volatile.Read(ref stopped) != 0) return;
            var listener=Volatile.Read(ref analyse);
            if(listener!=null)listener(e.Buffer,e.BytesRecorded);
            float strength = detector.Measure(e.Buffer, e.BytesRecorded);
            if (strength > 0 && Volatile.Read(ref stopped) == 0) pulse(strength);
        }

        private void Stopped(object sender, StoppedEventArgs e) { Disconnect(); }

        private void Disconnect()
        {
            if (Interlocked.CompareExchange(ref stopped, 1, 0) == 0) disconnected();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref stopped, 2) == 2) return;
            if (renderChanged != null) MediaDevice.DefaultAudioRenderDeviceChanged -= renderChanged;
            capture.DataAvailable -= ReadMix;
            capture.RecordingStopped -= Stopped;
            capture.Dispose();
        }
    }

    internal sealed class BeatOnset
    {
        private readonly int frameSize, channels, sampleSize, debounce, windowSize;
        private readonly bool floating;
        private double baseline = .008, previous, squares;
        private int cooldown, frames;

        internal BeatOnset(WaveFormat format)
        {
            floating = format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32;
            if (!floating && (format.Encoding != WaveFormatEncoding.Pcm || (format.BitsPerSample != 16 && format.BitsPerSample != 24)))
                throw new NotSupportedException("The Windows playback format is not supported.");
            channels = format.Channels;
            sampleSize = format.BitsPerSample / 8;
            frameSize = format.BlockAlign;
            if (frameSize < channels * sampleSize || channels < 1 || format.SampleRate < 1000)
                throw new NotSupportedException("The Windows playback format is not supported.");
            debounce = format.SampleRate / 5;
            windowSize = format.SampleRate / 50;
        }

        // Work in short PCM windows and retain only their energy. The playback buffers are never copied.
        internal float Measure(byte[] buffer, int count)
        {
            float peak = 0;
            for (int frame = 0; frame + frameSize <= count; frame += frameSize)
            {
                for (int channel = 0; channel < channels; channel++)
                {
                    double sample = Read(buffer, frame + channel * sampleSize);
                    squares += sample * sample;
                }
                if (++frames < windowSize) continue;
                double level = Math.Sqrt(squares / (frames * channels));
                cooldown = Math.Max(0, cooldown - frames);
                if (cooldown == 0 && level > .021 && level > baseline * 1.65 && level > previous * 1.14)
                {
                    peak = Math.Max(peak, (float)Math.Min(1, level * 3.8 + .12));
                    cooldown = debounce;
                }
                baseline += (level - baseline) * .11;
                previous = level;
                frames = 0;
                squares = 0;
            }
            return peak;
        }

        internal double Read(byte[] buffer, int index)
        {
            if (floating)
            {
                float sample = BitConverter.ToSingle(buffer, index);
                return float.IsNaN(sample) ? 0 : Math.Max(-1, Math.Min(1, sample));
            }
            if (sampleSize == 2)
                return (short)(buffer[index] | buffer[index + 1] << 8) / 32768.0;
            return ((buffer[index] << 8 | buffer[index + 1] << 16 | buffer[index + 2] << 24) >> 8) / 8388608.0;
        }
    }
}
