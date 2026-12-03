// Which servers and designers a configuration change restarts, without Visual Studio (the
// tests compile this file with no Visual Studio reference).
using System;
using System.Collections.Generic;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class RestartPlan
    {
        /// <summary>
        ///  The servers to restart, each with what to start it with: those started
        ///  with other options than the wanted ones, whichever differs (the configuration, the MCP tools, the log level,
        ///  the log file). An option no server was started with (the start timeout, the grid) restarts nothing.
        ///  <paramref name="servers"/> are the servers running or still starting (<see cref="ServerManager.Started"/>);
        ///  the wanted options are asked for one server at a time, as the result is read.
        /// </summary>
        public static IEnumerable<KeyValuePair<string, StartOptions>> Servers(IEnumerable<KeyValuePair<string, StartOptions>> servers, Func<string, StartOptions> wanted)
        {
            foreach (KeyValuePair<string, StartOptions> server in servers)
            {
                StartOptions options = wanted(server.Key);
                if (!options.Equals(server.Value))
                {
                    yield return new KeyValuePair<string, StartOptions>(server.Key, options);
                }
            }
        }

        /// <summary>Why a server restarts: what differs between what it started with and what is wanted, as a sentence's start.</summary>
        public static string Reason(StartOptions started, StartOptions wanted)
        {
            List<string> reasons = new List<string>();
            if (!string.Equals(started.Configuration, wanted.Configuration, StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add($"the active configuration is now {wanted.Configuration}");
            }

            if (started.Mcp != wanted.Mcp)
            {
                reasons.Add($"the MCP tools are now {(wanted.Mcp ? "served" : "not served")}");
            }

            if (started.LogLevel != wanted.LogLevel)
            {
                reasons.Add($"the log level is now {wanted.LogLevel}");
            }

            if (!string.Equals(started.LogFile, wanted.LogFile, StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add(wanted.LogFile == null ? "there is no log file now" : $"the log file is now {wanted.LogFile}");
            }

            string reason = reasons.Count == 0 ? "nothing changed" : string.Join(", ", reasons);
            return char.ToUpperInvariant(reason[0]) + reason.Substring(1);
        }

        /// <summary>
        ///  The designers that load the restarted server's build: every open designer of the project, also one whose
        ///  page is not ready yet (it would otherwise stay on the server that was stopped).
        /// </summary>
        public static List<T> Designers<T>(List<T> open, Func<T, string?> projectOf, string project)
            => open.FindAll(designer => string.Equals(projectOf(designer), project, StringComparison.OrdinalIgnoreCase));

        // Visual Studio's SBF_OPERATION_BUILD (VSSOLNBUILDUPDATEFLAGS).
        private const uint OperationBuild = 0x00010000;

        /// <summary>
        ///  Whether a project's update that ended was a build that produced its outputs (IVsUpdateSolutionEvents2's
        ///  UpdateProjectCfg_Done): a build, not a clean or a deploy alone, that succeeded and was not cancelled.
        /// </summary>
        public static bool BuiltSuccessfully(uint action, int succeeded, int cancelled)
            => (action & OperationBuild) != 0 && succeeded != 0 && cancelled == 0;

        /// <summary>
        ///  The designers that open their form again after a build of Visual Studio: those whose form was loaded
        ///  without a build of its project (WFD3005) and whose own project is among the ones the build built
        ///  successfully. A build of another project, or one that failed for this one, reloads nothing.
        /// </summary>
        public static List<T> BuiltDesigners<T>(List<T> open, Func<T, string?> projectOf, Func<T, bool> notBuilt, IEnumerable<string> builtProjects)
        {
            HashSet<string> built = new HashSet<string>(builtProjects, StringComparer.OrdinalIgnoreCase);
            return open.FindAll(designer => notBuilt(designer) && projectOf(designer) is string project && built.Contains(project));
        }

        /// <summary>
        ///  A designer reloads: it leaves the ready ones (it is ready again once its new page is) and, when it was the
        ///  active one, the last of those left takes its place. Returns the active designer, or null.
        /// </summary>
        public static T? Reloading<T>(List<T> ready, T? active, T designer)
            where T : class
        {
            ready.Remove(designer);
            return active == designer ? (ready.Count > 0 ? ready[ready.Count - 1] : null) : active;
        }
    }
}
