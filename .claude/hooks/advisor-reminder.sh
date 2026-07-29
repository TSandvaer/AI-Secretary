#!/usr/bin/env bash
# PreToolUse hook (Edit|Write|MultiEdit): remind Claude to consult the Fable
# `advisor` agent BEFORE non-trivial implementation edits. See CLAUDE.md
# "Workflow - advise before you implement".
#
# Ported from a sibling TypeScript project, with the scope filter retargeted from
# src/**/*.ts(x) to this solution's C#/XAML layout.
#
# Low-friction by design:
#   - fires ONLY on substantive implementation files under src/
#     (*.cs and *.axaml), EXCLUDING anything under tests/;
#   - at most ONCE per session (a marker file next to the transcript);
#   - stays silent if the advisor was already consulted this session
#     (a `"subagent_type":"advisor"` dispatch is present in the transcript);
#   - NON-BLOCKING - it injects a reminder and lets the edit proceed (exit 0).
#
# Fails OPEN (silent) on any parse/IO error - a nudge must never block work.
# JSON / transcript parsing is grep / sed only - zero external deps.

set -eu

input=$(cat)

# --- target file path from tool_input --------------------------------------
file_path=$(printf '%s' "$input" \
  | grep -Eo '"file_path"[[:space:]]*:[[:space:]]*"[^"]+"' \
  | sed -E 's/.*"file_path"[[:space:]]*:[[:space:]]*"([^"]+)".*/\1/' \
  | head -1)

# No file_path (shouldn't happen for Edit/Write/MultiEdit) -> nothing to judge.
[ -n "${file_path:-}" ] || exit 0

# Normalise Windows backslashes to forward slashes before matching.
norm=$(printf '%s' "$file_path" | tr '\\' '/')

# --- scope filter: only substantive implementation files -------------------
# Test files are excluded first: a test edit is where you land *after* taking
# advice, so nudging there is pure friction.
case "$norm" in
  */tests/*|tests/*) exit 0 ;;
esac

# Under src/, ending in .cs or .axaml. Generated output is never worth nudging on.
case "$norm" in
  */obj/*|*/bin/*) exit 0 ;;
esac
case "$norm" in
  */src/*.cs|*/src/*.axaml|src/*.cs|src/*.axaml) : ;;
  *) exit 0 ;;
esac

# --- transcript path (drives both the marker and the advisor check) --------
transcript_path=$(printf '%s' "$input" \
  | grep -Eo '"transcript_path"[[:space:]]*:[[:space:]]*"[^"]+"' \
  | sed -E 's/.*"transcript_path"[[:space:]]*:[[:space:]]*"([^"]+)".*/\1/' \
  | head -1)

# Can't locate/read the transcript -> fail open (silent).
[ -n "${transcript_path:-}" ] && [ -r "$transcript_path" ] || exit 0

# --- once per session: marker file next to the transcript ------------------
marker="${transcript_path%.jsonl}.advisor-nudge"
[ -e "$marker" ] && exit 0

# --- already consulted the advisor this session? then stay silent ----------
if grep -Eq '"subagent_type"[[:space:]]*:[[:space:]]*"advisor"' "$transcript_path"; then
  : > "$marker" 2>/dev/null || true   # record so we don't re-scan every edit
  exit 0
fi

# --- fire once: record the marker, then emit a non-blocking reminder --------
: > "$marker" 2>/dev/null || true

printf '%s' '{"hookSpecificOutput":{"hookEventName":"PreToolUse","additionalContext":"Advisor reminder: this is a non-trivial implementation edit under src/. Before continuing, consider consulting the `advisor` agent FIRST (Fable, read-only) - dispatch it via the Agent tool with subagent_type \"advisor\" for a file:line-anchored plan (approach, steps, risks/gotchas, verification), then implement its plan. It knows the project constraints that are easy to violate: Avalonia pinned at 11.3, never hand-write InitializeComponent, InvariantCulture for all dates, Core stays free of UI/platform deps, nothing on the hotkey path may throw. See CLAUDE.md. Skip only for genuinely trivial edits. This reminder fires at most once per session."},"systemMessage":"Advisor reminder (once/session): consider consulting the Fable advisor before non-trivial src edits - see CLAUDE.md."}'

exit 0
