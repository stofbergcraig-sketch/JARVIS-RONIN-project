using System;

namespace Hermes.Core
{
    // Per-process rollout switches. These can restrict a route, never authorise
    // a tool, bypass confirmation or change a user's saved model.
    internal static class OptionalAdapters
    {
        internal static bool Agent { get { return Enabled("HERMES_ENABLE_LOCAL_AGENT"); } }
        internal static bool ExternalDictation { get { return Enabled("HERMES_ENABLE_EXTERNAL_DICTATION"); } }

        internal static bool PlanningAllowed(bool preference)
        {
            return Agent || (preference && Environment.GetEnvironmentVariable("HERMES_DISABLE_ADAPTERS") != "1"
                && Environment.GetEnvironmentVariable("HERMES_ENABLE_LOCAL_AGENT") == null);
        }

        private static bool Enabled(string variable)
        {
            return Environment.GetEnvironmentVariable("HERMES_DISABLE_ADAPTERS") != "1" &&
                   Environment.GetEnvironmentVariable(variable) == "1";
        }
    }
}
