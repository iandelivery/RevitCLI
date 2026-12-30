// Package runjournal keeps the client's own record of a run: one JSON
// line when a step is sent, with its request id, and one when the bridge
// answers it, with its task id and status, appended under a lock so
// concurrent appends never tear a line. A client that dies mid-step leaves
// the sent line, so a resume can ask the bridge about the step; the line
// survives a process death and not a power loss, because the journal is
// never fsynced, and the bridge's accepted operation-ledger line is the
// durable record of a write. The resume planner reads a journal and
// decides what every open step needs.
package runjournal

import (
	"bufio"
	"bytes"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"sync"
	"time"

	"revit-cli/internal/client/discovery"
	"revit-cli/internal/client/nextaction"
)

// Step is one line of a run journal. A line without a status was written
// when the step was sent and nobody has recorded what the bridge did.
type Step struct {
	Timestamp        string          `json:"timestamp"`
	RunID            string          `json:"run_id"`
	Step             int             `json:"step"`
	Command          string          `json:"command"`
	Parameters       json.RawMessage `json:"parameters,omitempty"`
	RequestID        string          `json:"request_id,omitempty"`
	TaskID           string          `json:"task_id,omitempty"`
	Status           string          `json:"status,omitempty"`
	Outcome          string          `json:"outcome,omitempty"`
	ExitCode         int             `json:"exit_code"`
	Write            bool            `json:"write,omitempty"`
	DocumentTitle    string          `json:"document_title,omitempty"`
	BridgeInstanceID string          `json:"bridge_instance_id,omitempty"`
	Disposition      string          `json:"disposition,omitempty"`
	ResendRequestID  string          `json:"resend_request_id,omitempty"`
	ResendOf         int             `json:"resend_of,omitempty"`
	// Units is the units spec the step was sent with, nil when none, so
	// a resend gives its parameters the same meaning.
	Units interface{} `json:"units,omitempty"`
	// Extra holds the top-level request fields the caller sent beside the
	// command and its parameters, such as dry_run, so a resend sends them
	// again.
	Extra map[string]interface{} `json:"extra,omitempty"`
}

// The dispositions a resume plan gives a step.
const (
	DispositionDone     = "done"
	DispositionResend   = "resend"
	DispositionReadBack = "read_back"
	DispositionLost     = "lost"
	DispositionOpen     = "open"
)

var runIDPattern = regexp.MustCompile(`^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$`)

// ValidRunID reports whether id names a journal without escaping the
// runs directory.
func ValidRunID(id string) bool {
	return runIDPattern.MatchString(id)
}

// Dir returns the directory of the run journals under the data directory.
func Dir() string {
	return discovery.RunsDir()
}

// Path returns the journal file of a run.
func Path(runID string) string {
	return filepath.Join(Dir(), runID+".jsonl")
}

var locks sync.Map

func lockFor(path string) *sync.Mutex {
	mu, _ := locks.LoadOrStore(path, &sync.Mutex{})
	return mu.(*sync.Mutex)
}

// Append writes step as one line at the end of the run's journal and
// returns the step with its number and timestamp filled in. Appends to
// one journal are serialized within the process and each line is one
// write that ends in a newline.
func Append(step Step) (Step, error) {
	if !ValidRunID(step.RunID) {
		return step, fmt.Errorf("invalid run id %q", step.RunID)
	}
	path := Path(step.RunID)
	mu := lockFor(path)
	mu.Lock()
	defer mu.Unlock()

	if step.Timestamp == "" {
		step.Timestamp = time.Now().UTC().Format(time.RFC3339Nano)
	}
	if step.Step == 0 {
		last, err := lastStepNumber(path)
		if err != nil {
			return step, err
		}
		step.Step = last + 1
	}
	line, err := json.Marshal(step)
	if err != nil {
		return step, err
	}
	line = append(line, '\n')
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return step, err
	}
	f, err := os.OpenFile(path, os.O_APPEND|os.O_CREATE|os.O_RDWR, 0o644)
	if err != nil {
		return step, err
	}
	defer f.Close()
	if torn, err := endsTorn(f); err != nil {
		return step, err
	} else if torn {
		line = append([]byte{'\n'}, line...)
	}
	if _, err := f.Write(line); err != nil {
		return step, err
	}
	return step, nil
}

// endsTorn reports whether the file does not end in a newline, so the
// next line starts on a new line instead of joining a torn one.
func endsTorn(f *os.File) (bool, error) {
	info, err := f.Stat()
	if err != nil || info.Size() == 0 {
		return false, err
	}
	last := make([]byte, 1)
	if _, err := f.ReadAt(last, info.Size()-1); err != nil {
		return false, err
	}
	return last[0] != '\n', nil
}

func lastStepNumber(path string) (int, error) {
	steps, err := readPath(path)
	if err != nil {
		return 0, err
	}
	if len(steps) == 0 {
		return 0, nil
	}
	return steps[len(steps)-1].Step, nil
}

// Read returns the steps of a run in order. A line that is not a
// complete step, such as a torn last line, is skipped.
func Read(runID string) ([]Step, error) {
	if !ValidRunID(runID) {
		return nil, fmt.Errorf("invalid run id %q", runID)
	}
	return readPath(Path(runID))
}

func readPath(path string) ([]Step, error) {
	f, err := os.Open(path)
	if err != nil {
		if os.IsNotExist(err) {
			return nil, nil
		}
		return nil, err
	}
	defer f.Close()

	var steps []Step
	scanner := bufio.NewScanner(f)
	scanner.Buffer(make([]byte, 0, 64*1024), 16*1024*1024)
	for scanner.Scan() {
		line := bytes.TrimSpace(scanner.Bytes())
		if len(line) == 0 {
			continue
		}
		var s Step
		if json.Unmarshal(line, &s) == nil && s.Command != "" {
			steps = append(steps, s)
		}
	}
	return steps, scanner.Err()
}

// IsOpen reports whether a step may still need the agent: it never
// reached a terminal status, its outcome is unknown, or the bridge never
// started it so a resend is still due.
func IsOpen(s Step) bool {
	switch s.Status {
	case nextaction.StatusCompleted:
		return s.Outcome == nextaction.OutcomeUnknown
	case nextaction.StatusFailed:
		return s.Outcome == "" || s.Outcome == nextaction.OutcomeUnknown || s.Outcome == nextaction.OutcomeNotStarted
	}
	return true
}

// Live is what the bridge answers for a step's task when a run resumes.
type Live struct {
	Found        bool
	Status       string
	Outcome      string
	ReceiptEmpty bool
}

// Plan is what a resume does with every step of a run.
type Plan struct {
	Steps           []Step
	BridgeRestarted bool
	Next            *Step
	Exit            int
}

// PlanResume marks every step of a run: the finished ones are done, a step the
// bridge never started is resent with a new request id, an unknown write
// is read back, a step from an earlier bridge instance is lost, and a
// step still open keeps its status. A step counts by its last line: the
// line the bridge answered replaces the line written when the step was
// sent, and a resend replaces the step it names. Next is the first step
// that still needs the agent, with the exit code of the contract's table.
// The lookup answers what the bridge knows for a step's task; a step the
// bridge does not know is Found false.
func PlanResume(steps []Step, bridgeInstanceID string, live func(Step) (Live, error), newID func() string) (Plan, error) {
	plan := Plan{Exit: nextaction.ExitSuccess}
	superseded := make([]bool, len(steps))
	replaced := make([]bool, len(steps))
	for i, s := range steps {
		for _, later := range steps[i+1:] {
			if s.Step > 0 && later.Step == s.Step {
				superseded[i], replaced[i] = true, true
			}
			if s.Step > 0 && later.ResendOf == s.Step {
				superseded[i] = true
			}
		}
	}
	for i, s := range steps {
		if replaced[i] {
			continue
		}
		if !IsOpen(s) || superseded[i] {
			s.Disposition = DispositionDone
			plan.Steps = append(plan.Steps, s)
			continue
		}
		restarted := s.BridgeInstanceID != "" && bridgeInstanceID != "" && s.BridgeInstanceID != bridgeInstanceID
		l, err := live(s)
		if err != nil {
			return plan, err
		}
		disposition(&s, l, restarted, newID)
		if restarted && s.Disposition != DispositionDone {
			plan.BridgeRestarted = true
		}
		plan.Steps = append(plan.Steps, s)
	}
	for i := range plan.Steps {
		s := &plan.Steps[i]
		if s.Disposition == DispositionDone {
			continue
		}
		plan.Next = s
		switch s.Disposition {
		case DispositionReadBack:
			plan.Exit = nextaction.ExitCommandFail
		case DispositionLost:
			if s.Write {
				plan.Exit = nextaction.ExitCommandFail
			} else {
				plan.Exit = nextaction.ExitNotStarted
			}
		case DispositionOpen:
			plan.Exit = nextaction.Decide(nextaction.Facts{
				TaskID:      s.TaskID,
				TaskStatus:  s.Status,
				TaskOutcome: s.Outcome,
				Write:       s.Write,
			}).Exit
		default:
			plan.Exit = nextaction.ExitNotStarted
		}
		break
	}
	return plan, nil
}

func disposition(s *Step, l Live, restarted bool, newID func() string) {
	unknown := l.Found && l.Outcome == nextaction.OutcomeUnknown
	notStarted := l.Found && l.Outcome == nextaction.OutcomeNotStarted
	finished := l.Found && ((l.Status == nextaction.StatusCompleted && !unknown) ||
		(l.Status == nextaction.StatusFailed && !unknown && !notStarted))
	inFlight := l.Status == nextaction.StatusRunning || l.Status == nextaction.StatusTimeout ||
		l.Status == nextaction.StatusPending || l.Status == nextaction.StatusWaitingForUser
	switch {
	case finished:
		s.Disposition = DispositionDone
	case restarted:
		s.Disposition = DispositionLost
		if !s.Write {
			s.ResendRequestID = newID()
		}
	case s.Write && unknown && !inFlight:
		s.Disposition = DispositionReadBack
	case !l.Found || l.Status == nextaction.StatusLost ||
		(notStarted && l.Status == nextaction.StatusTimeout):
		// A timeout carrying not_started is a start the bridge never
		// reached and is resent. Any other status with not_started is a
		// refusal the agent fixes, so it falls through to open, whose
		// Decide answers fix_input from the live task.
		s.Disposition = DispositionResend
		s.ResendRequestID = newID()
	default:
		s.Disposition = DispositionOpen
		if l.Status != "" {
			s.Status = l.Status
		}
		if l.Outcome != "" {
			s.Outcome = l.Outcome
		}
	}
}
