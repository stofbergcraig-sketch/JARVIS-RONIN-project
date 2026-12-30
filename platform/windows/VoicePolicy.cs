namespace Hermes.Platform
{
    // The desktop owns one active profile. Audio workers only read the published options.
    internal static class VoicePolicy
    {
        // Private desktop reviews opt in to a stricter, file-only profile.
        // Both markers are process-local. Neither grants device access.
        internal static readonly bool PrivateReview =
            System.Environment.GetEnvironmentVariable("HERMES_TEST_PRIVATE_DESKTOP") == "1";
        internal static readonly bool Isolated = PrivateReview &&
            System.Environment.GetEnvironmentVariable("RONIN_SILENT_REVIEW") == "1";

        // A separate desktop does not isolate sound devices. Even a legacy
        // fixture without the stricter UI marker must never acquire one.
        internal static void RequireLiveAudio()
        {
            if (PrivateReview)
                throw new System.InvalidOperationException("Live audio is disabled during private checks.");
        }
        internal static volatile bool ShortWake = true;
        internal static volatile bool StrictWake;
        internal static volatile bool Patient;
        internal static volatile bool NeutralAddress;
        internal static volatile bool AdaptiveSpeech;
    }
}
