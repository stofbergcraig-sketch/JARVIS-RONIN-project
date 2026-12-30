using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Core
{
    internal sealed class ImageConversation
    {
        private readonly object gate = new object();
        private IImageConversationProvider provider;

        internal void ConfigureLocalVision(GemmaConversationProvider local)
        {
            lock (gate)
            {
                provider = local ?? new GemmaConversationProvider(automatic:true);
                recent.Clear();
            }
        }
        private readonly Queue<ConversationMessage> recent = new Queue<ConversationMessage>();
        private byte[] current;

        internal ImageConversation(IImageConversationProvider provider = null)
        {
            this.provider = provider ?? new GemmaConversationProvider(automatic:true);
        }

        internal bool HasImage { get { lock (gate) return current != null; } }

        internal byte[] CopyForSave()
        {
            lock (gate) return current == null ? null : (byte[])current.Clone();
        }

        internal void Set(byte[] image)
        {
            if (image == null || image.Length == 0 || image.Length > GemmaConversationProvider.MaxImageBytes)
                throw new ArgumentOutOfRangeException("image");
            lock (gate)
            {
                current = (byte[])image.Clone();
                recent.Clear();
            }
        }

        internal void Clear()
        {
            lock (gate)
            {
                current = null;
                recent.Clear();
            }
        }

        internal async Task<TurnResult> ReplyAsync(CommandRequest request, Action<string> stream, CancellationToken token)
        {
            List<ConversationMessage> messages;
            byte[] image;
            IImageConversationProvider selected;
            lock (gate)
            {
                image = current;
                selected = provider;
                if (image == null) return null;
                messages = new List<ConversationMessage>(recent);
            }
            messages.Add(new ConversationMessage("user", request.Text));
            try
            {
                var response = await selected.CompleteImageAsync(messages, image, stream, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (response == null || string.IsNullOrWhiteSpace(response.Text))
                    return new TurnResult(request.Id, TurnState.Unavailable, "The local model did not return an image answer.", visualContext: true);
                lock (gate)
                {
                    if (!ReferenceEquals(image, current) || !ReferenceEquals(provider, selected))
                        return new TurnResult(request.Id, TurnState.Stopped, "That image was cleared or replaced.", visualContext: true);
                    recent.Enqueue(new ConversationMessage("user", Clip(request.Text, 240)));
                    recent.Enqueue(new ConversationMessage("assistant", Clip(response.Text, 700)));
                    while (recent.Count > 4) recent.Dequeue();
                }
                return new TurnResult(request.Id, TurnState.Complete, response.Text, providerContext: true,
                    providerDetails: response, visualContext: true);
            }
            catch (ProviderException error)
            {
                return new TurnResult(request.Id, TurnState.Unavailable, error.Message, visualContext: true);
            }
        }

        private static string Clip(string text, int bound) { return text.Length > bound ? text.Substring(0, bound) : text; }
    }
}
