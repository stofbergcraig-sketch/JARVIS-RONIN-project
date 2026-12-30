using System;
using System.IO;
using System.Security.Cryptography;
using Hermes.Core;

namespace Hermes.Platform
{
    // Generated on the authorised training host. Never synthesise a replacement
    // at launch, read the private model files here or overwrite a user's clip.
    internal static class OpeningAudio
    {
        private static readonly string[] Names = { "ronin-opening-v2.wav", "ronin-opening-neutral-v2.wav", "ronin-attentive-v2.wav",
            "ronin-workshop-v2.wav", "ronin-workshop-neutral-v2.wav", "ronin-wake-v2.wav" };
        private static readonly string[] Digests = {
            "PRIVATE_VOICE_NOT_DISTRIBUTED",
            "PRIVATE_VOICE_NOT_DISTRIBUTED",
            "PRIVATE_VOICE_NOT_DISTRIBUTED",
            "PRIVATE_VOICE_NOT_DISTRIBUTED",
            "PRIVATE_VOICE_NOT_DISTRIBUTED",
            "PRIVATE_VOICE_NOT_DISTRIBUTED"
        };

        internal static bool Matches(byte[] audio, int index)
        {
            if (audio == null || index < 0 || index >= Digests.Length) return false;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(audio)).Replace("-","") == Digests[index];
        }

        internal static byte[] YesCue() { return OptionalCue(5); }

        internal static RecordedVoice Load(bool neutral)
        {
            return Verified(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"speech"), neutral ? 1 : 0);
        }

        internal static byte[] NeutralCue() { return OptionalCue(2); }

        internal static string WorkshopLine
        {
            get { return VoicePolicy.NeutralAddress ? RoninIdentity.NeutralWorkshop : RoninIdentity.Workshop; }
        }

        // These are complete, versioned utterances from the pinned HERMES converter.
        // Never substitute a clip for a longer reply, edit, or another address.
        internal static byte[] WorkshopCue(string line)
        {
            if (line == RoninIdentity.Workshop && !VoicePolicy.NeutralAddress) return OptionalCue(3);
            if (line == RoninIdentity.NeutralWorkshop) return OptionalCue(4);
            return null;
        }

        private static byte[] OptionalCue(int index)
        {
            try
            {
                var clip = Verified(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"speech"),index);
                return clip == null ? null : clip.Bytes;
            }
            catch (IOException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal static RecordedVoice Verified(string directory, int index)
        {
            var path = Path.Combine(directory,Names[index]);
            if (!File.Exists(path)) return null;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked voice files are unsupported.");
            var clip = RecordedVoice.Read(path);
            if (!Matches(clip.Bytes,index))
                throw new InvalidDataException("The trained voice file failed its integrity check.");
            return clip;
        }
    }
}
