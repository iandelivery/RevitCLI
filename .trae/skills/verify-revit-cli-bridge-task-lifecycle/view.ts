const none = "none";

const statusLabel = (s) => ({ pending: "pending", running: "running", waiting_for_user: "waiting for a user", completed: "completed", failed: "failed", timeout: "timed out", lost: "lost" })[s];
const payload = (p) => ({ ok: "the ok result", fail: "the error result", timeout: "the timeout error", lost: "the lost error" })[p];
const ownPayload = (s) => ({ completed: "ok", failed: "fail", timeout: "timeout", lost: "lost" })[s];
const outcomeLabel = (o) => ({ applied: "applied", rolled_back: "rolled back", not_started: "not started", unknown: "unknown" })[o];
const timeoutAnswer = (want) => want === "not_started" ? "not started" : "unknown";

const revitLabel = (v) => {
  switch (v.revitPc) {
    case "queued": return "about to start the command";
    case "running": return v.status === "waiting_for_user" ? "the command is parked on a user" : "running the command";
    case "done": return v.outcome === "ok" ? "the command returned ok, about to record it" : `the command returned an error${v.failKind === "rolled_back" ? " that rolled the model back" : ""}, about to record it`;
    case "statusSet":
    case "resultSet": return "writing the outcome";
    case "exit": return "done";
    default: return v.revitPc;
  }
};

const httpLabel = (p, v) => {
  switch (p) {
    case "waiting": return "waiting for the result or the timeout";
    case "woke": return "its wait is over, about to record it";
    case "decided": return `about to write 'timed out' as ${timeoutAnswer(v.httpWant)}`;
    case "statusSet":
    case "resultSet": return "writing 'timed out'";
    case "idReleased": return "about to hand the timeout error to the client";
    case "finalPending": return "about to return";
    case "exit": return "done";
    default: return p;
  }
};

const watchLabel = (p, v) => {
  switch (p) {
    case "armed": return "deadline armed";
    case "decided": return `about to write 'timed out' as ${timeoutAnswer(v.watchWant)}`;
    case "statusSet":
    case "resultSet": return "writing 'timed out'";
    case "idReleased": return "about to hand the timeout error to the client";
    case "done": return "done (disarmed or fired)";
    default: return p;
  }
};

const lostLabel = (p) => {
  switch (p) {
    case "armed": return "no restart marking yet";
    case "statusSet":
    case "resultSet": return "writing 'lost'";
    case "exit": return "done";
    default: return p;
  }
};

const skipLabel = (p, v) => {
  switch (p) {
    case "called": return "skip not called yet";
    case "decided": return "the skip read the status: pending, about to end the task";
    case "wantRead": return `the skip's timeout read the status, will answer ${timeoutAnswer(v.skipWant)}`;
    case "statusSet":
    case "resultSet": return "the skip writes 'timed out'";
    case "idReleased": return "the skip releases the request id";
    case "finalPending": return "the skip was refused (409)";
    case "exit": return "done";
    default: return p;
  }
};

const frames = (s) => Object.keys(s).sort((a, b) => a - b).map((k) => s[k]);

export const state = (v) => {
  let record = `Task: ${statusLabel(v.status)}`;
  if (v.outcomeRec !== none) record += `, outcome: ${outcomeLabel(v.outcomeRec)}`;
  if (v.result !== none && v.result !== ownPayload(v.status)) record += `, result: ${payload(v.result)}`;
  if (v.tcs !== none && v.tcs !== ownPayload(v.status)) record += `, handed to the client: ${payload(v.tcs)}`;
  if (v.requestId === none) record += `, request id released`;
  const wire = frames(v.stream);
  return `${record}${wire.length ? `, wire: ${wire.join(" > ")}` : ""} | Revit: ${revitLabel(v)} | HTTP thread: ${httpLabel(v.httpPc, v)} | Deadline watcher: ${watchLabel(v.watchPc, v)} | Lost marker: ${lostLabel(v.lostPc)} | Skip caller: ${skipLabel(v.skipPc, v)}`;
};

const endWrite = (who, to) => { const wire = frames(to.stream); return `${who} takes the lock: writes '${to.status === "timeout" ? "timed out" : to.status}' (${outcomeLabel(to.outcomeRec)}), sends '${wire[wire.length - 1]}'`; };

export const step = (action, from, to) => {
  switch (action) {
    case "RevitStart": return to.revitPc === "exit" ? `Revit reads the status: already ended, skips the command${to.requestId === none && from.requestId !== none ? ", releases the request id" : ""}` : "Revit writes: running, sends 'progress 0'";
    case "RevitWait": return "Revit parks the task on a user, sends 'waiting'";
    case "RevitResume": return "Revit resumes the task: running, sends 'progress'";
    case "RevitFinishes": return to.outcome === "ok" ? "the command returns ok" : `the command returns an error${to.failKind === "rolled_back" ? " the policy rolled back" : ""}`;
    case "RevitEnd": return to.revitPc === "exit" ? (from.status === "timeout" ? "Revit takes the lock: already timed out, keeps it, records the late outcome and its ledger line" : "Revit takes the lock: already ended, keeps it and records nothing") : endWrite("Revit", to);
    case "RevitResultWrite": return "Revit stores the result";
    case "RevitTcsWrite": return from.tcs !== none ? "Revit tries to hand over the result, the client already has one" : "Revit hands the result to the waiting client";
    case "HttpWakes": return from.tcs !== none ? "the result reaches the HTTP thread before the timeout" : "the timeout fires";
    case "HttpDecide": return from.status === "pending" ? "the HTTP thread reads the status: pending, will answer not started" : `the HTTP thread reads the status: ${statusLabel(from.status)}, will answer unknown`;
    case "HttpEnd": return to.httpPc === "finalPending" ? "the HTTP thread takes the lock: the move is not legal, writes nothing" : endWrite("the HTTP thread", to);
    case "HttpResultWrite": return "the HTTP thread stores the timeout error";
    case "HttpIdStep": return to.requestId === none ? "the HTTP thread releases the request id" : "the HTTP thread keeps the request id";
    case "HttpTcsWrite": return from.tcs !== none ? "the HTTP thread tries to hand over the timeout error, the client already has one" : "the HTTP thread hands the timeout error to the client";
    case "HttpReturn": return "the HTTP thread awaits the last frame it wrote and returns, writing no frame";
    case "WatcherDecide": return from.status === "pending" ? "the deadline watcher reads the status: pending, will answer not started" : `the deadline watcher reads the status: ${statusLabel(from.status)}, will answer unknown`;
    case "WatcherEnd": return to.watchPc === "done" ? "the deadline watcher takes the lock: the move is not legal, writes nothing" : endWrite("the deadline watcher", to);
    case "WatcherResultWrite": return "the deadline watcher stores the timeout error";
    case "WatcherIdStep": return to.requestId === none ? "the deadline watcher releases the request id" : "the deadline watcher keeps the request id";
    case "WatcherTcsWrite": return from.tcs !== none ? "the deadline watcher tries to hand over the timeout error, the client already has one" : "the deadline watcher hands the timeout error to the client";
    case "LostEnd": return to.lostPc === "exit" ? "the lost marker takes the lock: already ended, writes nothing" : endWrite("the bridge's restart", to);
    case "LostResultWrite": return "the lost marker stores the lost error";
    case "LostTcsWrite": return from.tcs !== none ? "the lost marker tries to hand over the lost error, the client already has one" : "the lost marker hands the lost error to the client";
    case "SkipDecide": return to.skipPc === "exit" ? "the skip reads the status: not pending, answers 409 and writes nothing" : "the skip reads the status: pending, goes on";
    case "SkipWant": return from.status === "pending" ? "the skip's timeout reads the status: pending, will answer not started" : `the skip's timeout reads the status: ${statusLabel(from.status)}, will answer unknown`;
    case "SkipEnd": return to.skipPc === "finalPending" ? "the skip takes the lock: the move is not legal, writes nothing" : `${endWrite("the skip", to)}, answers 200`;
    case "SkipResultWrite": return "the skip stores the skipped-by-the-client error";
    case "SkipIdStep": return to.requestId === none ? "the skip releases the request id" : "the skip keeps the request id";
    case "SkipTcsWrite": return from.tcs !== none ? "the skip tries to hand over the timeout error, the client already has one" : "the skip hands the timeout error to the waiting client";
    case "SkipReturn": return "the skip returns";
    case "Done": return null;
    default: return action;
  }
};

export const group = (v) => v.status;
export const colors = { pending: "blue", running: "teal", waiting_for_user: "yellow", completed: "purple", failed: "orange", timeout: "pink", lost: "tan" };
export const title = "Revit CLI bridge task lifecycle: who ends a task, what it carries, and what the client is told";
