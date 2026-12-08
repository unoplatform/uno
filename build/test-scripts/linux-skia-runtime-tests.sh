#!/bin/bash
set -x #echo on
set -euo pipefail
IFS=$'\n\t'

export UITEST_RUNTIME_TEST_GROUP=${UITEST_RUNTIME_TEST_GROUP:-}
export UNO_TEST_RESULT_LABEL=${UNO_TEST_RESULT_LABEL:-}

export UNO_TESTS_FAILED_LIST=$BUILD_SOURCESDIRECTORY/build/uitests-failure-results/failed-tests-skia-linux${UNO_TEST_RESULT_LABEL}-runtimetests-$UITEST_RUNTIME_TEST_GROUP.txt
export TEST_RESULTS_FILE=$BUILD_SOURCESDIRECTORY/build/skia-linux${UNO_TEST_RESULT_LABEL}-runtime-tests-results.xml

## The pipeline arms this as "false" before the dependency install; flipping it here tells the
## publish tasks the test step actually started, so they only report a missing results file
## when there is a real harness failure rather than a killed job.
echo "##vso[task.setvariable variable=UNO_TESTS_STEP_RAN]true"

## Create the failed-tests directory up front: every abort path below (a crashed harness,
## a killed app, a non-zero transform tool) otherwise skips the mkdir and leaves
## `PublishBuildArtifacts@1` retrying a missing PathtoPublish for minutes.
mkdir -p "$(dirname "$UNO_TESTS_FAILED_LIST")"

if [ -f "$UNO_TESTS_FAILED_LIST" ]; then
	export UITEST_RUNTIME_TESTS_FILTER=`cat $UNO_TESTS_FAILED_LIST | base64 -w 0`

	# echo the failed filter list, if not empty
	if [ -n "$UITEST_RUNTIME_TESTS_FILTER" ]; then
		echo "Tests to run: $UITEST_RUNTIME_TESTS_FILTER"
	fi
else
	export UITEST_RUNTIME_TESTS_FILTER=`bash $BUILD_SOURCESDIRECTORY/build/test-scripts/pr-runtime-tests-scope.sh`
	if [ -n "$UITEST_RUNTIME_TESTS_FILTER" ]; then
		echo "Pull request: running only the tests that reach platform code"
	fi
fi

USE_XVFB=${1:-true}
USE_WESTON=${2:-false}

# Grant access to DRM and framebuffer devices if they exist, so the app
# can use hardware rendering instead of falling back to headless mode.
sudo chmod a+rw /dev/dri/card* 2>/dev/null || true
sudo chmod a+rw /dev/fb* 2>/dev/null || true

# A NativeAOT publish is a native executable; the JIT build runs through the dotnet host.
if [ "${UNO_TEST_APP_NATIVE:-false}" = "true" ]; then
	export APP_COMMAND="./SamplesApp"
else
	export APP_COMMAND="dotnet SamplesApp.dll"
fi

# A native crash otherwise leaves only the console's managed frames. The crash report JSON holds every thread's
# native and managed stack; a mini dump (no heap) keeps it small on agents that are short of disk.
export DOTNET_DbgEnableMiniDump=1
export DOTNET_DbgMiniDumpType=1
export DOTNET_DbgMiniDumpName="$BUILD_SOURCESDIRECTORY/build/uitests-failure-results/coredump-linux${UNO_TEST_RESULT_LABEL}.%p"
export DOTNET_EnableCrashReport=1

cd "$SamplesAppArtifactPath"
# Pipeline artifacts don't keep the executable bit.
[ "${UNO_TEST_APP_NATIVE:-false}" = "true" ] && chmod +x ./SamplesApp
if [ "$USE_WESTON" = "true" ]; then
	# Keep the compositor and all clients isolated from the agent's desktop session.
	XDG_RUNTIME_DIR="$(mktemp -d)"
	export XDG_RUNTIME_DIR
	WESTON_PID=
	XVFB_PID=
	cleanup_wayland()
	{
		if [ -n "$WESTON_PID" ]; then
			kill "$WESTON_PID" 2>/dev/null || true
			wait "$WESTON_PID" 2>/dev/null || true
		fi
		if [ -n "$XVFB_PID" ]; then
			kill "$XVFB_PID" 2>/dev/null || true
			wait "$XVFB_PID" 2>/dev/null || true
		fi
		rm -rf "$XDG_RUNTIME_DIR"
	}
	trap cleanup_wayland EXIT
	trap 'exit 130' INT
	trap 'exit 143' TERM
	chmod 700 "$XDG_RUNTIME_DIR"
	unset DISPLAY
	export WAYLAND_DISPLAY=uno-runtime-tests
	WESTON_LOG="$BUILD_SOURCESDIRECTORY/build/uitests-failure-results/weston${UNO_TEST_RESULT_LABEL}.log"
	# Wayland only lets a focused client set the clipboard, so the compositor needs a seat: headless Weston's
	# --fake-seat where available, otherwise Weston's X11 backend in a private Xvfb, whose seat has a keyboard.
	WESTON_BACKEND=(--backend=headless)
	WESTON_X_DISPLAY=
	if weston --help 2>&1 | grep -q -- --fake-seat; then
		WESTON_BACKEND+=(--fake-seat)
	elif command -v Xvfb >/dev/null 2>&1; then
		for n in $(seq 90 120); do
			if [ ! -e "/tmp/.X11-unix/X$n" ] && [ ! -e "/tmp/.X$n-lock" ]; then
				WESTON_X_DISPLAY=":$n"
				break
			fi
		done
		if [ -n "$WESTON_X_DISPLAY" ]; then
			Xvfb "$WESTON_X_DISPLAY" -screen 0 1280x1024x24 -nolisten tcp &
			XVFB_PID=$!
			for i in $(seq 1 50); do
				if [ -e "/tmp/.X11-unix/X${WESTON_X_DISPLAY#:}" ]; then
					break
				fi
				sleep 0.2
			done
			WESTON_BACKEND=(--backend=x11 --use-pixman)
		fi
	fi
	DISPLAY="$WESTON_X_DISPLAY" weston "${WESTON_BACKEND[@]}" --socket="$WAYLAND_DISPLAY" --width=1280 --height=1024 --scale=1 --idle-time=0 --log="$WESTON_LOG" &
	WESTON_PID=$!
	WESTON_READY=false
	for i in $(seq 1 50); do
		if ! kill -0 "$WESTON_PID" 2>/dev/null; then
			break
		fi
		if [ -S "$XDG_RUNTIME_DIR/$WAYLAND_DISPLAY" ]; then
			WESTON_READY=true
			break
		fi
		sleep 0.2
	done
	if [ "$WESTON_READY" != true ]; then
		echo "Weston failed to become ready" >&2
		cat "$WESTON_LOG" >&2 || true
		exit 1
	fi

	RUNTIME_LOG="$BUILD_SOURCESDIRECTORY/build/uitests-failure-results/wayland-runtime${UNO_TEST_RESULT_LABEL}.log"
	if [ "${UNO_TEST_APP_NATIVE:-false}" = "true" ]; then
		./SamplesApp --runtime-tests="$TEST_RESULTS_FILE" > "$RUNTIME_LOG" 2>&1 || true
	else
		dotnet SamplesApp.dll --runtime-tests="$TEST_RESULTS_FILE" > "$RUNTIME_LOG" 2>&1 || true
	fi
	cat "$RUNTIME_LOG"
	grep -q '^SamplesApp host: Uno.UI.Runtime.Wayland$' "$RUNTIME_LOG"
	# Without EGL the host falls back to software rendering, which this lane is not meant to cover.
	grep -q "won negotiation on context kind 'OpenGLES'" "$RUNTIME_LOG"
elif [ "$USE_XVFB" = "true" ]; then
	# fluxbox sometimes fails to connect to the fresh Xvfb ("Couldn't connect to XServer"). Without a window manager
	# nothing honors fullscreen, maximize or reparenting, so the tests start only once one manages the display.
	export WM_CHECK="$BUILD_SOURCESDIRECTORY/build/test-scripts/wait-for-x11-wm.py"
	xvfb-run --auto-servernum --server-args='-screen 0 1280x1024x24' sh -c '
		for attempt in 1 2 3; do
			fluxbox &
			if python3 "$WM_CHECK" 15; then
				break
			fi
			kill $! 2>/dev/null
			echo "##vso[task.logissue type=warning]No window manager on $DISPLAY after fluxbox attempt $attempt"
		done
		$APP_COMMAND --runtime-tests=$TEST_RESULTS_FILE' || true # sometimes we crash during app shutdown, so we're forcing a 0 exit code
elif [ "${UNO_TEST_APP_NATIVE:-false}" = "true" ]; then
	./SamplesApp --runtime-tests=$TEST_RESULTS_FILE || true
else
	dotnet SamplesApp.dll --runtime-tests=$TEST_RESULTS_FILE || true
fi

## Export the failed tests list for reuse in a pipeline retry
pushd $BUILD_SOURCESDIRECTORY/src/Uno.NUnitTransformTool

echo "Running NUnitTransformTool"

## Fail the build when no test results could be read
dotnet run fail-empty $TEST_RESULTS_FILE

if [ $? -eq 0 ]; then
	dotnet run list-failed $TEST_RESULTS_FILE $UNO_TESTS_FAILED_LIST --report
fi

popd
