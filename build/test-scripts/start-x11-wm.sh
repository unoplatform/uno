#!/bin/bash

# Starts fluxbox on $DISPLAY and waits until it manages the display. fluxbox sometimes fails to connect to a fresh
# Xvfb ("Couldn't connect to XServer"), so it is retried. Always exits 0: the run goes on without a window manager.
#
# A script of its own, because the callers run under `set -x`: a ##vso command inside a traced `sh -c '...'` argument
# would raise its annotation on every run.
#
# Usage: start-x11-wm.sh [seconds to wait per attempt]

WAIT_SECONDS=${1:-15}
ATTEMPTS=3
WM_CHECK="$(dirname "$0")/wait-for-x11-wm.py"

warn() { echo "##vso[task.logissue type=warning]$*"; }

if ! command -v fluxbox >/dev/null 2>&1; then
	warn "fluxbox is not installed, running without a window manager"
	exit 0
fi

FLUXBOX_LOG=$(mktemp)

for attempt in $(seq 1 $ATTEMPTS); do
	fluxbox > "$FLUXBOX_LOG" 2>&1 &
	FLUXBOX_PID=$!

	python3 "$WM_CHECK" "$WAIT_SECONDS"
	CHECK_RESULT=$?

	if [ $CHECK_RESULT -eq 0 ]; then
		echo "fluxbox manages $DISPLAY (attempt $attempt)"
		exit 0
	fi

	echo "--- fluxbox output, attempt $attempt ---"
	cat "$FLUXBOX_LOG"

	# Only 1 means "no window manager yet". Anything else is the check itself failing, which says nothing about fluxbox.
	if [ $CHECK_RESULT -ne 1 ]; then
		warn "Could not check for a window manager on $DISPLAY (exit code $CHECK_RESULT), assuming fluxbox started"
		exit 0
	fi

	if [ "$attempt" -lt $ATTEMPTS ]; then
		echo "No window manager on $DISPLAY after ${WAIT_SECONDS}s, restarting fluxbox"
		# KILL, so that the wait can't hang on a stuck fluxbox and no two instances compete for the display.
		kill -KILL $FLUXBOX_PID 2>/dev/null
		wait $FLUXBOX_PID 2>/dev/null
	fi
done

# The last instance is left running, in case it was only slow.
warn "No window manager on $DISPLAY after $ATTEMPTS fluxbox attempts. The tests run without one, so those that need fullscreen, maximize or activation can fail."
exit 0
