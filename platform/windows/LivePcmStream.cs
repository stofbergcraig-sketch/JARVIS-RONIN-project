using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;

namespace Hermes.Platform
{
    // Bounded producer/consumer stream used by the Windows speech engine for live 16 kHz PCM.
    internal sealed class LivePcmStream : Stream
    {
        private readonly BlockingCollection<byte[]> frames = new BlockingCollection<byte[]>(48);
        private readonly CancellationToken stop;
        private byte[] current;
        private int offset;
        private long bytesRead;

        internal LivePcmStream(CancellationToken stop) { this.stop = stop; }

        internal bool Offer(byte[] frame)
        {
            return stop.IsCancellationRequested || frames.TryAdd(frame);
        }

        public override int Read(byte[] buffer, int start, int count)
        {
            int total = 0;
            try
            {
                while (total < count)
                {
                    if (current == null || offset == current.Length)
                    {
                        current = frames.Take(stop);
                        offset = 0;
                    }
                    int copied = Math.Min(count - total, current.Length - offset);
                    Buffer.BlockCopy(current, offset, buffer, start + total, copied);
                    offset += copied;
                    total += copied;
                }
            }
            catch (OperationCanceledException) { }
            bytesRead += total;
            return total;
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        // System.Speech uses a negative length for a stream without a known endpoint.
        public override long Length { get { return -1; } }
        public override long Position { get { return bytesRead; } set { Seek(value, SeekOrigin.Begin); } }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin)
        {
            if ((origin == SeekOrigin.Current && offset == 0) || (origin == SeekOrigin.Begin && offset == bytesRead))
                return bytesRead;
            throw new NotSupportedException();
        }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int start, int count) { throw new NotSupportedException(); }
    }
}
