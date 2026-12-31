using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// What the registry did with an answer.
    /// </summary>
    public enum DecideOutcome
    {
        /// <summary>The answer was recorded and the decision is decided.</summary>
        Decided,
        /// <summary>The decision was already decided; the first answer stands.</summary>
        Conflict,
        /// <summary>The decision expired before the answer arrived.</summary>
        Expired,
        /// <summary>The decision was cancelled with its task.</summary>
        Cancelled,
        /// <summary>No decision has that id.</summary>
        UnknownDecision,
        /// <summary>The choice is not one of the decision's options; nothing changed.</summary>
        UnknownChoice,
        /// <summary>The token does not match; the failure was counted.</summary>
        TokenRejected,
        /// <summary>The token was already used or burned.</summary>
        TokenBurned,
        /// <summary>A rule chose a destructive option without a live task grant.</summary>
        DestructiveNeedsHuman
    }

    /// <summary>
    /// Keeps the decisions a person owes and folds every answer into its
    /// record under one lock. The first answer wins; a later one is refused
    /// with the outcome that says why. The clock is injected and the journal
    /// is optional, so tests run without a timer or a file. A record handed
    /// out is a copy: the registry's own records change only through its
    /// methods. A token is checked before the choice, so a wrong token is
    /// counted even for a bad choice, and a bad choice never burns a token.
    /// Every journal line is built under the lock and appended once the
    /// lock is released, so a slow journal never holds the lock a reader
    /// takes.
    /// </summary>
    public sealed class DecisionRegistry
    {
        /// <summary>
        /// How long a task grant lives after the person who gave it decided.
        /// </summary>
        public static readonly TimeSpan TaskGrantLifetime = TimeSpan.FromSeconds(300);

        /// <summary>
        /// How long a decision waits for an answer when its caller names none.
        /// </summary>
        public static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(300);

        /// <summary>
        /// How long a decided, expired or cancelled record stays in memory
        /// after it was raised.
        /// </summary>
        public static readonly TimeSpan RecordLifetime = TimeSpan.FromDays(1);

        /// <summary>
        /// How many journal lines <see cref="MarkLostOnStartup"/> reads to
        /// find the decisions a crash left open.
        /// </summary>
        public const int RecoveryLineLimit = 10000;

        private readonly object _lock = new object();
        private readonly Func<DateTimeOffset> _now;
        private readonly DecisionJournal? _journal;
        private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<DecisionRecord> _records = new List<DecisionRecord>();
        private readonly List<TaskGrant> _grants = new List<TaskGrant>();
        private TaskCompletionSource<bool> _raised = NewSignal();

        /// <param name="now">The clock. Defaults to
        /// <see cref="DateTimeOffset.UtcNow"/>.</param>
        /// <param name="journal">Where every event is appended, or null for
        /// no journal.</param>
        public DecisionRegistry(Func<DateTimeOffset>? now = null, DecisionJournal? journal = null)
        {
            _now = now ?? (() => DateTimeOffset.UtcNow);
            _journal = journal;
        }

        /// <summary>
        /// Raises a pending decision with a fresh single-use token, expiring
        /// at now plus <paramref name="ttl"/>, and appends <c>raised</c>.
        /// Throws <see cref="ArgumentException"/> for no option, a repeated
        /// option id or a time to live that is not positive. The options are
        /// copied, so the caller may change its list afterwards. A long
        /// poll waiting for a decision is released only after the line is
        /// appended.
        /// </summary>
        public (DecisionRecord Record, string Token) Raise(DecisionKind kind, string? taskId, string? runId,
            string question, IReadOnlyList<DecisionOption> options, TimeSpan ttl, string? documentFingerprint = null)
        {
            if (options is null || options.Count == 0)
                throw new ArgumentException("A decision needs at least one option.", nameof(options));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var option in options)
            {
                if (!ids.Add(option.Id))
                    throw new ArgumentException("The option id is repeated: " + option.Id, nameof(options));
            }
            if (ttl <= TimeSpan.Zero)
                throw new ArgumentException("The time to live must be positive.", nameof(ttl));

            DecisionRecord record;
            string token;
            DecisionEvent line;
            TaskCompletionSource<bool> waiting;
            lock (_lock)
            {
                DateTimeOffset now = _now();
                (token, var hash) = DecisionToken.Issue();
                record = new DecisionRecord
                {
                    DecisionId = "d_" + Guid.NewGuid().ToString("N"),
                    TaskId = taskId,
                    RunId = runId,
                    Kind = kind,
                    Question = question ?? string.Empty,
                    Options = options.Select(option => new DecisionOption(option.Id, option.Label, option.Destructive)).ToList(),
                    State = DecisionState.Pending,
                    DocumentFingerprint = documentFingerprint,
                    TokenHash = hash,
                    CreatedAt = now,
                    ExpiresAt = now + ttl
                };
                Add(record);
                line = DecisionEvent.Of(DecisionEvent.Raised, record);
                Prune(now);
                waiting = _raised;
                _raised = NewSignal();
            }
            Append(line);
            waiting.TrySetResult(true);
            return (Copy(record), token);
        }

        /// <summary>
        /// A copy of the pending decision of <paramref name="taskId"/>, the
        /// newest when the task raised several, or null.
        /// </summary>
        public DecisionRecord? PendingForTask(string? taskId)
        {
            lock (_lock)
            {
                if (string.IsNullOrEmpty(taskId)) return null;
                DecisionRecord? found = null;
                foreach (var record in _records)
                {
                    if (record.State == DecisionState.Pending && record.TaskId == taskId
                        && (found is null || record.CreatedAt >= found.CreatedAt))
                        found = record;
                }
                return found is null ? null : Copy(found);
            }
        }

        /// <summary>
        /// A copy of the oldest pending decision, or null when nobody is
        /// needed.
        /// </summary>
        public DecisionRecord? FirstPending()
        {
            lock (_lock)
            {
                DecisionRecord? found = null;
                foreach (var record in _records)
                {
                    if (record.State == DecisionState.Pending && (found is null || record.CreatedAt < found.CreatedAt))
                        found = record;
                }
                return found is null ? null : Copy(found);
            }
        }

        /// <summary>
        /// How many decisions wait for a person.
        /// </summary>
        public int PendingCount()
        {
            lock (_lock)
            {
                return _records.Count(record => record.State == DecisionState.Pending);
            }
        }

        /// <summary>
        /// True when a decision is pending at the call or is raised within
        /// <paramref name="timeout"/>, false when none is. The wait observes
        /// the signal every <see cref="Raise"/> sets, so a long poll holds
        /// one HTTP thread on a task and no Revit object.
        /// </summary>
        public async Task<bool> WaitForPending(TimeSpan timeout)
        {
            Task signal;
            lock (_lock)
            {
                if (_records.Any(record => record.State == DecisionState.Pending)) return true;
                signal = _raised.Task;
            }
            if (timeout <= TimeSpan.Zero) return false;
            var finished = await Task.WhenAny(signal, Task.Delay(timeout)).ConfigureAwait(false);
            return finished == signal;
        }

        /// <summary>
        /// For a bridge that starts again: appends <c>cancelled</c> to the
        /// journal for every decision the journal holds no terminal line
        /// (<c>decided</c>, <c>expired</c>, <c>cancelled</c>) for, because
        /// its task is lost and nobody can apply an answer. The terminal
        /// line wins over which line is newest: two racing decides append
        /// in the order they get the file mutex, so a burned-token line can
        /// land after a decided line, and the newest line then reads
        /// <c>token_burned</c> for a decision a person made. The fold order
        /// is total under the registry lock and a terminal state never
        /// leaves, so any terminal line proves the record is ended.
        /// Returns how many. Does nothing without a journal.
        /// </summary>
        public int MarkLostOnStartup()
        {
            if (_journal is null) return 0;
            var newest = new Dictionary<string, DecisionEvent>(StringComparer.Ordinal);
            var ended = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in _journal.Recent(RecoveryLineLimit))
            {
                if (!newest.ContainsKey(line.DecisionId)) newest[line.DecisionId] = line;
                if (line.Event is DecisionEvent.Decided or DecisionEvent.Expired or DecisionEvent.Cancelled)
                    ended.Add(line.DecisionId);
            }
            int cancelled = 0;
            foreach (var line in newest.Values)
            {
                if (ended.Contains(line.DecisionId)) continue;
                if (line.Event != DecisionEvent.Raised && line.Event != DecisionEvent.TokenBurned) continue;
                var record = new DecisionRecord
                {
                    DecisionId = line.DecisionId,
                    TaskId = line.TaskId,
                    Kind = DecisionEnums.Parse(line.Kind, out DecisionKind kind) ? kind : DecisionKind.Review,
                    State = DecisionState.Cancelled
                };
                if (AppendLine(DecisionEvent.Of(DecisionEvent.Cancelled, record)) is not null) cancelled++;
            }
            return cancelled;
        }

        /// <summary>
        /// Folds one answer into the decision. An unknown id answers
        /// <see cref="DecideOutcome.UnknownDecision"/>. A non-null
        /// <paramref name="token"/> is checked first: a burned token answers
        /// <see cref="DecideOutcome.TokenBurned"/>, a mismatching one answers
        /// <see cref="DecideOutcome.TokenRejected"/> and counts, and the
        /// fifth failure burns the token; a matching one is accepted. The
        /// choice is validated before the token is consumed, so a choice
        /// that is not an option answers <see cref="DecideOutcome.UnknownChoice"/>
        /// and leaves the token as it was. A decided, expired or cancelled
        /// record answers <see cref="DecideOutcome.Conlict"/>,
        /// <see cref="DecideOutcome.Expired"/> or
        /// <see cref="DecideOutcome.Cancelled"/>. A pending record at or past
        /// its expiry expires now. A rule that chooses a destructive option
        /// without a live task grant for the same task and document answers
        /// <see cref="DecideOutcome.DestructiveNeedsHuman"/>; a person may
        /// always decide a destructive option. Otherwise the record becomes
        /// decided with the answer, a used token is burned, a task grant on a
        /// destructive option of a task is stored for
        /// <see cref="TaskGrantLifetime"/>, and <c>decided</c> is appended.
        /// A refusal is a choice like any other.
        /// </summary>
        public DecideOutcome Decide(string decisionId, string choice, string? note, DecidedBy by, Channel channel,
            DecisionGrant grant = DecisionGrant.None, string? token = null, DateTimeOffset? now = null)
        {
            DecideOutcome outcome;
            DecisionEvent? line;
            lock (_lock)
            {
                outcome = Fold(decisionId, choice, note, by, channel, grant, token, now, out line);
            }
            if (line is not null) Append(line);
            return outcome;
        }

        /// <summary>
        /// The body of <see cref="Decide"/> for a caller that holds the
        /// registry lock. The journal line comes back in
        /// <paramref name="line"/> for the caller to append after the lock
        /// is released.
        /// </summary>
        private DecideOutcome Fold(string decisionId, string choice, string? note, DecidedBy by, Channel channel,
            DecisionGrant grant, string? token, DateTimeOffset? now, out DecisionEvent? line)
        {
            line = null;
            DateTimeOffset at = now ?? _now();
            if (decisionId is null || !_index.TryGetValue(decisionId, out int position))
                return DecideOutcome.UnknownDecision;
            var record = _records[position];

            bool withToken = false;
            if (token is not null)
            {
                if (record.TokenBurned)
                    return DecideOutcome.TokenBurned;
                if (!DecisionToken.Matches(token, record.TokenHash))
                {
                    record.TokenFailures++;
                    if (record.TokenFailures >= DecisionToken.FailureLimit)
                    {
                        record.TokenBurned = true;
                        line = DecisionEvent.Of(DecisionEvent.TokenBurned, record);
                    }
                    return DecideOutcome.TokenRejected;
                }
                withToken = true;
            }

            var option = record.Options.FirstOrDefault(candidate => candidate.Id == choice);
            if (option is null)
                return DecideOutcome.UnknownChoice;

            switch (record.State)
            {
                case DecisionState.Decided:
                    return DecideOutcome.Conflict;
                case DecisionState.Expired:
                    return DecideOutcome.Expired;
                case DecisionState.Cancelled:
                    return DecideOutcome.Cancelled;
            }

            if (at >= record.ExpiresAt)
            {
                record.State = DecisionState.Expired;
                line = DecisionEvent.Of(DecisionEvent.Expired, record);
                return DecideOutcome.Expired;
            }

            if (option.Destructive && by == DecidedBy.Rule && !HasLiveGrant(record.TaskId, record.DocumentFingerprint, at))
                return DecideOutcome.DestructiveNeedsHuman;

            record.State = DecisionState.Decided;
            record.Choice = choice;
            record.Note = note;
            record.DecidedBy = by;
            record.Channel = channel;
            record.Grant = grant;
            record.DecidedAt = at;
            if (withToken)
                record.TokenBurned = true;
            if (grant == DecisionGrant.Task && option.Destructive && record.TaskId is not null)
                _grants.Add(new TaskGrant(record.DecisionId, record.TaskId, record.DocumentFingerprint, at + TaskGrantLifetime));
            line = DecisionEvent.Of(DecisionEvent.Decided, record);
            return DecideOutcome.Decided;
        }

        /// <summary>
        /// True while a task grant for <paramref name="taskId"/> and
        /// <paramref name="documentFingerprint"/> is still live at
        /// <paramref name="now"/>. Both must match the grant exactly, and a
        /// decision without a task never has a grant.
        /// </summary>
        public bool HasGrant(string? taskId, string? documentFingerprint, DateTimeOffset? now = null)
        {
            lock (_lock)
            {
                return HasLiveGrant(taskId, documentFingerprint, now ?? _now());
            }
        }

        /// <summary>
        /// Expires every pending record at or past its expiry at
        /// <paramref name="now"/>, appends <c>expired</c> for each and
        /// returns how many.
        /// </summary>
        public int Expire(DateTimeOffset? now = null)
        {
            var lines = new List<DecisionEvent>();
            lock (_lock)
            {
                DateTimeOffset at = now ?? _now();
                foreach (var record in _records.Where(record => record.State == DecisionState.Pending && at >= record.ExpiresAt))
                {
                    record.State = DecisionState.Expired;
                    lines.Add(DecisionEvent.Of(DecisionEvent.Expired, record));
                }
            }
            foreach (var line in lines) Append(line);
            return lines.Count;
        }

        /// <summary>
        /// Cancels every pending record of <paramref name="taskId"/> at
        /// <paramref name="now"/>, appends <c>cancelled</c> for each and
        /// returns how many. Records of other tasks and records already
        /// decided are left alone.
        /// </summary>
        public int CancelForTask(string taskId, DateTimeOffset? now = null)
        {
            var lines = new List<DecisionEvent>();
            lock (_lock)
            {
                DateTimeOffset at = now ?? _now();
                foreach (var record in _records.Where(record => record.State == DecisionState.Pending && record.TaskId == taskId))
                {
                    record.State = DecisionState.Cancelled;
                    lines.Add(DecisionEvent.Of(DecisionEvent.Cancelled, record));
                }
            }
            foreach (var line in lines) Append(line);
            return lines.Count;
        }

        /// <summary>
        /// A copy of the record with that id, or null when there is none.
        /// </summary>
        public DecisionRecord? Get(string decisionId)
        {
            lock (_lock)
            {
                return decisionId is not null && _index.TryGetValue(decisionId, out int position)
                    ? Copy(_records[position])
                    : null;
            }
        }

        /// <summary>
        /// Copies of the records in the given state, or of every record for
        /// null, newest first and at most <paramref name="limit"/> of them.
        /// Records raised at the same moment keep the order they were raised
        /// in, newest last to come first.
        /// </summary>
        public IReadOnlyList<DecisionRecord> List(DecisionState? state = null, int limit = 50)
        {
            lock (_lock)
            {
                if (limit <= 0) return Array.Empty<DecisionRecord>();
                return _records
                    .Select((record, position) => (record, position))
                    .Where(entry => state is null || entry.record.State == state)
                    .OrderByDescending(entry => entry.record.CreatedAt)
                    .ThenByDescending(entry => entry.position)
                    .Take(limit)
                    .Select(entry => Copy(entry.record))
                    .ToList();
            }
        }

        private void Add(DecisionRecord record)
        {
            _index[record.DecisionId] = _records.Count;
            _records.Add(record);
        }

        /// <summary>
        /// Drops the records that ended more than <see cref="RecordLifetime"/>
        /// ago and rebuilds the index. A pending record is never dropped.
        /// </summary>
        private void Prune(DateTimeOffset now)
        {
            var cutoff = now - RecordLifetime;
            if (!_records.Any(record => record.State != DecisionState.Pending && record.CreatedAt < cutoff)) return;
            _records.RemoveAll(record => record.State != DecisionState.Pending && record.CreatedAt < cutoff);
            _index.Clear();
            for (int position = 0; position < _records.Count; position++)
                _index[_records[position].DecisionId] = position;
        }

        private static TaskCompletionSource<bool> NewSignal() =>
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        private bool HasLiveGrant(string? taskId, string? documentFingerprint, DateTimeOffset at)
        {
            _grants.RemoveAll(grant => grant.ExpiresAt <= at);
            return !string.IsNullOrEmpty(taskId)
                && _grants.Any(grant => grant.Covers(taskId!, documentFingerprint));
        }

        private void Append(DecisionEvent line) => AppendLine(line);

        /// <summary>
        /// Stamps the line with the registry's clock and appends it to the
        /// day file of that time, so the file and the line share one date.
        /// Returns the line, or null when there is no journal or the write
        /// was skipped.
        /// </summary>
        private DecisionEvent? AppendLine(DecisionEvent line)
        {
            if (_journal is null) return null;
            var at = _now();
            line.Timestamp = at.ToString(DecisionEvent.TimestampFormat, CultureInfo.InvariantCulture);
            return _journal.Append(line, at.LocalDateTime);
        }

        private static DecisionRecord Copy(DecisionRecord record) =>
            DecisionRecord.FromJson(record.ToJson());

        private sealed class TaskGrant
        {
            public string DecisionId { get; }
            public string TaskId { get; }
            public string? DocumentFingerprint { get; }
            public DateTimeOffset ExpiresAt { get; }

            public TaskGrant(string decisionId, string taskId, string? documentFingerprint, DateTimeOffset expiresAt)
            {
                DecisionId = decisionId;
                TaskId = taskId;
                DocumentFingerprint = documentFingerprint;
                ExpiresAt = expiresAt;
            }

            public bool Covers(string taskId, string? documentFingerprint) =>
                TaskId == taskId && DocumentFingerprint == documentFingerprint;
        }
    }
}
