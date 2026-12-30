using System;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // This boundary accepts a public subject, never a file, URI, pasted block
    // or inferred local context. Only the explicit research router invokes it.
    internal static class PublicQuery
    {
        private static readonly Regex Excluded = new Regex(
            @"[\p{C}\\/@=<>:|#%]|\b(?:my|our|passwords?|passphrases?|passcodes?|pins?|otp|2fa|mfa|api[ _-]?keys?|clipboard|attachments?|this (?:file|document|design|assembly|product|image|picture|screen|photo)|the cad demo|private (?:notes?|messages?|keys?|files?)|(?:access|refresh) tokens?|tokens?|secrets?|login details|account details|ssh|card number|email address|home address)\b|\d{7,}|(?:\d[ -]?){10,}|[a-z0-9_-]{28,}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static bool Safe(string text)
        {
            return !String.IsNullOrWhiteSpace(text) && text.Length>=2 && text.Length<=120 &&
                text==text.Trim() && !Excluded.IsMatch(text);
        }
    }
}
