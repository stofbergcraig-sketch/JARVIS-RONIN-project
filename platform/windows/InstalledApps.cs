using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace Hermes.Platform
{
    internal sealed class InstalledApp
    {
        internal readonly string Name, Target;
        internal InstalledApp(string name, string target) { Name = name; Target = target; }
        public override string ToString() { return Name; }
    }

    internal static class InstalledApps
    {
        private static readonly Regex PackageId = new Regex(
            @"\A[A-Za-z0-9][A-Za-z0-9.-]{2,49}_[a-z0-9]{13}![A-Za-z0-9][A-Za-z0-9.-]{0,63}\z",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        internal static bool IsPackage(string target) { return target != null && PackageId.IsMatch(target); }

        internal static string NameKey(string name)
        {
            return Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]", "");
        }

        internal static string FindByName(IEnumerable<InstalledApp> apps, string name)
        {
            var key = NameKey(name);
            var matches = apps.Where(app => NameKey(app.Name) == key).Select(app => app.Target)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }

        internal static IList<InstalledApp> Read(CancellationToken token)
        {
            var apps = new List<InstalledApp>();
            object shell = null, folder = null, items = null;
            try
            {
                token.ThrowIfCancellationRequested();
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
                folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
                if (folder == null) return apps;
                items = ((dynamic)folder).Items();
                int count = Math.Min((int)((dynamic)items).Count, 1500);
                for (int index = 0; index < count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    object item = null;
                    try
                    {
                        item = ((dynamic)items).Item(index);
                        if (item == null) continue;
                        string name = ((dynamic)item).Name as string;
                        string path = ((dynamic)item).Path as string;
                        if (string.IsNullOrWhiteSpace(name) || name.Length > 160 || name.Any(char.IsControl)) continue;
                        if (!IsPackage(path))
                        {
                            // An executable name alone cannot reproduce an argument-dependent shortcut.
                            string arguments = ((dynamic)item).ExtendedProperty("System.Link.Arguments") as string;
                            if (!string.IsNullOrWhiteSpace(arguments)) continue;
                            path = ((dynamic)item).ExtendedProperty("System.Link.TargetParsingPath") as string;
                            if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path) ||
                                !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                            path = WindowsLocalTools.ValidateTarget(Hermes.Core.Capability.App, path);
                        }
                        apps.Add(new InstalledApp(name, path));
                    }
                    catch (COMException) { }
                    catch (ArgumentException) { }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                    finally { Release(item); }
                }
            }
            catch (COMException) { }
            finally { Release(items); Release(folder); Release(shell); }
            return apps.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static void Release(object item)
        {
            if (item != null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
        }
    }
}
