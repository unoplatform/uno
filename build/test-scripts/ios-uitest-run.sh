#!/bin/bash
# ===========================================================================
# ios-uitest-run.sh — CI (Azure DevOps) entry point that runs the SamplesApp
# UI test suites against an iOS Simulator on a macOS hosted agent.
#
# What it does:
#   1. Picks the NUnit test filter from $UITEST_SNAPSHOTS_ONLY /
#      $UITEST_AUTOMATED_GROUP (snapshot groups, automated groups 1-5,
#      RuntimeTests, Benchmarks).
#   2. Resolves the iPad simulator on the runtime that matches the selected
#      Xcode, creating the device when the image ships none, and boots it.
#   3. Installs the pre-built SamplesApp bundle with `xcrun simctl install`.
#      This used to go through idb (Meta's iOS Development Bridge) because simctl
#      was unreliable on older Xcodes (microsoft/appcenter#2389), but installing
#      idb from Homebrew/PyPI cost ~6 minutes per shard and simctl has been the
#      only installer on the tvOS runner without trouble.
#   4. Runs the tests through the NUnit console, transforms the results and
#      maintains the failed-tests re-run list for retry stages.
# ===========================================================================
set -euo pipefail
set -x
IFS=$'\n\t'

# Ensure this script has no BOM even if it ever gets committed with one again
# (the BOM only breaks the shebang at exec time, but this is a safety net).
sed -i '' $'1s/^\xEF\xBB\xBF//' "$0"

# The pipeline has a re-run step that has never been reachable: every caller passes
# UITEST_ALLOW_RERUN=false. Re-running the whole 90 minute suite on a test failure does not fit
# the job budget, but re-running a setup that died before any test started does -- that is the
# case this sentinel covers (simulator boot, app install, toolchain), and it is exactly what
# aborted an iOS job on PR #24121 and cost a full stage retry.
UNO_IOS_TESTS_STARTED=false

report_harness_crash() {
	local status=$?

	if [ -n "${APP_LOG_PID:-}" ]; then
		kill -TERM "$APP_LOG_PID" 2>/dev/null || true
	fi

	if [ "$status" -ne 0 ] && [ "$UNO_IOS_TESTS_STARTED" != "true" ]; then
		echo "##vso[task.setvariable variable=UNO_IOS_HARNESS_CRASHED]true"

		# A failed first step fails the job even when the re-run step then passes, so leave the
		# verdict to the re-run.
		if [ "${UNO_HARNESS_RERUN_PENDING:-}" = "true" ]; then
			(set +x; echo "##vso[task.logissue type=warning]The test harness failed before any test started (exit $status); the re-run step will retry it.")
			echo "##vso[task.setvariable variable=UNO_TEST_RESULTS_EXPECTED]false"
			exit 0
		fi
	fi
}
trap report_harness_crash EXIT

if [ "$UITEST_SNAPSHOTS_ONLY" == 'true' ];
then
	export SCREENSHOTS_FOLDERNAME=ios-Snap

	# CommandBar disabled: https://github.com/unoplatform/uno/issues/1955
	# GridView and ListView are also disabled for instabilities
	# runGroup is used to parallelize the snapshots tests on multiple agents
	export TEST_FILTERS=" \
		FullyQualifiedName ~ SamplesApp.UITests.Snap \
		& TestCategory !~ automated:Uno.UI.Samples.Content.UITests.CommandBar \
		& TestCategory !~ automated:SamplesApp.Windows_UI_Xaml_Controls.ListView \
		& TestCategory !~ automated:GenericApp.Views.Content.UITests.GridView \
		& TestCategory !~ automated:Uno.UI.Samples.Content.UITests.GridView \
		& TestCategory ~ runGroup:$UITEST_SNAPSHOTS_GROUP \
	"
else
	export SCREENSHOTS_FOLDERNAME=ios

	# Note for test authors, add tests in the last group, notify devops
	# notify devops when the group gets too big.
	# See https://github.com/unoplatform/uno/issues/1955 for additional details

	if [ "$UITEST_AUTOMATED_GROUP" == '1' ];
	then
		export TEST_FILTERS=" \
			Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.ButtonTests \
			| Namespace = SamplesApp.UITests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Input.VisualState_Tests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.FlyoutTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.DatePickerTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.WUXProgressRingTests \
			| FullyQualifiedName ~ SamplesApp.UITests.Windows_UI_Xaml.DragAndDropTests.DragDrop_ListViewReorder_Automated \
			| Namespace = SamplesApp.UITests.MessageDialogTests \
		"
	elif [ "$UITEST_AUTOMATED_GROUP" == '2' ];
	then
		export TEST_FILTERS=" \
			Namespace = SamplesApp.UITests.Windows_UI_Xaml_Media.Animation_Tests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.ControlTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.TextBlockTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.ImageTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml.FocusManagerDirectionTests \
		"
	elif [ "$UITEST_AUTOMATED_GROUP" == '3' ];
	then
		export TEST_FILTERS=" \
			Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.PivotTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.CommandBarTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.ComboBoxTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Media_Animation \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.BorderTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.MenuFlyoutTests \
			| FullyQualifiedName ~ SamplesApp.UITests.Windows_UI_Xaml_Shapes.Basics_Shapes_Tests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.ScrollViewerTests \
		"
	elif [ "$UITEST_AUTOMATED_GROUP" == '4' ];
	then
		export TEST_FILTERS=" \
			Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.ListViewTests \
		"
	elif [ "$UITEST_AUTOMATED_GROUP" == '5' ];
	then
		export TEST_FILTERS=" \
			Namespace = SamplesApp.UITests.Microsoft_UI_Xaml_Controls.NumberBoxTests \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.ItemsControl \
			| Namespace = SamplesApp.UITests.Windows_UI_Xaml_Controls.TextBoxTests \
		"
	elif [ "$UITEST_AUTOMATED_GROUP" == 'RuntimeTests' ];
	then
		export TEST_FILTERS="FullyQualifiedName = SamplesApp.UITests.Runtime.RuntimeTests"

	elif [ "$UITEST_AUTOMATED_GROUP" == 'Benchmarks' ];
	then
		export TEST_FILTERS="FullyQualifiedName ~ SamplesApp.UITests.Runtime.BenchmarkDotNetTests"

	elif [ "$UITEST_AUTOMATED_GROUP" == 'Local' ];
	then
		# Use this group to debug failing UI tests locally
		export TEST_FILTERS="FullyQualifiedName ~ SamplesApp.UITests.Runtime.BenchmarkDotNetTests"
	fi
fi

if [ -n "${UITEST_VARIANT-}" ]; then
	export SCREENSHOTS_FOLDERNAME="$SCREENSHOTS_FOLDERNAME-$UITEST_VARIANT"
fi

export LOG_FILEPATH=$BUILD_SOURCESDIRECTORY/ios-ui-tests-logs/$SCREENSHOTS_FOLDERNAME/_logs
export LOG_PREFIX=`date +"%Y%m%d%H%M%S"`

# Create the log directory early so that the artifacts publish task works property
mkdir -p $LOG_FILEPATH

export UNO_UITEST_PLATFORM=iOS
export UNO_UITEST_SCREENSHOT_PATH=$BUILD_ARTIFACTSTAGINGDIRECTORY/screenshots/$SCREENSHOTS_FOLDERNAME

export UNO_ORIGINAL_TEST_RESULTS_DIRECTORY=$BUILD_SOURCESDIRECTORY/build
export UNO_ORIGINAL_TEST_RESULTS=$UNO_ORIGINAL_TEST_RESULTS_DIRECTORY/TestResult-original.xml
export UNO_TESTS_FAILED_LIST=$BUILD_SOURCESDIRECTORY/build/uitests-failure-results/failed-tests-ios-$SCREENSHOTS_FOLDERNAME-${UITEST_SNAPSHOTS_GROUP=automated}-${UITEST_AUTOMATED_GROUP=automated}-${UITEST_RUNTIME_TEST_GROUP=automated}.txt
export UNO_TESTS_RUNTIMETESTS_FAILED_LIST=$BUILD_SOURCESDIRECTORY/build/uitests-failure-results/failed-runtime-tests-ios-$SCREENSHOTS_FOLDERNAME-${UITEST_SNAPSHOTS_GROUP=automated}-${UITEST_AUTOMATED_GROUP=automated}-${UITEST_RUNTIME_TEST_GROUP=automated}.txt
export UNO_TESTS_RESPONSE_FILE=$BUILD_SOURCESDIRECTORY/build/nunit.response
export UNO_TESTS_LOCAL_TESTS_FILE=$BUILD_SOURCESDIRECTORY/src/SamplesApp/SamplesApp.UITests
export UNO_UITEST_BENCHMARKS_PATH=$BUILD_ARTIFACTSTAGINGDIRECTORY/benchmarks/ios-automated
export UNO_UITEST_RUNTIMETESTS_RESULTS_FILE_PATH=$BUILD_SOURCESDIRECTORY/build/RuntimeTestResults-ios-automated.xml

## Create the failed-tests directory up front, next to the log directory above: an abort
## between here and the transform tool (a failed app install, a sick simulator during
## teardown) otherwise leaves `PublishBuildArtifacts@1` retrying a missing PathtoPublish.
mkdir -p $(dirname ${UNO_TESTS_FAILED_LIST})
mkdir -p $(dirname ${UNO_TESTS_RUNTIMETESTS_FAILED_LIST})

# A device the image pre-creates: one created here spends 5-8 minutes in its first-boot data
# migration, sometimes past the boot watchdog. The 13-inch iPad Pro is the closest pre-created match to
# the 12.9-inch screen the tests were written against.
export UNO_UITEST_SIMULATOR_NAME="${UNO_UITEST_SIMULATOR_NAME:=iPad Pro 13-inch (M5)}"

_TFM="${TFM:=net10.0-ios26.0}"
export UnoTargetFrameworkOverride="$_TFM"

UITEST_IGNORE_RERUN_FILE="${UITEST_IGNORE_RERUN_FILE:=false}"

if [ -f "$UNO_TESTS_FAILED_LIST" ] && [ `cat "$UNO_TESTS_FAILED_LIST"` = "invalid-test-for-retry" ] && [ "$UITEST_IGNORE_RERUN_FILE" != "true" ]; then
	# The test results file only contains the re-run marker and no
	# other test to rerun. We can skip this run.
	echo "The file $UNO_TESTS_FAILED_LIST does not contain tests to re-run, skipping."
	echo "##vso[task.setvariable variable=UNO_TEST_RESULTS_EXPECTED]false"
	exit 0
fi

echo "Current system date"
date

# Use the runtime that ships with the selected Xcode, so moving to a newer image or Xcode needs no
# edit here. The Select Xcode step has already made sure that runtime is installed.
if [ -z "${UNO_UITEST_SIMULATOR_VERSION-}" ]; then
	IOS_SDK_VERSION=$(xcrun --sdk iphonesimulator --show-sdk-version)

	# simctl can list an incomplete set right after a runtime install or an Xcode switch.
	for attempt in 1 2 3 4 5 6; do
		UNO_UITEST_SIMULATOR_VERSION=$(xcrun simctl list runtimes --json | jq -r --arg ver "$IOS_SDK_VERSION" --arg name "$UNO_UITEST_SIMULATOR_NAME" '
			.runtimes
			| map(select(.isAvailable == true and (.identifier | test("SimRuntime\\.iOS")) and (.version | startswith($ver))
				and any(.supportedDeviceTypes[]?; .name == $name)))
			| sort_by(.version | split(".") | map(tonumber? // 0))
			| .[-1].identifier // empty')

		[ -n "$UNO_UITEST_SIMULATOR_VERSION" ] && break
		echo "Waiting for an iOS $IOS_SDK_VERSION simulator runtime to be listed (attempt $attempt)"
		sleep 5
	done

	if [ -z "$UNO_UITEST_SIMULATOR_VERSION" ]; then
		(set +x; echo "##vso[task.logissue type=error]UNOBLD008: No iOS $IOS_SDK_VERSION simulator runtime is available on this agent.")
		xcrun simctl list runtimes || true
		exit 1
	fi
fi
export UNO_UITEST_SIMULATOR_VERSION

find_ios_device() {
	xcrun simctl list devices --json | jq -r --arg sim "$UNO_UITEST_SIMULATOR_VERSION" --arg name "$UNO_UITEST_SIMULATOR_NAME" '
		(.devices[$sim] // [])
		| map(select(.name == $name and .isAvailable == true))
		| .[0].udid // empty'
}

UITEST_IOSDEVICE_ID=$(find_ios_device)

# Create the device when the image does not ship it (an override, or an image without it).
if [ -z "$UITEST_IOSDEVICE_ID" ]; then
	for attempt in 1 2 3 4 5 6; do
		IOS_DEVICETYPE_ID=$(xcrun simctl list devicetypes --json | jq -r --arg name "$UNO_UITEST_SIMULATOR_NAME" '
			.devicetypes
			| map(select(.name == $name))
			| .[0].identifier // empty')

		[ -n "$IOS_DEVICETYPE_ID" ] && break
		echo "Waiting for the '$UNO_UITEST_SIMULATOR_NAME' device type to be listed (attempt $attempt)"
		sleep 5
	done

	if [ -z "$IOS_DEVICETYPE_ID" ]; then
		(set +x; echo "##vso[task.logissue type=error]UNOBLD009: No '$UNO_UITEST_SIMULATOR_NAME' simulator device type is available on this agent.")
		xcrun simctl list devicetypes || true
		exit 1
	fi

	echo "Creating '$UNO_UITEST_SIMULATOR_NAME' ($IOS_DEVICETYPE_ID / $UNO_UITEST_SIMULATOR_VERSION)"
	UITEST_IOSDEVICE_ID=$(xcrun simctl create "$UNO_UITEST_SIMULATOR_NAME" "$IOS_DEVICETYPE_ID" "$UNO_UITEST_SIMULATOR_VERSION")
fi

export UITEST_IOSDEVICE_ID

export DEVICELIST_FILEPATH=$LOG_FILEPATH/DeviceList-$LOG_PREFIX.json
echo "Listing iOS simulators to $DEVICELIST_FILEPATH"
xcrun simctl list devices --json > $DEVICELIST_FILEPATH

# The boot takes minutes on the hosted agents; start it first so the transform tool build overlaps it.
echo "Starting simulator: [$UITEST_IOSDEVICE_ID] ($UNO_UITEST_SIMULATOR_VERSION / $UNO_UITEST_SIMULATOR_NAME)"
xcrun simctl boot "$UITEST_IOSDEVICE_ID" || true

# Build the transform tool in the background; it is only needed once the tests have run.
TRANSFORM_TOOL_BUILD_LOG=$LOG_FILEPATH/NUnitTransformTool-build.log
dotnet build $BUILD_SOURCESDIRECTORY/src/Uno.NUnitTransformTool > "$TRANSFORM_TOOL_BUILD_LOG" 2>&1 &
TRANSFORM_TOOL_BUILD_PID=$!

##
## Pre-install the application
##

# macOS ships no timeout(1): run a command under a watchdog that terminates it after `limit` seconds.
run_with_limit() {
	local limit="$1"
	shift
	local status=0

	"$@" &
	local pid=$!

	( sleep "$limit"; kill -TERM "$pid" 2>/dev/null ) &
	local watchdog_pid=$!

	wait "$pid" || status=$?

	kill -TERM "$watchdog_pid" 2>/dev/null || true
	wait "$watchdog_pid" 2>/dev/null || true

	return $status
}

# `xcrun simctl bootstatus -b` blocks until the device reports a finished boot, but it has no
# timeout of its own. Run it under a watchdog: a simulator that never finishes booting is then
# reported here, instead of surfacing further down as an opaque app install or launch failure.
wait_for_boot() {
	run_with_limit "$2" xcrun simctl bootstatus "$1" -b
}

echo "Waiting for the simulator to finish booting (started $(date))"
# A first boot runs the data migration, which alone took over 3 minutes on slow agents. Every job
# that went on to launch the app on a half-booted simulator failed anyway (the app died or hung
# until the job timeout), so give up instead: the harness re-run step then waits once more.
if ! wait_for_boot "$UITEST_IOSDEVICE_ID" 480; then
	(set +x; echo "##vso[task.logissue type=error]UNOBLD006: The simulator did not report a completed boot within 480s.")
	exit 1
fi
echo "Simulator boot wait finished ($(date))"

# Imported app bundle from artifacts is not executable, and simctl validates it while installing.
sudo chmod -R +x $UNO_UITEST_IOSBUNDLE_PATH

echo "Installing the app on the simulator: $UITEST_IOSDEVICE_ID"
if ! xcrun simctl install "$UITEST_IOSDEVICE_ID" "$UNO_UITEST_IOSBUNDLE_PATH"; then
	(set +x; echo "##vso[task.logissue type=warning]UNOBLD007: xcrun simctl install failed; retrying once")
	sleep 10

	if ! xcrun simctl install "$UITEST_IOSDEVICE_ID" "$UNO_UITEST_IOSBUNDLE_PATH"; then
		(set +x; echo "##vso[task.logissue type=error]UNOBLD007: xcrun simctl install failed twice on simulator $UITEST_IOSDEVICE_ID.")
		xcrun simctl list devices || true
		exit 1
	fi
fi

## Fail early if the transform tool did not build
if ! wait "$TRANSFORM_TOOL_BUILD_PID"; then
	cat "$TRANSFORM_TOOL_BUILD_LOG"
	(set +x; echo "##vso[task.logissue type=error]The NUnitTransformTool build failed")
	exit 1
fi
cat "$TRANSFORM_TOOL_BUILD_LOG"

cd $BUILD_SOURCESDIRECTORY/build

mkdir -p $UNO_UITEST_SCREENSHOT_PATH

# Move to the screenshot directory so that the output path is the proper one, as
# required by Xamarin.UITest
cd $UNO_UITEST_SCREENSHOT_PATH

## Build the NUnit configuration file
if [ -f "$UNO_TESTS_FAILED_LIST" ] && [ "$UITEST_IGNORE_RERUN_FILE" != "true" ]; then
    UNO_TESTS_FILTER=`cat $UNO_TESTS_FAILED_LIST`
else
    UNO_TESTS_FILTER=$TEST_FILTERS
fi

cd $UNO_TESTS_LOCAL_TESTS_FILE

# UNO_* variables for the app (e.g. UNO_WEBGPU=1 selects the WebGPU backend), space-separated; simctl hands every
# SIMCTL_CHILD_-prefixed variable to the launched app.
if [ -n "${UNO_TEST_APP_ENVIRONMENT-}" ]; then
	IFS=' ' read -r -a _UNO_APP_ENVIRONMENT <<< "$UNO_TEST_APP_ENVIRONMENT"
	for _uno_app_variable in "${_UNO_APP_ENVIRONMENT[@]}"; do
		export "SIMCTL_CHILD_$_uno_app_variable"
		echo "App environment: $_uno_app_variable"
	done
fi

echo "Starting tests in mode $UITEST_AUTOMATED_GROUP"

if [ "$UITEST_AUTOMATED_GROUP" == 'RuntimeTests' ];
then
	export SIMCTL_CHILD_UITEST_RUNTIME_TEST_GROUP=$UITEST_RUNTIME_TEST_GROUP
	export SIMCTL_CHILD_UITEST_RUNTIME_TEST_GROUP_COUNT=$UITEST_RUNTIME_TEST_GROUP_COUNT
	export SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE=/tmp/TestResult-`date +"%Y%m%d%H%M%S"`.xml

	# $UNO_TESTS_RUNTIMETESTS_FAILED_LIST file exists
	if [ -f "$UNO_TESTS_RUNTIMETESTS_FAILED_LIST" ]; then

		# if the  only contains `invalid-test-for-retry`, exit the script
		if [ `cat "$UNO_TESTS_RUNTIMETESTS_FAILED_LIST"` = "invalid-test-for-retry" ]; then
			echo "The file $UNO_TESTS_RUNTIMETESTS_FAILED_LIST does not contain tests to re-run, skipping."
			echo "##vso[task.setvariable variable=UNO_TEST_RESULTS_EXPECTED]false"
			exit 0
		fi

		export SIMCTL_CHILD_UITEST_RUNTIME_TESTS_FILTER=`cat $UNO_TESTS_RUNTIMETESTS_FAILED_LIST | base64 -b 0`

		# echo the failed filter list, if not empty
		if [ -n "$SIMCTL_CHILD_UITEST_RUNTIME_TESTS_FILTER" ]; then
			echo "Tests to run: $SIMCTL_CHILD_UITEST_RUNTIME_TESTS_FILTER"
		fi
	else
		export SIMCTL_CHILD_UITEST_RUNTIME_TESTS_FILTER=`bash $BUILD_SOURCESDIRECTORY/build/test-scripts/pr-runtime-tests-scope.sh`
		if [ -n "$SIMCTL_CHILD_UITEST_RUNTIME_TESTS_FILTER" ]; then
			echo "Pull request: running only the tests that reach platform code"
		fi
	fi

	# Stream the app's unified log to a file. The device log is only collected during teardown, which
	# a killed job never reaches, so a stalled run otherwise leaves no record of what the app was
	# doing. This file lands in the logs artifact and feeds the heartbeat below.
	export APP_LOG_FILEPATH=$LOG_FILEPATH/AppLog-$LOG_PREFIX.txt
	xcrun simctl spawn "$UITEST_IOSDEVICE_ID" log stream --style compact --level info \
		--predicate "processImagePath CONTAINS \"SamplesApp\"" > "$APP_LOG_FILEPATH" 2>&1 &
	APP_LOG_PID=$!

	# Capture the app's own output into the published logs, as the tvOS runner does: a startup failure
	# otherwise leaves nothing to diagnose, since the managed exception reaches neither the device log nor the
	# crash report. stderr carries it -- simctl notes log output usually goes there.
	APP_STDOUT="$LOG_FILEPATH/app-stdout-${UITEST_RUNTIME_TEST_GROUP}.log"
	APP_STDERR="$LOG_FILEPATH/app-stderr-${UITEST_RUNTIME_TEST_GROUP}.log"
	UNO_IOS_APP_LAUNCH_TIME=$(date '+%Y-%m-%d %H:%M:%S')
	xcrun simctl launch --stdout="$APP_STDOUT" --stderr="$APP_STDERR" "$UITEST_IOSDEVICE_ID" "$SAMPLESAPP_BUNDLE_ID"

	# get the process id for the app
	export APP_PID=`xcrun simctl spawn "$UITEST_IOSDEVICE_ID" launchctl list | grep "$SAMPLESAPP_BUNDLE_ID" | awk '{print $1}'`
	echo "App PID: $APP_PID"

	# The app writes `<results>.canary` before the first test, exactly as the WASM runner relies on.
	# A launch that reports a PID but never reaches the canary is a wedged simulator, not a slow
	# suite, and waiting the full budget for a results file that can never appear is what turns it
	# into an opaque job timeout. Fail while UNO_IOS_TESTS_STARTED is still false so the sentinel
	# routes this to the re-run step.
	CANARY_FILE="$SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE.canary"
	CANARY_TIMEOUT=$((5 * 60))
	CANARY_WAITED=0
	CANARY_APP_EXITED=false
	while [ ! -f "$CANARY_FILE" ] && [ $CANARY_WAITED -lt $CANARY_TIMEOUT ]; do
		sleep 10
		CANARY_WAITED=$((CANARY_WAITED + 10))

		if [ -n "${APP_PID:-}" ] && ! ps -p "$APP_PID" > /dev/null; then
			CANARY_APP_EXITED=true
			break
		fi
	done

	if [ ! -f "$CANARY_FILE" ]; then
		if [ "$CANARY_APP_EXITED" = "true" ]; then
			(set +x; echo "##vso[task.logissue type=error]UNOBLD010: The app (PID $APP_PID) exited after ${CANARY_WAITED}s without writing $CANARY_FILE, before reaching the first test.")
		else
			(set +x; echo "##vso[task.logissue type=error]UNOBLD010: The app did not write $CANARY_FILE within $((CANARY_TIMEOUT / 60))m. It launched (PID ${APP_PID:-unknown}) but never reached the first test.")
		fi
		echo "--- last 50 lines of the app stderr ---"
		tail -n 50 "$APP_STDERR" 2>/dev/null || true
		echo "--- last 50 lines of the app log ---"
		tail -n 50 "$APP_LOG_FILEPATH" 2>/dev/null || true
		exit 1
	fi

	echo "Canary file seen after ${CANARY_WAITED}s, the app has started running tests."
	UNO_IOS_TESTS_STARTED=true

	# Set the timeout in seconds
	UITEST_TEST_TIMEOUT_AS_MINUTES=${UITEST_TEST_TIMEOUT:0:${#UITEST_TEST_TIMEOUT}-1}
	TIMEOUT=$(($UITEST_TEST_TIMEOUT_AS_MINUTES * 60))
	# Collecting the device logs, the transform tool and the publish steps need several minutes.
	source $BUILD_SOURCESDIRECTORY/build/test-scripts/ci-job-budget.sh
	TIMEOUT=$(uno_job_wait_budget "$TIMEOUT" 600)

	if [ "$TIMEOUT" -lt 60 ]; then
		(set +x; echo "##vso[task.logissue type=error]UNOBLD011: No job budget is left to wait for test results. The steps before this point consumed the whole job timeout.")
		exit 1
	fi

	INTERVAL=15
	END_TIME=$((SECONDS+TIMEOUT))

	echo "Waiting for $SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE to be available..."

	# Loop until the file exists or the timeout is reached
	HEARTBEAT_EVERY=$((60 / INTERVAL))
	TICK=0
	APP_LOG_LINES_SEEN=0
	LOOP_START=$SECONDS
	UNO_IOS_APP_EXITED=false
	while [[ ! -f "$SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE" && $SECONDS -lt $END_TIME ]]; do
		sleep $INTERVAL
		TICK=$((TICK + 1))

		# Without this the CI log is silent for the whole wait, which is indistinguishable from a
		# hung agent: the stalls that prompted this went 80 minutes without printing a line. Report
		# progress every minute, including what the app logged since the last beat, so a stall names
		# the test it stalled on.
		if [ $((TICK % HEARTBEAT_EVERY)) -eq 0 ]; then
			APP_LOG_LINES_NOW=`wc -l < "$APP_LOG_FILEPATH" 2>/dev/null || echo 0`
			echo "[heartbeat] waited $(( (SECONDS - LOOP_START) / 60 ))m, $(( (END_TIME - SECONDS) / 60 ))m of budget left, app log +$((APP_LOG_LINES_NOW - APP_LOG_LINES_SEEN)) lines"
			tail -n 5 "$APP_LOG_FILEPATH" 2>/dev/null || true
			APP_LOG_LINES_SEEN=$APP_LOG_LINES_NOW
		fi

		# exit loop if the APP_PID is not running anymore
		if ! ps -p $APP_PID > /dev/null; then
			echo "The app is not running anymore"
			UNO_IOS_APP_EXITED=true
			break
		fi
	done

	if ! [ -f "$SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE" ]; then
 		echo "The file $SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE is not available, waiting 2 seconds"
 		sleep 2
 	fi
  
	# if the file exists, show a message
	if [ -f "$SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE" ]; then
		echo "The file $SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE is available, the test run is complete."

		# Copy the results to the build directory
		cp -f "$SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE" "$UNO_ORIGINAL_TEST_RESULTS"
	else
		# The app logs each test as it starts, so the last one logged is the one that hung or crashed.
		LAST_TEST=$(grep -o 'UnitTestsControl\[0\] Running test .*' "$APP_LOG_FILEPATH" 2>/dev/null | tail -n 1 | sed 's/^UnitTestsControl\[0\] Running test //') || true
		WAITED_MINUTES=$(( (SECONDS - LOOP_START) / 60 ))

		if [ "$UNO_IOS_APP_EXITED" = "true" ]; then
			# SamplesApp's dispatcher watchdog terminates the app when a test blocks the UI thread.
			if grep -q 'WatchDog detecting a stall in the dispatcher' "$APP_LOG_FILEPATH" 2>/dev/null; then
				EXIT_REASON="the dispatcher watchdog terminated it because the UI thread stalled"
			else
				EXIT_REASON="it crashed or was terminated"
			fi
			(set +x; echo "##vso[task.logissue type=error]UNOBLD014: The app exited after ${WAITED_MINUTES}m without writing $SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE: $EXIT_REASON. Last test started: ${LAST_TEST:-unknown}.")
		else
			(set +x; echo "##vso[task.logissue type=error]UNOBLD012: The test run timed out after $((TIMEOUT / 60))m without writing $SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE. The app started (the canary exists), so the run stalled part-way through; the device log and the app log below cover the stall. Last test started: ${LAST_TEST:-unknown}.")
		fi
		echo "--- last 50 lines of the app log ---"
		tail -n 50 "$APP_LOG_FILEPATH" 2>/dev/null || true
	fi

else

	echo "Test Parameters:"
	echo "  Timeout=$UITEST_TEST_TIMEOUT"
	echo "  Test filters: $UNO_TESTS_FILTER"

	## Run tests
	UNO_IOS_TESTS_STARTED=true
	dotnet run -c Release -- --results-directory $UNO_ORIGINAL_TEST_RESULTS_DIRECTORY --hangdump --hangdump-timeout 45m --hangdump-filename hang.dump --settings .runsettings --filter "$UNO_TESTS_FILTER" || true
fi

# Stop the app log stream so the file is complete before the artifacts task picks it up.
if [ -n "${APP_LOG_PID:-}" ]; then
	kill -TERM "$APP_LOG_PID" 2>/dev/null || true
	wait "$APP_LOG_PID" 2>/dev/null || true
	APP_LOG_PID=""
fi

# export the simulator logs
export TMP_LOG_FILEPATH=/tmp/DeviceLog-$LOG_PREFIX.logarchive
export LOG_FILE_DIRECTORY=$LOG_FILEPATH/$UITEST_AUTOMATED_GROUP-${UITEST_RUNTIME_TEST_GROUP=automated}-`date +"%Y%m%d%H%M%S"`
export LOG_FILEPATH_FULL=$LOG_FILE_DIRECTORY/DeviceLog-`date +"%Y%m%d%H%M%S"`.txt

mkdir -p $LOG_FILE_DIRECTORY

cp -fv "$UNO_ORIGINAL_TEST_RESULTS" $LOG_FILEPATH/Test-Results-$LOG_PREFIX.xml || true

# Copy all the dotnet test dmp files to the log directory
find $AGENT_TEMPDIRECTORY -name "*.dmp" -exec cp -v {} $LOG_FILEPATH \;
find $UNO_TESTS_LOCAL_TESTS_FILE -name "*.dmp" -exec cp -v {} $LOG_FILEPATH \;

# Teardown is best-effort: under `set -e` a sick simulator failing any of these aborts the
# script before the results are transformed and published, turning a diagnosable test failure
# into a bare non-zero exit.
## Take a screenshot
xcrun simctl io "$UITEST_IOSDEVICE_ID" screenshot $LOG_FILEPATH/capture-$LOG_PREFIX.png || true

# Collecting and dumping the device logs costs 2-6 minutes per shard and only helps diagnose a
# failing shard, so skip it for a run that produced results with no failures. A crash mid-run
# leaves no results file (runtime tests write it once, at the end), so it still collects.
results_have_failures() {
	local decoded

	# The runtime tests write UTF-16, which grep cannot match undecoded; a file that does not
	# decode counts as failed so its logs are still collected.
	decoded=$(iconv -f "$(file -b --mime-encoding "$1")" -t UTF-8 "$1") || return 0
	grep -Eq 'result="(Failed|Error)"' <<< "$decoded"
}

collect_device_logs=true
if [ -f "$UNO_ORIGINAL_TEST_RESULTS" ] && ! results_have_failures "$UNO_ORIGINAL_TEST_RESULTS"; then
	echo "All tests passed; skipping the device log collection"
	collect_device_logs=false
fi

# Each log step can hang on a sick simulator. Bound it so the transform tool and the publish steps
# still run before the job timeout, which would skip them and lose both results and retry list.
source $BUILD_SOURCESDIRECTORY/build/test-scripts/ci-job-budget.sh

if [ "$collect_device_logs" = true ]; then
	## Capture the device logs
	run_with_limit "$(uno_job_wait_budget 300 240)" \
		xcrun simctl spawn "$UITEST_IOSDEVICE_ID" log collect --output $TMP_LOG_FILEPATH || true
fi

## Shutting down simulator to reclaim memory, on every run as the tvOS runner does
echo "Shutting down simulator"
xcrun simctl shutdown "$UITEST_IOSDEVICE_ID" || true

if [ "$collect_device_logs" = true ]; then
	echo "Dumping device logs to $LOG_FILEPATH_FULL"
	log_show_args=(--style syslog)
	if [ -n "${UNO_IOS_APP_LAUNCH_TIME:-}" ]; then
		log_show_args+=(--start "$UNO_IOS_APP_LAUNCH_TIME")
	fi
	run_with_limit "$(uno_job_wait_budget 300 180)" \
		log show "${log_show_args[@]}" $TMP_LOG_FILEPATH > $LOG_FILEPATH_FULL || true
fi

echo "Searching for failures in device logs"
if [ ! -s "$LOG_FILEPATH_FULL" ]; then
	echo "Device log is empty or missing; skipping the log scans"
	: > "$LOG_FILEPATH_FULL"
fi
if grep -Eq "mini-generic-sharing.c:\d+, condition \`oti' not met" $LOG_FILEPATH_FULL
then
	# The application may crash without known cause, add a marker so the job can be restarted in that case.
    (set +x; echo "##vso[task.logissue type=error]UNOBLD001: mini-generic-sharing.c:XXX assertion reached (https://github.com/unoplatform/uno/issues/8167)")
fi

if grep -cq "Unhandled managed exception: Watchdog failed" $LOG_FILEPATH_FULL
then
	# The application UI thread stalled
    (set +x; echo "##vso[task.logissue type=error]UNOBLD002: Unknown failure, UI Thread Watchdog failed")
fi

# UIKit refuses to launch an app it considers misconfigured, such as one built with an SDK that requires the scene
# lifecycle while the app doesn't use it (#25659). The app then exits before any test runs.
LAUNCH_REFUSAL=$(grep -m1 -oE "Application failed to launch: [^.]*\." "$LOG_FILEPATH_FULL" || true)
if [ -n "$LAUNCH_REFUSAL" ]; then
	echo "##vso[task.logissue type=error]UNOBLD010: UIKit refused to launch the app. $LAUNCH_REFUSAL"
fi

if [ ! -f "$UNO_ORIGINAL_TEST_RESULTS" ]; then
	(set +x; echo "##vso[task.logissue type=error]UNOBLD003: ERROR: The test results file $UNO_ORIGINAL_TEST_RESULTS does not exist (did nunit crash ?)")
fi

echo "Copying crash reports"
cp -R ~/Library/Logs/DiagnosticReports/* $LOG_FILE_DIRECTORY || true

pushd $BUILD_SOURCESDIRECTORY/src/Uno.NUnitTransformTool

echo "Running NUnitTransformTool"

# Reported once: in RuntimeTests mode the runtime-test results below are the verdict.
REPORT_ORIGINAL=--report
[ "$UITEST_AUTOMATED_GROUP" == 'RuntimeTests' ] && REPORT_ORIGINAL=

## Fail the build when no test results could be read
dotnet run --no-build fail-empty $UNO_ORIGINAL_TEST_RESULTS

if [ $? -eq 0 ]; then
	dotnet run --no-build list-failed $UNO_ORIGINAL_TEST_RESULTS $UNO_TESTS_FAILED_LIST $REPORT_ORIGINAL
fi

if [ "$UITEST_AUTOMATED_GROUP" == 'RuntimeTests' ];
then
	## Fail the build when no runtime test results could be read
	dotnet run --no-build fail-empty $SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE

	if [ $? -eq 0 ]; then
		dotnet run --no-build list-failed $SIMCTL_CHILD_UITEST_RUNTIME_AUTOSTART_RESULT_FILE $UNO_TESTS_RUNTIMETESTS_FAILED_LIST --report
	fi
fi

popd

