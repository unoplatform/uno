#!/bin/bash

# Background watchdog for the desktop runtime tests.
#
# Watches the app's console log for test starts. When none starts for UNO_WATCHDOG_STALL_SECONDS it captures
# native and managed stacks of the app, and after UNO_WATCHDOG_KILL_SECONDS it terminates the app, so a hung
# run fails in minutes, with stacks and the stuck test's name, instead of being canceled by the job timeout.
#
# Progress is the count of test-start lines rather than the log's mtime, so log noise from a wedged
# render loop can't hide a stall.
#
# Usage: stall-watchdog.sh <log-file> <output-dir> <app-pid>
#
# Environment:
#   UNO_WATCHDOG_STALL_SECONDS     no-progress period before capturing stacks  (default 240)
#   UNO_WATCHDOG_KILL_SECONDS      no-progress period before terminating       (default 600, 0 = never)
#   UNO_WATCHDOG_POLL_SECONDS      poll interval                               (default 15)
#   UNO_WATCHDOG_PROGRESS_PATTERN  line that marks progress                    (default 'Running test ')
#
# On termination it writes <output-dir>/stalled-test.txt holding the last started test.

set -uo pipefail

LOG_FILE="${1:?log file required}"
OUT_DIR="${2:?output dir required}"
APP_PID="${3:?app pid required}"

STALL_SECONDS=${UNO_WATCHDOG_STALL_SECONDS:-240}
KILL_SECONDS=${UNO_WATCHDOG_KILL_SECONDS:-600}
POLL_SECONDS=${UNO_WATCHDOG_POLL_SECONDS:-15}
PROGRESS_PATTERN=${UNO_WATCHDOG_PROGRESS_PATTERN:-Running test }

mkdir -p "$OUT_DIR"
export PATH="$PATH:$HOME/.dotnet/tools"

log() { echo "[watchdog] $*"; }

# timeout(1) is GNU coreutils and macOS agents may not have it. A capture tool pointed at a wedged
# process can hang itself, so bound it by hand when it's missing.
with_timeout() {
	local seconds=$1; shift
	if command -v timeout >/dev/null 2>&1; then
		timeout "$seconds" "$@"
	elif command -v gtimeout >/dev/null 2>&1; then
		gtimeout "$seconds" "$@"
	else
		"$@" &
		local cmd=$!
		( sleep "$seconds"; kill -9 "$cmd" 2>/dev/null ) &
		local killer=$!
		wait "$cmd"
		local status=$?
		kill "$killer" 2>/dev/null
		wait "$killer" 2>/dev/null
		return $status
	fi
}

progress_count() {
	[ -f "$LOG_FILE" ] || { echo 0; return; }
	grep -a -c "$PROGRESS_PATTERN" "$LOG_FILE" 2>/dev/null || echo 0
}

last_test() {
	grep -a "$PROGRESS_PATTERN" "$LOG_FILE" 2>/dev/null | tail -n 1 | sed -e "s/^.*$PROGRESS_PATTERN//"
}

capture() {
	local reason=$1
	local dir="$OUT_DIR/stall-$(date +%Y%m%d-%H%M%S)"
	mkdir -p "$dir"

	log "capturing diagnostics ($reason) for pid $APP_PID -> $dir"

	{
		echo "reason:        $reason"
		echo "captured at:   $(date -u +%Y-%m-%dT%H:%M:%SZ)"
		echo "pid:           $APP_PID"
		echo "tests started: $(progress_count)"
		echo "last test:     $(last_test)"
		echo "uname:         $(uname -a)"
	} > "$dir/context.txt" 2>&1

	tail -n 200 "$LOG_FILE" > "$dir/log-tail.txt" 2>&1 || true
	ps -M -p "$APP_PID" > "$dir/ps-threads.txt" 2>&1 || ps -L -p "$APP_PID" > "$dir/ps-threads.txt" 2>&1 || true

	# Managed stacks: the artifact for a managed deadlock or an await that never completes.
	if ! command -v dotnet-stack >/dev/null 2>&1; then
		with_timeout 120 dotnet tool install -g dotnet-stack >/dev/null 2>&1 || log "dotnet-stack install failed (continuing)"
	fi
	if command -v dotnet-stack >/dev/null 2>&1; then
		with_timeout 120 dotnet-stack report --process-id "$APP_PID" > "$dir/dotnet-stack.txt" 2>&1 \
			|| log "dotnet-stack failed (see $dir/dotnet-stack.txt)"
	fi

	case "$(uname -s)" in
		Darwin)
			# Native stacks of every thread, including the AppKit, CoreAnimation and Metal frames managed stacks can't show.
			with_timeout 120 sample "$APP_PID" 10 -f "$dir/sample.txt" >/dev/null 2>&1 || log "sample failed"
			;;
		Linux)
			if command -v eu-stack >/dev/null 2>&1; then
				with_timeout 120 eu-stack -p "$APP_PID" > "$dir/eu-stack.txt" 2>&1 || true
			fi
			for t in /proc/"$APP_PID"/task/*; do
				[ -d "$t" ] || continue
				{ echo "== $t"; cat "$t/stat" 2>/dev/null; cat "$t/wchan" 2>/dev/null; echo; }
			done > "$dir/proc-threads.txt" 2>&1 || true
			;;
	esac

	log "capture complete: $dir"
}

log "watching '$LOG_FILE' for pid $APP_PID (capture after ${STALL_SECONDS}s, terminate after ${KILL_SECONDS}s without a new test)"

CAPTURED=0
LAST_PROGRESS=-1
LAST_PROGRESS_AT=$(date +%s)

while kill -0 "$APP_PID" 2>/dev/null; do
	sleep "$POLL_SECONDS"

	NOW=$(date +%s)
	PROGRESS=$(progress_count)
	if [ "$PROGRESS" != "$LAST_PROGRESS" ]; then
		LAST_PROGRESS=$PROGRESS
		LAST_PROGRESS_AT=$NOW
		CAPTURED=0
	fi

	AGE=$(( NOW - LAST_PROGRESS_AT ))

	if [ "$AGE" -ge "$STALL_SECONDS" ] && [ "$CAPTURED" -eq 0 ]; then
		CAPTURED=1
		capture "no test started for ${AGE}s"
	fi

	if [ "$KILL_SECONDS" -gt 0 ] && [ "$AGE" -ge "$KILL_SECONDS" ]; then
		last_test > "$OUT_DIR/stalled-test.txt"
		capture "terminating after ${AGE}s without a new test"
		log "terminating pid $APP_PID"
		kill -TERM "$APP_PID" 2>/dev/null || true
		for _ in $(seq 1 30); do
			kill -0 "$APP_PID" 2>/dev/null || break
			sleep 1
		done
		kill -KILL "$APP_PID" 2>/dev/null || true
		exit 0
	fi
done
