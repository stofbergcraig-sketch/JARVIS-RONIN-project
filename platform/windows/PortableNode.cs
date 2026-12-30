using System;
using System.IO;
using System.Linq;

namespace Hermes.Platform
{
    // No PATH or package manager lookup. Each consumer locks the exact file
    // and checks this digest before launching its own restricted child.
    internal static class PortableNode
    {
        internal const string Package="node-v24.24.0";
        internal const string TrustedHash="48D1892809AC34D21AED7B21B3FBF6D6A4273B34A6637215E02F2D8FCEFCB38E";
        internal static string Find()
        {
            if(Environment.GetEnvironmentVariable("HERMES_DISABLE_ADAPTERS")=="1")return null;
            return EngineeringWorker.ToolRoots().Select(folder=>Path.Combine(folder,Package,"node.exe")).FirstOrDefault(File.Exists);
        }
    }
}
