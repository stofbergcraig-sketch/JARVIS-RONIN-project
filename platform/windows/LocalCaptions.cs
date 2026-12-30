using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Hermes.Platform
{
    // Bound chunk sizes before passing an explicitly selected file to the
    // existing WAV decoder. Retain the same read-only handle during validation.
    internal sealed class LocalWave : IDisposable
    {
        private readonly LocalPaths pin;
        private readonly FileStream input;
        internal readonly WaveFileReader Audio;
        internal LocalWave(string path)
        {
            if(!".wav".Equals(Path.GetExtension(path),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Select a WAV.");
            pin=new LocalPaths(path,false);
            try
            {
                input=new FileStream(EngineeringWorker.CheckFile(pin.Pathname,256L<<20),FileMode.Open,FileAccess.Read,FileShare.Read);
                var header=new BinaryReader(input,Encoding.ASCII,true);
                if(input.Length>256L<<20 || input.Length<44 || header.ReadUInt32()!=0x46464952 ||
                    (long)header.ReadUInt32()+8>input.Length || header.ReadUInt32()!=0x45564157)
                    throw new InvalidDataException("Unrecognised WAV header.");
                bool format=false,data=false;
                for(int i=0;i<256 && input.Position+8<=input.Length;i++)
                {
                    uint kind=header.ReadUInt32();long n=header.ReadUInt32(),end=input.Position+n;
                    if(end>input.Length)throw new InvalidDataException("WAV data is incomplete.");
                    if(kind==0x20746d66)
                    {
                        if(format || n<16 || n>128)throw new InvalidDataException("Unsupported WAV format.");
                        int type=header.ReadUInt16();
                        if(type!=1 && type!=3 && type!=65534 || type==65534 && n<40)
                            throw new InvalidDataException("Use uncompressed PCM or float WAV.");
                        format=true;
                    }
                    else if(kind==0x61746164)
                    {
                        if(!format || data || n==0)throw new InvalidDataException("Invalid WAV layout.");
                        data=true;
                    }
                    input.Position=end+(n%2);
                }
                if(!data || input.Position+8<=input.Length)throw new InvalidDataException("Unsupported WAV structure.");
                input.Position=0;
                Audio=new WaveFileReader(input);
                var f=Audio.WaveFormat;
                if(f.SampleRate<8000 || f.SampleRate>192000 || f.Channels<1 || f.Channels>8 ||
                    (f.BitsPerSample!=16 && f.BitsPerSample!=24 && f.BitsPerSample!=32) ||
                    f.BlockAlign!=f.BitsPerSample*f.Channels/8 || f.AverageBytesPerSecond!=f.SampleRate*f.BlockAlign)
                    throw new InvalidDataException("Unsupported WAV sample format.");
            }
            catch{Dispose();throw;}
        }
        public void Dispose(){if(Audio!=null)Audio.Dispose();if(input!=null)input.Dispose();pin.Dispose();}
    }

    internal static partial class LocalSpeech
    {
        // A pause near the end is a better chunk boundary than the middle of
        // a syllable. Keep all samples by carrying the suffix into the next read.
        internal static int CaptionBoundary(byte[] pcm,int rate)
        {
            int window=2*Math.Max(1,rate/50),quiet=0;
            for(int end=pcm.Length;end>=pcm.Length-8*rate+window;end-=window)
            {
                long energy=0;
                for(int i=end-window;i<end;i+=2)
                {
                    int sample=(short)(pcm[i]|pcm[i+1]<<8);energy+=sample*sample;
                }
                quiet=energy<window*1352L?quiet+1:0;
                if(quiet==6)return end+2*window;
            }
            return pcm.Length;
        }
        internal static bool CanCaption {get{return File.Exists(Whisper)&&File.Exists(Multilingual);}}
        internal static async Task<CaptionTrack> ReadCaptions(string file,string language,string target,
            Action<int> progress,CancellationToken cancel)
        {
            bool audio=".wav".Equals(Path.GetExtension(file),StringComparison.OrdinalIgnoreCase);
            if(String.IsNullOrEmpty(target))return await Decode(file,language,false,progress,cancel).ConfigureAwait(false);
            bool pack=CaptionLanguage.Installed && ((target=="en" && language=="es") || (target=="es" && language=="en"));
            if(!pack)
            {
                if(target!="en" || !audio || language=="en")throw new NotSupportedException("No local pack for that translation.");
                return await Decode(file,language,true,progress,cancel).ConfigureAwait(false);
            }
            int share=audio?75:0;
            var track=await Decode(file,language,false,n=>progress(share*n/100),cancel).ConfigureAwait(false);
            return CaptionLanguage.Translate(track,language+target,n=>progress(share+(100-share)*n/100),cancel);
        }
        private static async Task<CaptionTrack> Decode(string file,string language,bool translate,
            Action<int> progress,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            string ext=Path.GetExtension(file).ToLowerInvariant();
            if(!translate && (ext==".srt"||ext==".vtt"))
            {
                string source;
                using(var pin=new LocalPaths(file,false))
                using(var stream=new FileStream(EngineeringWorker.CheckFile(pin.Pathname,2*1024*1024),FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true),false))
                {
                    if(stream.Length>2*1024*1024)throw new InvalidDataException("Subtitle file too large.");
                    source=reader.ReadToEnd();
                }
                cancel.ThrowIfCancellationRequested();
                return CaptionTrack.Parse(source,ext==".vtt");
            }
            if(ext!=".wav" || !Regex.IsMatch(language??"",@"\A(?:auto|en|es|fr|de|it|pt|nl|ja|zh|ru)\z"))
                throw new NotSupportedException("Choose subtitles, or a WAV in a supported source language.");
            if(!CanCaption)throw new InvalidOperationException("The local multilingual model is unavailable.");
            using(var local=new LocalWave(file))
            {
                var audio=local.Audio;
                if(audio.WaveFormat.Channels>2 || audio.TotalTime.TotalSeconds>1200)
                    throw new NotSupportedException("Use a mono or stereo WAV of up to twenty minutes.");
                int length=(int)Math.Ceiling(audio.TotalTime.TotalMilliseconds);
                var source=audio.ToSampleProvider();
                if(source.WaveFormat.Channels==2)source=new StereoToMonoSampleProvider(source);
                // Keep the file's own clock and bandwidth. This Whisper build
                // resamples WAV input internally. An additional low-pass conversion
                // here lost short words and numbers in low-fidelity speech.
                int rate=source.WaveFormat.SampleRate;
                IWaveProvider mono=audio.WaveFormat.Encoding==WaveFormatEncoding.Pcm &&
                    audio.WaveFormat.Channels==1 && audio.WaveFormat.BitsPerSample==16?
                    (IWaveProvider)audio:new SampleToWaveProvider16(source);
                var cues=new List<CaptionCue>();
                byte[] block=new byte[rate*2*24];int offset=0,tail=0;
                while(true)
                {
                    cancel.ThrowIfCancellationRequested();
                    int count=tail;
                    while(count<block.Length)
                    {
                        int got=mono.Read(block,count,Math.Min(block.Length-count,8192));
                        if(got<=0)break;
                        count+=got;
                        cancel.ThrowIfCancellationRequested();
                    }
                    if(count<2)break;
                    bool endOfFile=count<block.Length;
                    int loaded=count;
                    if(!endOfFile)count=CaptionBoundary(block,rate);
                    int span=(int)(count*500L/rate);
                    long sum=0;
                    for(int i=0;i+1<count;i+=2)
                    {
                        int sample=(short)(block[i]|block[i+1]<<8);sum+=sample*sample;
                    }
                    if(sum>count*32L)
                    {
                        byte[] pcm=block;
                        if(count!=block.Length){pcm=new byte[count];Buffer.BlockCopy(block,0,pcm,0,count);}
                        byte[] bytes=Wave(pcm,rate);
                        if(pcm!=block)Array.Clear(pcm,0,pcm.Length);
                        try
                        {
                            var result=await Run(Whisper,"-m \""+Multilingual+"\" -ng -np -sns -t 2 -bo 4 -bs 4 -ml 112 -sow "+(span<11500?"-ac 768 ":"")+"-l "+
                                language+(translate?" -tr":"")+" -of transcript -f -",bytes,65536,cancel,60).ConfigureAwait(false);
                            CaptionTrack.ReadSpeech(Encoding.UTF8.GetString(result),offset,span,cues);
                        }
                        finally{Array.Clear(bytes,0,bytes.Length);}
                    }
                    offset+=span;progress(Math.Min(100,100*offset/Math.Max(length,1)));
                    if(endOfFile)break;
                    tail=loaded-count;
                    if(tail>0)Buffer.BlockCopy(block,count,block,0,tail);
                }
                Array.Clear(block,0,block.Length);
                cancel.ThrowIfCancellationRequested();
                return new CaptionTrack(cues,translate?"English translation · automatic":"Speech captions · automatic",length);
            }
        }
    }
}
