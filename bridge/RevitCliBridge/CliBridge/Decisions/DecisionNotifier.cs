using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// The outbound notify hook: a command from the config that receives
    /// every raised decision on its stdin, as the public JSON of the record,
    /// with <c>REVIT_CLI_DECISION_ID</c>, <c>REVIT_CLI_DECISION_KIND</c> and
    /// <c>REVIT_CLI_DECISION_STATE</c> in its environment. The record carries
    /// no token, so a hook that logs its input leaks nothing that answers.
    ///
    /// One attempt per decision, never retried: the decision stays pending
    /// in the window and in the long poll, which are the primary channels,
    /// so a failed hook costs a notification and nothing else. The process
    /// runs on a thread pool thread, is not awaited by the caller, and is
    /// killed after <see cref="TimeoutSeconds"/>. A hook that is not
    /// idempotent may see a decision twice only if the bridge itself is
    /// restarted, since the id is in the environment for it to dedupe on.
    /// </summary>
    public sealed class DecisionNotifier
    {
        /// <summary>How long the hook may run before it is killed.</summary>
        public const int TimeoutSeconds = 10;

        private readonly string? _command;
        private readonly int _timeoutSeconds;

        /// <param name="command">The command line, run through
        /// <c>cmd.exe /c</c>. Null or blank disables the hook.</param>
        /// <param name="timeoutSeconds">The kill timeout; tests shorten it.</param>
        public DecisionNotifier(string? command, int timeoutSeconds = TimeoutSeconds)
        {
            _command = string.IsNullOrWhiteSpace(command) ? null : command;
            _timeoutSeconds = timeoutSeconds;
        }

        public bool Enabled => _command is not null;

        /// <summary>
        /// Spawns the hook for <paramref name="record"/> and returns at
        /// once. Nothing happens when the hook is off. Never throws.
        /// </summary>
        public void Notify(DecisionRecord record)
        {
            if (_command is null) return;
            var command = _command;
            var json = DecisionHttp.PublicJson(record);
            var id = record.DecisionId;
            var kind = record.Kind.ToWire();
            var state = record.State.ToWire();
            _ = Task.Run(() => Run(command, id, kind, state, json, _timeoutSeconds));
        }

        internal static void Run(string command, string decisionId, string kind, string state, string json, int timeoutSeconds)
        {
            try
            {
                var start = new ProcessStartInfo("cmd.exe", "/c " + command)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true
                };
                start.EnvironmentVariables["REVIT_CLI_DECISION_ID"] = decisionId;
                start.EnvironmentVariables["REVIT_CLI_DECISION_KIND"] = kind;
                start.EnvironmentVariables["REVIT_CLI_DECISION_STATE"] = state;
                using var process = Process.Start(start);
                if (process is null)
                {
                    CliLogger.Warn("decision_notify_failed", ("decision_id", decisionId), ("error", "no process"));
                    return;
                }
                try
                {
                    process.StandardInput.Write(json);
                    process.StandardInput.Close();
                    if (process.WaitForExit(timeoutSeconds * 1000))
                    {
                        CliLogger.Info("decision_notify_finished",
                            ("decision_id", decisionId), ("exit_code", process.ExitCode));
                    }
                    else
                    {
                        try { process.Kill(); }
                        catch (Exception ex) { CliLogger.Warn("decision_notify_kill_failed", ("decision_id", decisionId), ("error", ex.Message)); }
                        CliLogger.Warn("decision_notify_killed", ("decision_id", decisionId), ("timeout_seconds", timeoutSeconds));
                    }
                }
                catch (Exception ex)
                {
                    CliLogger.Warn("decision_notify_failed", ("decision_id", decisionId), ("error", ex.Message));
                }
            }
            catch (Exception ex)
            {
                CliLogger.Warn("decision_notify_failed", ("decision_id", decisionId), ("error", ex.Message));
            }
        }
    }
}
