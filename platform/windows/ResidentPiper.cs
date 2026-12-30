using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Text;

namespace Hermes.Platform
{
    internal static partial class LocalSpeech
    {
        // One model per trained voice session. Read exactly one framed WAV per
        // request, never infer completion from a pause in the PCM stream.
        internal sealed class ResidentPiper : IDisposable
        {
            private readonly object gate = new object();
            private Process process;
            private Timer idle;
            private bool closed;

            internal Task<byte[]> Prepare(string text, bool cue, CancellationToken token)
            {
                return Task.Run(() => {
                    lock (gate)
                    {
                        token.ThrowIfCancellationRequested();
                        if (closed) throw new OperationCanceledException();
                        if (idle != null) { idle.Dispose(); idle = null; }
                        try
                        {
                            if (process == null || process.HasExited)
                            {
                                CloseProcess();
                                MemoryBudget.PrepareWorkers();
                                process = Process.Start(new ProcessStartInfo(Piper,
                                    "-q -m \"" + Voice + "\" -f - --length_scale 1.000 --noise_scale 0 --noise_w 0 --sentence_silence 0.15") {
                                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Piper),
                                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
                                });
                                if (!MemoryBudget.AddWorker(process.Handle))
                                    throw new IOException("Windows could not apply the speech worker memory budget.");
                                process.StandardError.BaseStream.CopyToAsync(Stream.Null).ContinueWith(t => t.Exception.Handle(_ => true),
                                    TaskContinuationOptions.OnlyOnFaulted);
                            }
                            var active = process;
                            byte[] raw;
                            using (var deadline = new CancellationTokenSource(10000))
                            using (deadline.Token.Register(() => Stop(active)))
                            {
                                byte[] input = Encoding.UTF8.GetBytes(PiperLine(text) + "\n");
                                var pipe = active.StandardInput.BaseStream;
                                pipe.Write(input, 0, input.Length);
                                pipe.Flush();
                                raw = ReadFrame(active.StandardOutput.BaseStream);
                            }
                            Timer expiry = null;
                            expiry = new Timer(_ => {
                                lock (gate)
                                    if (idle == expiry) { CloseProcess(); idle.Dispose(); idle = null; }
                            }, null, 60000, Timeout.Infinite);
                            idle = expiry;
                            token.ThrowIfCancellationRequested();
                            return FinishPiper(raw, VoiceName, cue);
                        }
                        catch (Exception e)
                        {
                            CloseProcess();
                            token.ThrowIfCancellationRequested();
                            if (!(e is IOException || e is InvalidDataException || e is System.ComponentModel.Win32Exception ||
                                e is InvalidOperationException)) throw;
                        }
                    }
                    return Synthesize(text, 0, token, VoiceName, cue).GetAwaiter().GetResult();
                }, token);
            }

            internal static byte[] ReadFrame(Stream input)
            {
                // The bundled Windows Piper writes -f - via CRT text stdout.
                // Reverse LF expansion, including when CR/LF straddles two reads.
                byte[] block = new byte[16384], header = new byte[44], pcm = null;
                int pos = 0;
                bool cr = false;
                while (true)
                {
                    int count = input.Read(block, 0, block.Length);
                    if (count == 0) throw new EndOfStreamException();
                    for (int i = 0; i < count; i++)
                    {
                        byte value = block[i];
                        if (cr)
                        {
                            cr = false;
                            if (value != 10) { i--; value = 13; }
                        }
                        else if (value == 13) { cr = true; continue; }
                        if (pcm == null)
                        {
                            header[pos++] = value;
                            if (pos != header.Length) continue;
                            int n = BitConverter.ToInt32(header, 40);
                            if (n < 200 || n > 8000000 || n % 2 != 0 ||
                                BitConverter.ToInt32(header, 4) != 36+n || BitConverter.ToInt32(header, 16) != 16 ||
                                BitConverter.ToInt32(header, 20) != 65537 || BitConverter.ToInt32(header, 24) != PiperSampleRate ||
                                BitConverter.ToInt16(header, 34) != 16 || Encoding.ASCII.GetString(header, 0, 4) != "RIFF" ||
                                Encoding.ASCII.GetString(header, 8, 8) != "WAVEfmt " || Encoding.ASCII.GetString(header, 36, 4) != "data")
                                throw new InvalidDataException("Invalid Piper header");
                            pcm = new byte[n];
                            pos = 0;
                        }
                        else
                        {
                            pcm[pos++] = value;
                            if (pos == pcm.Length)
                            {
                                if (i+1 != count) throw new InvalidDataException("Unexpected Piper output");
                                return pcm;
                            }
                        }
                    }
                }
            }

            private void CloseProcess()
            {
                if (process == null) return;
                Stop(process);
                process.Dispose();
                process = null;
            }

            public void Dispose()
            {
                lock (gate)
                {
                    closed = true;
                    if (idle != null) { idle.Dispose(); idle = null; }
                    CloseProcess();
                }
            }
        }
    }
}
