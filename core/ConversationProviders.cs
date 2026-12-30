using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Hermes.Core
{
    internal enum ProviderMode { Off, Ollama, OpenRouterFree, OpenAi, Gemini }
    internal enum ProviderFailure { Disabled, NeedsConfiguration, Authentication, Budget, Unavailable, InvalidResponse, Timeout }

    internal sealed class ProviderException : Exception
    {
        internal readonly ProviderFailure Kind;

        internal ProviderException(ProviderFailure kind, string message) : base(message)
        {
            Kind = kind;
        }
    }

    internal sealed class ConversationMessage
    {
        internal readonly string Role;
        internal readonly string Text;

        // In-memory only. BuildMessages serialises role and text explicitly.
        internal readonly string LedgerScope;
        internal ConversationMessage(string role, string text, string ledgerScope = null)
        {
            LedgerScope = ledgerScope;
            Role = role;
            Text = text;
        }
    }

    internal sealed class ProviderReply
    {
        internal readonly string Text;
        internal readonly string Model;
        internal readonly int? InputTokens;
        internal readonly int? OutputTokens;
        internal readonly bool Truncated;
        internal readonly string LedgerScope;

        internal ProviderReply(string text, string model = null, int? inputTokens = null, int? outputTokens = null,
            bool truncated = false, string ledgerScope = null)
        {
            LedgerScope = ledgerScope;
            Text = text;
            Model = model;
            InputTokens = inputTokens;
            OutputTokens = outputTokens;
            Truncated = truncated;
        }
    }

    internal interface IConversationProvider
    {
        Task<ProviderReply> CompleteAsync(IList<ConversationMessage> messages, Action<string> chunk, CancellationToken token);
    }

    internal sealed class ProviderRequestBudget
    {
        private readonly object gate = new object();
        private int requests;
        private bool blocked;

        internal bool Reserve(int limit)
        {
            lock (gate)
            {
                if (blocked || requests >= limit)
                    return false;
                requests++;
                return true;
            }
        }

        internal int Remaining(int limit)
        {
            lock (gate)
                return blocked ? 0 : Math.Max(0, limit - requests);
        }

        internal void Suspend()
        {
            lock (gate)
                blocked = true;
        }
    }

    internal interface IProviderTransport
    {
        T Exchange<T>(Uri address, string json, string bearer, Func<Stream, T> read, CancellationToken token);
    }

    internal static class ProviderCatalog
    {
        internal const string OpenAiDefault = "gpt-4.1-mini";
        internal const string GeminiDefault = "gemini-4-hydrogen";
#if LEGACY_PROVIDER_TESTS
        internal const string OpenAiEndpoint = "https://api.openai.com/v1/chat/completions";
        internal const string GeminiEndpoint = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";
        internal const string OpenRouterEndpoint = "https://openrouter.ai/api/v1/chat/completions";

#endif
        internal static bool IsCloud(ProviderMode mode)
        {
            return mode == ProviderMode.OpenRouterFree || mode == ProviderMode.OpenAi || mode == ProviderMode.Gemini;
        }

        internal static string Name(ProviderMode mode)
        {
            switch (mode)
            {
                case ProviderMode.OpenAi: return "OpenAI API";
                case ProviderMode.Gemini: return "Gemini API";
                case ProviderMode.OpenRouterFree: return "OpenRouter free";
                case ProviderMode.Ollama: return "Ollama";
                default: return "Local only";
            }
        }

        internal static bool IsLocalModelName(string name)
        {
            return name != null && name.Length <= 80 &&
                Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9_.-]*(/[A-Za-z0-9][A-Za-z0-9_.-]*)?(:[A-Za-z0-9][A-Za-z0-9_.-]*)?\z") &&
                !Regex.IsMatch(name, @"(?:[:\-](?:cloud|local))(?:\z|[:/])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        internal static bool IsOpenRouterKey(string key)
        {
            return key != null && key.Length <= 512 &&
                Regex.IsMatch(key, @"\Ask-or-v1-[A-Za-z0-9._-]{16,}\z");
        }

        internal static bool IsModel(ProviderMode mode, string value)
        {
            if (mode == ProviderMode.Ollama)
                return ProviderCatalog.IsLocalModelName(value);
            if (mode != ProviderMode.OpenAi && mode != ProviderMode.Gemini)
                return false;
            return value != null && value.Length <= 100 &&
                Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z") &&
                (mode != ProviderMode.Gemini || value.StartsWith("gemini-", StringComparison.Ordinal));
        }

        internal static bool IsKey(ProviderMode mode, string key)
        {
            if (mode == ProviderMode.OpenRouterFree)
                return ProviderCatalog.IsOpenRouterKey(key);
            if (mode != ProviderMode.OpenAi && mode != ProviderMode.Gemini)
                return false;
            if (key == null || key.Length > 512 || !Regex.IsMatch(key, @"\A[A-Za-z0-9._-]{20,}\z"))
                return false;
            return mode == ProviderMode.OpenAi
                ? key.StartsWith("sk-", StringComparison.Ordinal) && !key.StartsWith("sk-or-", StringComparison.Ordinal)
                : !key.StartsWith("sk-", StringComparison.Ordinal);
        }
    }

    internal abstract class ConversationProtocol
    {
        protected const int MaximumReplyCharacters = 2400;
        protected const int MaximumInputCharacters = 4000;
        protected const int MaximumMessages = 11;
        protected const string SystemPrompt = RoninIdentity.Guidance;

        protected static object[] BuildMessages(IList<ConversationMessage> input)
        {
            if (input == null || input.Count == 0 || input.Count > MaximumMessages)
                throw new ProviderException(ProviderFailure.InvalidResponse, "This conversation exceeds the context limit.");
            var messages = new List<object> { new { role = "system", content = SystemPrompt } };
            int length = 0;
            foreach (var item in input)
            {
                if (item == null || (item.Role != "user" && item.Role != "assistant") ||
                    string.IsNullOrWhiteSpace(item.Text) || item.Text.Length > MaximumReplyCharacters ||
                    item.Text.Length > MaximumInputCharacters - length)
                    throw new ProviderException(ProviderFailure.InvalidResponse, "This conversation exceeds the context limit.");
                length += item.Text.Length;
                messages.Add(new { role = item.Role, content = item.Text });
            }
            if (input[input.Count - 1].Role != "user")
                throw new ProviderException(ProviderFailure.InvalidResponse, "This conversation has no current question.");
            return messages.ToArray();
        }

        protected static string CanonicalModelName(string name)
        {
            return name.IndexOf(':') < 0 ? name + ":latest" : name;
        }

        protected static bool VerifyLocalModel(Stream stream, string model, JavaScriptSerializer serializer, CancellationToken token)
        {
            SelectLocalModel(stream, new[] { model }, serializer, token);
            return true;
        }

        // Decide against one inventory snapshot before sending any conversation or file.
        protected static string SelectLocalModel(Stream stream, string[] priorities, JavaScriptSerializer serializer, CancellationToken token)
        {
            using (var reader = CreateReader(stream))
            {
                var remaining = 262144;
                var json = new StringBuilder();
                string line;
                while ((line = ReadLine(reader, ref remaining, 262144, token)) != null)
                    json.AppendLine(line);
                var list = Decode(serializer, json.ToString());
                var models = Value(list, "models") as object[];
                if (models == null)
                    throw Invalid();
                var local = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var remote = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in models)
                {
                    token.ThrowIfCancellationRequested();
                    var entry = item as IDictionary<string, object>;
                    if (entry == null) continue;
                    var name = Value(entry, "model") as string ?? Value(entry, "name") as string;
                    if (String.IsNullOrWhiteSpace(name)) continue;
                    bool external = HasValue(entry, "remote_host") || HasValue(entry, "remote_model");
                    (external ? remote : local).Add(CanonicalModelName(name));
                }
                foreach (string model in priorities)
                    if (local.Contains(model) && !remote.Contains(model)) return model;
                if (priorities.Length == 1 && remote.Contains(priorities[0]))
                    throw new ProviderException(ProviderFailure.NeedsConfiguration, "The selected Ollama model uses a remote host.");
                throw new ProviderException(ProviderFailure.NeedsConfiguration, priorities.Length == 1 ?
                    "Ollama is running, but " + priorities[0] + " is missing on this PC. Local commands still work." :
                    "I couldn't find a compatible local model. Check Ollama on this PC. Local commands still work.");
            }
        }

        protected static ProviderReply ReadOllama(Stream stream, string expectedModel, JavaScriptSerializer serializer,
            Action<string> chunk, CancellationToken token, bool oneSentence = false)
        {
            var text = new StringBuilder();
            int sent=0, boundary=-1;
            int remaining = 524288;
            using (var reader = CreateReader(stream))
            {
                string line;
                while ((line = ReadLine(reader, ref remaining, 32768, token)) != null)
                {
                    if (line.Length == 0)
                        continue;
                    var frame = Decode(serializer, line);
                    if (HasValue(frame, "error"))
                        throw new ProviderException(ProviderFailure.Unavailable, "The local Ollama model could not finish this reply.");
                    if (HasValue(frame, "remote_host") || HasValue(frame, "remote_model"))
                        throw Invalid();
                    var frameModel = Value(frame, "model") as string;
                    if (frameModel != null && !string.Equals(frameModel, expectedModel, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(frameModel, expectedModel + ":local", StringComparison.OrdinalIgnoreCase))
                        throw Invalid();
                    var done = Value(frame, "done") as bool?;
                    if (!done.HasValue)
                        throw Invalid();
                    var message = Value(frame, "message") as IDictionary<string, object>;
                    if (message != null)
                    {
                        if (RejectToolProposal(message))
                            throw Invalid();
                        Append(text, value: Value(message, "content"), chunk: oneSentence ? null : chunk, token: token);
                        if (oneSentence && boundary<0)
                        {
                            // Hold only trailing space. A full stop can be part of
                            // a decimal, so wait for a word beyond the boundary.
                            // Validate all remaining frames, including tool flags.
                            string current=text.ToString();
                            boundary=DialogueGuidance.SentenceLength(current);
                            int show=boundary<0 ? current.TrimEnd().Length : boundary;
                            if (chunk!=null && show>sent) chunk(current.Substring(sent,show-sent));
                            sent=show;
                        }
                    }
                    else if (!done.Value)
                        throw Invalid();
                    if (!done.Value)
                        continue;
                    string finish = Value(frame, "done_reason") as string;
                    if (oneSentence) text.Length=boundary<0 ? text.ToString().TrimEnd().Length : boundary;
                    return Finish(text, expectedModel, TokenCount(frame, "prompt_eval_count"), TokenCount(frame, "eval_count"),
                        boundary<0 && finish == "length", token);
                }
            }
            throw Disconnected();
        }

        protected static bool RejectToolProposal(IDictionary<string, object> message)
        {
            return HasValue(message, "tool_calls") || HasValue(message, "function_call") ||
                HasValue(message, "tool_call") || HasValue(message, "tool_use");
        }

        protected static bool HasValue(IDictionary<string, object> item, string key)
        {
            var value = Value(item, key);
            var list = value as object[];
            var text = value as string;
            return value != null && (list == null || list.Length > 0) && (text == null || text.Length > 0);
        }

        protected static object Value(IDictionary<string, object> item, string key)
        {
            object value;
            return item.TryGetValue(key, out value) ? value : null;
        }

        protected static int? TokenCount(IDictionary<string, object> item, string key)
        {
            var number = Value(item, key) as int?;
            return number.HasValue && number.Value >= 0 ? number : null;
        }

        protected static bool IsZeroCost(object cost)
        {
            return cost is int && (int)cost == 0 || cost is long && (long)cost == 0 ||
                cost is decimal && (decimal)cost == 0 || cost is double && (double)cost == 0;
        }

        protected static void Append(StringBuilder text, object value, Action<string> chunk, CancellationToken token)
        {
            if (value == null)
                return;
            var content = value as string;
            if (content == null)
                throw Invalid();
            if (content.Length == 0)
                return;
            var plain = new string(content.Where(c => !char.IsControl(c) || c == '\n' || c == '\r' || c == '\t').ToArray());
            if (plain.Length == 0)
                return;
            token.ThrowIfCancellationRequested();
            if (plain.Length > MaximumReplyCharacters - text.Length)
                throw new ProviderException(ProviderFailure.InvalidResponse, "The provider reply exceeded the text limit.");
            text.Append(plain);
            if (chunk != null)
                chunk(plain);
        }

        protected static ProviderReply Finish(StringBuilder text, string model, int? inputTokens, int? outputTokens, bool truncated,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string reply = text.ToString();
            if (string.IsNullOrWhiteSpace(reply))
                throw Invalid();
            return new ProviderReply(reply, model, inputTokens, outputTokens, truncated);
        }

        protected static StreamReader CreateReader(Stream stream)
        {
            return new StreamReader(stream, new UTF8Encoding(false, true), false, 4096, true);
        }

        protected static string ReadLine(StreamReader reader, ref int remaining, int lineLimit, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var line = new StringBuilder();
            for (int c = reader.Read(); c != -1; c = reader.Read())
            {
                if (--remaining < 0)
                    throw Invalid();
                if (c == '\n')
                    return line.ToString().TrimEnd('\r');
                if (line.Length == lineLimit)
                    throw Invalid();
                line.Append((char)c);
            }
            return line.Length == 0 ? null : line.ToString().TrimEnd('\r');
        }

        protected static IDictionary<string, object> Decode(JavaScriptSerializer serializer, string line)
        {
            try
            {
                var value = serializer.DeserializeObject(line) as IDictionary<string, object>;
                if (value != null)
                    return value;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            throw Invalid();
        }

        protected static ProviderException Invalid()
        {
            return new ProviderException(ProviderFailure.InvalidResponse, "The conversation provider sent an invalid or unsupported reply.");
        }

        protected static ProviderException Disconnected()
        {
            return new ProviderException(ProviderFailure.Unavailable, "The conversation provider disconnected before finishing the reply.");
        }
    }

#if LEGACY_PROVIDER_TESTS
    internal sealed class StreamingConversationProvider : ConversationProtocol, IConversationProvider
    {
        private static readonly Uri OllamaTags = new Uri("http://127.0.0.1:11434/api/tags");
        private static readonly Uri OllamaChat = new Uri("http://127.0.0.1:11434/api/chat");
        private static readonly Uri OpenRouterChat = new Uri(ProviderCatalog.OpenRouterEndpoint);
        private static readonly Uri OpenAiChat = new Uri(ProviderCatalog.OpenAiEndpoint);
        private static readonly Uri GeminiChat = new Uri(ProviderCatalog.GeminiEndpoint);
        private static readonly ProviderRequestBudget ProcessFreeBudget = new ProviderRequestBudget();
        private static readonly ProviderRequestBudget ProcessOpenAiBudget = new ProviderRequestBudget();
        private static readonly ProviderRequestBudget ProcessGeminiBudget = new ProviderRequestBudget();

        private readonly ProviderMode mode;
        private readonly string selectedModel;
        private readonly int requestLimit;
        private readonly Func<string> readCredential;
        private readonly IProviderTransport transport;
        private readonly ProviderRequestBudget budget;
        private readonly TimeSpan timeout;

        internal StreamingConversationProvider(ProviderMode mode, string model, int requestLimit, Func<string> readCredential)
            : this(mode, model, requestLimit, readCredential, new ProviderHttpTransport(),
                mode == ProviderMode.OpenAi ? ProcessOpenAiBudget : mode == ProviderMode.Gemini ? ProcessGeminiBudget : ProcessFreeBudget,
                TimeSpan.FromSeconds(mode == ProviderMode.Ollama ? 45 : 30))
        {
        }

        internal StreamingConversationProvider(ProviderMode mode, string model, int requestLimit, Func<string> readCredential,
            IProviderTransport transport, ProviderRequestBudget budget, TimeSpan timeout)
        {
            this.mode = mode;
            selectedModel = (model ?? "").Trim();
            this.requestLimit = Math.Min(50, Math.Max(0, requestLimit));
            this.readCredential = readCredential;
            this.transport = transport;
            this.budget = budget;
            this.timeout = timeout;
        }

        internal int RemainingRequests { get { return budget.Remaining(requestLimit); } }



        public Task<ProviderReply> CompleteAsync(IList<ConversationMessage> messages, Action<string> chunk, CancellationToken token)
        {
            return Task.Run(() => Complete(messages, chunk, token), token);
        }

        private ProviderReply Complete(IList<ConversationMessage> input, Action<string> chunk, CancellationToken caller)
        {
            if (mode != ProviderMode.Ollama && !ProviderCatalog.IsCloud(mode))
                throw new ProviderException(ProviderFailure.Disabled, "Choose an AI provider in Assistant settings for general questions.");

            caller.ThrowIfCancellationRequested();
            var messages = BuildMessages(input);
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(caller))
            {
                lifetime.CancelAfter(timeout);
                var token = lifetime.Token;
                var serializer = new JavaScriptSerializer { MaxJsonLength = 262144, RecursionLimit = 20 };
                try
                {
                    if (mode == ProviderMode.Ollama)
                    {
                        if (!ProviderCatalog.IsLocalModelName(selectedModel))
                            throw new ProviderException(ProviderFailure.NeedsConfiguration, "Enter the name of an installed local Ollama model.");
                        var canonicalName = CanonicalModelName(selectedModel);
                        transport.Exchange(OllamaTags, null, null,
                            stream => VerifyLocalModel(stream, canonicalName, serializer, token), token);
                        token.ThrowIfCancellationRequested();
                        var request = new
                        {
                            model = canonicalName + ":local",
                            messages,
                            stream = true,
                            keep_alive = 0,
                            options = new { num_predict = 384, num_ctx = 2048 }
                        };
                        return transport.Exchange(OllamaChat, serializer.Serialize(request), null,
                            stream => ReadOllama(stream, canonicalName, serializer, chunk, token), token);
                    }

                    if (mode != ProviderMode.OpenRouterFree && !ProviderCatalog.IsModel(mode, selectedModel))
                        throw new ProviderException(ProviderFailure.NeedsConfiguration, "Enter a valid model for " + ProviderCatalog.Name(mode) + " in Assistant settings.");
                    var key = ReadKey();
                    token.ThrowIfCancellationRequested();
                    if (!budget.Reserve(requestLimit))
                        throw new ProviderException(ProviderFailure.Budget, "The session request limit for " + ProviderCatalog.Name(mode) + " has been reached.");
                    if (mode != ProviderMode.OpenRouterFree)
                    {
                        var request = new Dictionary<string, object>
                        {
                            { "model", selectedModel }, { "messages", messages }, { "stream", true },
                            { "stream_options", new { include_usage = true } },
                            { mode == ProviderMode.OpenAi ? "max_completion_tokens" : "max_tokens", 512 }
                        };
                        if (mode == ProviderMode.Gemini)
                            request.Add("reasoning_effort", "low");
                        return transport.Exchange(mode == ProviderMode.OpenAi ? OpenAiChat : GeminiChat,
                            serializer.Serialize(request), key, stream => ReadChatStream(stream, serializer, chunk, token), token);
                    }
                    var freeRequest = new
                    {
                        model = "openrouter/free",
                        messages,
                        stream = true,
                        max_tokens = 384,
                        stream_options = new { include_usage = true },
                        provider = new
                        {
                            data_collection = "deny",
                            max_price = new { prompt = 0, completion = 0, request = 0 },
                            zdr = true
                        }
                    };
                    return transport.Exchange(OpenRouterChat, serializer.Serialize(freeRequest), key,
                        stream => ReadChatStream(stream, serializer, chunk, token), token);
                }
                catch (Exception error)
                {
                    var httpError = error as WebException;
                    if (httpError != null && token.IsCancellationRequested && httpError.Response != null)
                        httpError.Response.Dispose();
                    caller.ThrowIfCancellationRequested();
                    if (token.IsCancellationRequested)
                        throw new ProviderException(ProviderFailure.Timeout, "The conversation provider took too long to reply.");
                    var providerError = error as ProviderException;
                    if (providerError != null)
                        throw;
                    if (httpError != null)
                        throw HttpFailure(httpError);
                    if (error is DecoderFallbackException)
                        throw Invalid();
                    if (error is IOException)
                        throw new ProviderException(ProviderFailure.Unavailable, "The conversation provider disconnected.");
                    throw;
                }
            }
        }

        private string ReadKey()
        {
            string key;
            try
            {
                key = readCredential == null ? null : readCredential();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                throw new ProviderException(ProviderFailure.NeedsConfiguration, "The Windows credential vault is unavailable.");
            }
            if (!ProviderCatalog.IsKey(mode, key))
                throw new ProviderException(ProviderFailure.NeedsConfiguration, "Save a " + ProviderCatalog.Name(mode) + " key in Assistant settings.");
            return key;
        }

        private ProviderReply ReadChatStream(Stream stream, JavaScriptSerializer serializer, Action<string> chunk, CancellationToken token)
        {
            bool freeOnly = mode == ProviderMode.OpenRouterFree;
            string model = null;
            string finish = null;
            int? inputTokens = null;
            int? outputTokens = null;
            var text = new StringBuilder();
            var data = new StringBuilder();
            int remaining = 524288;
            using (var reader = CreateReader(stream))
            {
                string line;
                while ((line = ReadLine(reader, ref remaining, 32768, token)) != null)
                {
                    if (line.StartsWith("data:", StringComparison.Ordinal))
                    {
                        if (line.Length + data.Length >= 32768)
                            throw Invalid();
                        if (data.Length != 0)
                            data.Append('\n');
                        data.Append(line.Substring(line.Length > 5 && line[5] == ' ' ? 6 : 5));
                        continue;
                    }
                    if (line.Length != 0 || data.Length == 0)
                        continue;
                    string payload = data.ToString();
                    data.Clear();
                    if (payload == "[DONE]")
                    {
                        if (finish != "stop" && finish != "length")
                            throw Invalid();
                        return Finish(text, model ?? (freeOnly ? "openrouter/free" : selectedModel), inputTokens, outputTokens, finish == "length", token);
                    }
                    var frame = Decode(serializer, payload);
                    if (HasValue(frame, "error"))
                        throw new ProviderException(ProviderFailure.Unavailable, ProviderCatalog.Name(mode) + " could not finish this reply.");
                    var frameModel = Value(frame, "model") as string;
                    if (!string.IsNullOrEmpty(frameModel))
                    {
                        if (frameModel.Length > 160 || frameModel.Any(char.IsControl))
                            throw Invalid();
                        if (freeOnly && frameModel != "openrouter/free" && !frameModel.EndsWith(":free", StringComparison.Ordinal))
                        {
                            budget.Suspend();
                            throw Invalid();
                        }
                        if (!freeOnly || frameModel != "openrouter/free")
                            model = frameModel;
                    }
                    var usage = Value(frame, "usage") as IDictionary<string, object>;
                    if (usage != null)
                    {
                        var cost = Value(usage, "cost");
                        if (freeOnly && cost != null && !IsZeroCost(cost))
                        {
                            budget.Suspend();
                            throw new ProviderException(ProviderFailure.Budget, "Unexpected OpenRouter cost. Free requests are suspended for this session.");
                        }
                        inputTokens = TokenCount(usage, "prompt_tokens") ?? inputTokens;
                        outputTokens = TokenCount(usage, "completion_tokens") ?? outputTokens;
                    }
                    var choices = Value(frame, "choices") as object[];
                    if (choices == null || choices.Length > 1)
                        throw Invalid();
                    if (choices.Length == 0)
                        continue;
                    var choice = choices[0] as IDictionary<string, object>;
                    if (choice == null)
                        throw Invalid();
                    var nextFinish = Value(choice, "finish_reason") as string;
                    if (nextFinish != null)
                    {
                        if (nextFinish != "stop" && nextFinish != "length")
                            throw Invalid();
                        finish = nextFinish;
                    }
                    var delta = Value(choice, "delta") as IDictionary<string, object>;
                    if (delta == null || RejectToolProposal(delta) || RejectToolProposal(choice))
                        throw Invalid();
                    Append(text, Value(delta, "content"), chunk, token);
                }
            }
            throw Disconnected();
        }

        private ProviderException HttpFailure(WebException error)
        {
            using (var response = error.Response as HttpWebResponse)
            {
                int status = response == null ? 0 : (int)response.StatusCode;
                if (error.Status == WebExceptionStatus.Timeout)
                    return new ProviderException(ProviderFailure.Timeout, "The conversation provider took too long to reply.");
                if (mode == ProviderMode.OpenRouterFree)
                {
                    if (status == 401 || status == 403)
                        return new ProviderException(ProviderFailure.Authentication, "OpenRouter rejected the saved key or its access.");
                    if (status == 402)
                    {
                        budget.Suspend();
                        return new ProviderException(ProviderFailure.Budget, "OpenRouter refused the free request. Requests are suspended for this session.");
                    }
                    if (status == 429)
                        return new ProviderException(ProviderFailure.Budget, "OpenRouter's free quota is busy or exhausted.");
                    return new ProviderException(ProviderFailure.Unavailable, "The OpenRouter free route is unavailable.");
                }
                if (ProviderCatalog.IsCloud(mode))
                {
                    string name = ProviderCatalog.Name(mode);
                    if (status == 401 || status == 403)
                        return new ProviderException(ProviderFailure.Authentication, name + " rejected the key or project access. Check Assistant settings.");
                    if (status == 402 || status == 429)
                        return new ProviderException(ProviderFailure.Budget, name + " refused the request due to quota or billing. Check the provider account.");
                    if (status == 400 || status == 404)
                        return new ProviderException(ProviderFailure.NeedsConfiguration, name + " rejected this model or request. Check the model in Assistant settings.");
                    return new ProviderException(ProviderFailure.Unavailable, name + " is unavailable. You can retry or select a different provider in Assistant settings.");
                }
                return new ProviderException(ProviderFailure.Unavailable, RoninIdentity.Display + " could not reach Ollama on this PC. Open Ollama and retry, or choose a different provider in Assistant settings.");
            }
        }

    }

#endif

    internal sealed class ProviderHttpTransport : IProviderTransport
    {
        public T Exchange<T>(Uri address, string json, string bearer, Func<Stream, T> read, CancellationToken token)
        {
            var target = address.AbsoluteUri;
            bool approved = ((target == "http://127.0.0.1:11434/api/tags" ||
                target == "http://127.0.0.1:11434/api/ps") && json == null && bearer == null) ||
                (target == "http://127.0.0.1:11434/api/show" && json != null && json.Length < 128 && bearer == null) ||
                (target == "http://127.0.0.1:11434/api/chat" && json != null && bearer == null);
#if LEGACY_PROVIDER_TESTS
            approved = approved ||
                (target == ProviderCatalog.OpenRouterEndpoint && json != null && ProviderCatalog.IsKey(ProviderMode.OpenRouterFree, bearer)) ||
                (target == ProviderCatalog.OpenAiEndpoint && json != null && ProviderCatalog.IsKey(ProviderMode.OpenAi, bearer)) ||
                (target == ProviderCatalog.GeminiEndpoint && json != null && ProviderCatalog.IsKey(ProviderMode.Gemini, bearer));
#endif
            if (!approved)
                throw new ProviderException(ProviderFailure.NeedsConfiguration, "This conversation endpoint is outside the provider policy.");
            var request = (HttpWebRequest)WebRequest.Create(address);
            request.Method = json == null ? "GET" : "POST";
            request.Proxy = null;
            request.AllowAutoRedirect = false;
            request.UseDefaultCredentials = false;
            request.KeepAlive = false;
            request.Timeout = bearer == null ? 115000 : 40000;
            request.ReadWriteTimeout = bearer == null ? 115000 : 20000;
            if (bearer != null)
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearer;
            using (token.Register(request.Abort))
            {
                token.ThrowIfCancellationRequested();
                if (json != null)
                {
                    var body = Encoding.UTF8.GetBytes(json);
                    request.ContentType = "application/json";
                    request.ContentLength = body.Length;
                    using (var output = request.GetRequestStream())
                        output.Write(body, 0, body.Length);
                }
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new ProviderException(ProviderFailure.Unavailable, "The provider returned an unexpected HTTP response.");
                    using (var responseBody = response.GetResponseStream())
                        return read(responseBody);
                }
            }
        }
    }
}
