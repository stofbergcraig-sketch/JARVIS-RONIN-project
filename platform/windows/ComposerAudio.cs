using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace Hermes.Platform
{
    // A draft has no command grammar, wake listener, fallback provider or
    // dialogue history. Share the installed microphone and anonymous pipes,
    // with no speculative prefix, input logging or temporary speech files.
    internal static partial class LocalSpeech
    {
        internal static async Task<string> DecodeComposer(byte[] wave, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if(wave==null || wave.Length<=44)return null;
            int context=Math.Max(384,Math.Min(1500,wave.Length/640+150));
            var search=wave.Length<192000 ? " -bo 1 -bs 1" : "";
            var result=await WhisperWorker((threads,seconds)=>Run(Whisper,"-m \""+English+"\" --vad -vm \""+Vad+
                "\" -vp 350 -vsd 600 -l en -ng -nt -np -sns -of transcript -t "+threads.ToString(CultureInfo.InvariantCulture)+" -ac "+
                context.ToString(CultureInfo.InvariantCulture)+search+" -f -",
                wave,16384,cancel,seconds),30,cancel).ConfigureAwait(false);
            try
            {
                cancel.ThrowIfCancellationRequested();
                var text=Regex.Replace(Encoding.UTF8.GetString(result).Trim(),@"\s+"," ");
                if(text.Length==0 || Regex.IsMatch(text,@"^(?:\[[^\]]*\]|\([^)]*\)|[. …]+)$"))return null;
                return text;
            }
            finally {Array.Clear(result,0,result.Length);}
        }
    }

    internal interface IComposerAudio
    {
        string Check();
        Task<byte[]> Record(CancellationToken cancel, Task finish, Action<int> level);
        Task<string> Transcribe(byte[] wave,CancellationToken cancel);
    }

    internal sealed class ComposerAudio : IComposerAudio
    {
        public string Check()
        {
            if(!LocalSpeech.HasDictation)return "Local dictation is missing. Restore the Whisper pack or type your message.";
            if(VoicePolicy.PrivateReview)return "Microphone access is off in private tests. Type your message.";
            if(WaveIn.DeviceCount<1)return "No microphone found. Connect one or type your message.";
            return null;
        }

        public Task<byte[]> Record(CancellationToken cancel, Task finish, Action<int> level)
        {
            // A supplied release task selects the same bounded, held capture
            // used by the existing app. It waits for the stop action or limit.
            return SpeechMicrophone.Record(cancel,delegate{},level,delegate{},delegate{},finish);
        }

        public Task<string> Transcribe(byte[] wave,CancellationToken cancel)
        {
            return LocalSpeech.DecodeComposer(wave,cancel);
        }
    }
}
