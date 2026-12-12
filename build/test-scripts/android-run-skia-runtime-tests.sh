#!/usr/bin/env bash
set -euo pipefail

# echo commands
set -x

export UITEST_IS_LOCAL=${UITEST_IS_LOCAL=false}
export UNO_UITEST_APP_ID="${UNO_UITEST_APP_ID=uno.platform.samplesapp.skia}"
export UNO_UITEST_ANDROIDAPK_PATH=$BUILD_SOURCESDIRECTORY/build/$SAMPLEAPP_ARTIFACT_NAME/android/$UNO_UITEST_APP_ID-Signed.apk
export UITEST_RUNTIME_TEST_GROUP=${UITEST_RUNTIME_TEST_GROUP=automated}
export UNO_ORIGINAL_TEST_RESULTS=$BUILD_SOURCESDIRECTORY/build/TestResult-original.xml
# A label (e.g. -webgpu) keeps a variant lane's retry list apart from the default lane's.
export UNO_TEST_RESULT_LABEL=${UNO_TEST_RESULT_LABEL:-}
# Extra intent extras for the app, e.g. "-e UNO_WEBGPU 1" to select the WebGPU backend.
export UNO_TEST_APP_EXTRAS=${UNO_TEST_APP_EXTRAS:-}
export UNO_TESTS_FAILED_LIST=$BUILD_SOURCESDIRECTORY/build/uitests-failure-results/failed-tests-skia-android${UNO_TEST_RESULT_LABEL}-runtimetests-$UITEST_RUNTIME_TEST_GROUP.txt

## Create the failed-tests directory up front: every abort path below (a crashed harness,
## a killed app, a non-zero transform tool) otherwise skips the mkdir and leaves
## `PublishBuildArtifacts@1` retrying a missing PathtoPublish for minutes.
mkdir -p $(dirname ${UNO_TESTS_FAILED_LIST})

export LOGS_PATH=$BUILD_ARTIFACTSTAGINGDIRECTORY/android-skia-$ANDROID_SIMULATOR_APILEVEL-$TARGETPLATFORM_NAME
mkdir -p $LOGS_PATH

if [ -f "$UNO_TESTS_FAILED_LIST" ]; then
	export UITEST_RUNTIME_TESTS_FILTER=`cat $UNO_TESTS_FAILED_LIST | base64 -w 0`

	# echo the failed filter list, if not empty
	if [ -n "$UNO_TESTS_FAILED_LIST" ]; then
		echo "Tests to run: $UNO_TESTS_FAILED_LIST"
	fi
else
	export UITEST_RUNTIME_TESTS_FILTER=`bash $BUILD_SOURCESDIRECTORY/build/test-scripts/pr-runtime-tests-scope.sh`
	if [ -n "$UITEST_RUNTIME_TESTS_FILTER" ]; then
		echo "Pull request: running only the tests that reach platform code"
	else
		# Set to non empty so adb does not complain
		export UITEST_RUNTIME_TESTS_FILTER="fA=="
	fi
fi

cd $BUILD_SOURCESDIRECTORY/build

export ANDROID_HOME=$BUILD_SOURCESDIRECTORY/build/android-sdk
export CMDLINETOOLS=commandlinetools-mac-8512546_latest.zip # works on Linux instances as well, somehow

if [[ ! -d $ANDROID_HOME ]];
then
	mkdir -p $ANDROID_HOME
	wget https://dl.google.com/android/repository/$CMDLINETOOLS
	unzip $CMDLINETOOLS -d $ANDROID_HOME/cmdline-tools
	rm $CMDLINETOOLS
	mv $ANDROID_HOME/cmdline-tools/cmdline-tools $ANDROID_HOME/cmdline-tools/latest
fi

AVD_NAME=xamarin_android_emulator
AVD_CONFIG_FILE=~/.android/avd/$AVD_NAME.avd/config.ini

if [[ ! -f $AVD_CONFIG_FILE ]];
then
	# Create a variable that sets x86_64 or aarch64 for the emulator based on the current architecture.
	# Used for local tested.
	EMU_ARCH=x86_64
	if [[ $(uname -m) == "arm64" ]]; then
		EMU_ARCH=arm64-v8a
	fi

	# dl.google.com now and then serves a truncated package, and sdkmanager then fails with
	# "Archive is not a ZIP archive". Downloading it again is enough.
	sdk_install() {
		for attempt in 1 2 3; do
			if echo "y" | $ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager --sdk_root=${ANDROID_HOME} --install "$1" | tr '\r' '\n' | uniq; then
				return 0
			fi
			echo "sdkmanager could not install $1 (attempt $attempt)"
			sleep 10
		done
		return 1
	}

	# Install AVD files
	sdk_install 'platform-tools'
	sdk_install 'build-tools;35.0.0'
	sdk_install 'platforms;android-28'
	sdk_install 'extras;android;m2repository'
	sdk_install "system-images;android-28;google_apis_playstore;$EMU_ARCH"
	sdk_install "system-images;android-$ANDROID_SIMULATOR_APILEVEL;google_apis_playstore;$EMU_ARCH"
	IMAGE_REVISION=$(grep -h "Pkg.Revision" "$ANDROID_HOME/system-images/android-$ANDROID_SIMULATOR_APILEVEL/google_apis_playstore/$EMU_ARCH/source.properties" | cut -d= -f2 | cut -d. -f1 || true)
	echo "System image android-$ANDROID_SIMULATOR_APILEVEL revision: $IMAGE_REVISION"
	# Before revision 7, the API 36 image's Vulkan driver crashes the app partway through the run (#25655).
	if [[ "$ANDROID_SIMULATOR_APILEVEL" == "36" && "${IMAGE_REVISION:-0}" -lt 7 ]]; then
		(set +x; echo "##vso[task.logissue type=error]The android-36 system image is revision ${IMAGE_REVISION:-unknown}; revision 7 or later is required (#25655).")
		exit 1
	fi

	# Create emulator
	echo "no" | $ANDROID_HOME/cmdline-tools/latest/bin/avdmanager create avd -n "$AVD_NAME" --abi $EMU_ARCH -k "system-images;android-$ANDROID_SIMULATOR_APILEVEL;google_apis_playstore;$EMU_ARCH" --sdcard 128M --force

	# Bump the heap size as the tests are stressing the application
	echo "vm.heapSize=256M" >> $AVD_CONFIG_FILE

	# Force the orentation to landscape as most tests expect it to be this way
	echo "hw.initialOrientation=landscape" >> $AVD_CONFIG_FILE

	echo $ANDROID_HOME/emulator/emulator -list-avds

	echo "Checking for hardware acceleration"
	$ANDROID_HOME/emulator/emulator -accel-check

	echo "Starting emulator"

	# kickstart ADB
	$ANDROID_HOME/platform-tools/adb devices

	# Show the emulator when running locally
	if [ "$UITEST_IS_LOCAL" == "true" ];
	then
		export EMU_NO_WINDOW=""
	else
		export EMU_NO_WINDOW="-no-window"
	fi

	# Start emulator in background
	nohup $ANDROID_HOME/emulator/emulator \
		-avd "$AVD_NAME" \
		-skin 1280x800 \
		-memory 4096 \
		$EMU_NO_WINDOW \
		-gpu swiftshader_indirect \
		-no-snapshot \
		-noaudio \
		-no-boot-anim \
		-prop ro.debuggable=1 \
		> $LOGS_PATH/android-emulator-log-$UNO_UITEST_BUCKET_ID-$UITEST_TEST_MODE_NAME.txt 2>&1 &

	# Wait for the emulator to finish booting
	source $BUILD_SOURCESDIRECTORY/build/test-scripts/android-uitest-wait-systemui.sh 500

else
	# Restart the emulator to avoid running first-time tasks
	$ANDROID_HOME/platform-tools/adb reboot

	# Wait for the emulator to finish booting
	source $BUILD_SOURCESDIRECTORY/build/test-scripts/android-uitest-wait-systemui.sh 500
fi

# list active devices
$ANDROID_HOME/platform-tools/adb devices

echo "Emulator started"

# The default ring buffer keeps only the last ~20 minutes of a run's logs, so a crash late in the run lost
# the tests that led up to it.
$ANDROID_HOME/platform-tools/adb logcat -b main,system,crash -G 64M || echo "WARNING: could not enlarge the logcat buffers"

# The Play Store updates itself and Google Play services a few minutes into the run. Replacing Play services kills
# the keyboard process, and after it restarts the app's keyboard hide requests can be rejected for the rest of the
# run, which leaves the keyboard up and the content scrolled above it for every later test.
$ANDROID_HOME/platform-tools/adb shell pm disable-user --user 0 com.android.vending || (set +x; echo "##vso[task.logissue type=warning]Could not disable the Play Store; it may update packages during the run.")

# Install the app
$ANDROID_HOME/platform-tools/adb install $UNO_UITEST_ANDROIDAPK_PATH

UITEST_RUNTIME_AUTOSTART_RESULT_FILENAME="TestResult-`date +"%Y%m%d%H%M%S"`.xml"
UITEST_RUNTIME_AUTOSTART_RESULT_LOCAL_PATH="$BUILD_SOURCESDIRECTORY/build/$UITEST_RUNTIME_AUTOSTART_RESULT_FILENAME"
UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_BASE_PATH="/storage/emulated/0/Android/data/$UNO_UITEST_APP_ID/files"
UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_PATH="$UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_BASE_PATH/$UITEST_RUNTIME_AUTOSTART_RESULT_FILENAME"

# grant the storage permission to the app to write the test results and read the environment file
$ANDROID_HOME/platform-tools/adb shell pm grant $UNO_UITEST_APP_ID android.permission.WRITE_EXTERNAL_STORAGE
$ANDROID_HOME/platform-tools/adb shell pm grant $UNO_UITEST_APP_ID android.permission.READ_EXTERNAL_STORAGE

# `adb install` returns before the app's own PACKAGE_ADDED broadcast is delivered, and on a freshly
# booted emulator the queues are still busy with boot broadcasts: it has landed up to 26s after
# `am start`, relaunching the Activity in the middle of the test run. Let the queues drain first.
sleep 5
if ! timeout 180 $ANDROID_HOME/platform-tools/adb shell am wait-for-broadcast-idle; then
	(set +x; echo "##vso[task.logissue type=warning]The broadcast queues were not idle after 180s; starting the app anyway.")
fi

# Resolve the launcher activity from the installed package instead of hardcoding it. The Java
# Callable Wrapper package name is generated by the Android toolchain and is not stable: the Mono
# build emits `crc64<hash>` while the NativeAOT typemap emits `scrc64<hash>`, and the hash itself
# changes whenever the activity's namespace or assembly changes. Hardcoding it silently breaks the
# run with "Activity class {...} does not exist" and an empty test result.
UNO_UITEST_ACTIVITY=$($ANDROID_HOME/platform-tools/adb shell cmd package resolve-activity --brief "$UNO_UITEST_APP_ID" 2>/dev/null | tail -n 1 | tr -d '\r' || true)

if [[ "$UNO_UITEST_ACTIVITY" != */* ]]; then
	echo "ERROR: could not resolve a launcher activity for $UNO_UITEST_APP_ID"
	$ANDROID_HOME/platform-tools/adb shell cmd package resolve-activity "$UNO_UITEST_APP_ID" || true
	exit 1
fi

echo "Resolved launcher activity: $UNO_UITEST_ACTIVITY"

# A dialog that took window focus since the launcher check would keep the keyboard from ever showing.
$ANDROID_HOME/platform-tools/adb shell am broadcast -a android.intent.action.CLOSE_SYSTEM_DIALOGS > /dev/null
echo "Focused window before launch: $($ANDROID_HOME/platform-tools/adb shell dumpsys window | grep -m1 mCurrentFocus | tr -d '\r')"

# start the android app using environment variables using adb
$ANDROID_HOME/platform-tools/adb shell am start \
  -n "$UNO_UITEST_ACTIVITY" \
  -e UITEST_RUNTIME_TEST_GROUP "$UITEST_RUNTIME_TEST_GROUP" \
  -e UITEST_RUNTIME_TEST_GROUP_COUNT "$UITEST_RUNTIME_TEST_GROUP_COUNT" \
  -e UITEST_RUNTIME_AUTOSTART_RESULT_FILE "$UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_PATH" \
  -e UITEST_RUNTIME_TESTS_FILTER "$UITEST_RUNTIME_TESTS_FILTER" \
  $UNO_TEST_APP_EXTRAS

TIMEOUT=0
if [ "${UITEST_TEST_TIMEOUT:${#UITEST_TEST_TIMEOUT}-1:1}" = "s" ]; then
	# UITEST_TEST_TIMEOUT ends with `s`; assume it's seconds
	TIMEOUT=${UITEST_TEST_TIMEOUT:0:${#UITEST_TEST_TIMEOUT}-1}
else
	# UITEST_TEST_TIMEOUT doesn't end with `s`; assume it's minutes.
	TIMEOUT=$((${UITEST_TEST_TIMEOUT:0:${#UITEST_TEST_TIMEOUT}-1} * 60))
fi

# Pulling the results and logcat, the transform tool and the publish steps need a few minutes.
source $BUILD_SOURCESDIRECTORY/build/test-scripts/ci-job-budget.sh
TIMEOUT=$(uno_job_wait_budget "$TIMEOUT" 300)

END_TIME=$((SECONDS+TIMEOUT))

echo "Waiting for $UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_PATH to be available..."

DEVICE_SCREENSHOT_PATH="/data/local/tmp/screenshot.png"
LOGS_SCREENSHOT_PATH="$LOGS_PATH/android-device-screenshot-$UNO_UITEST_BUCKET_ID-$UITEST_RUNTIME_TEST_GROUP-$UITEST_TEST_MODE_NAME.interim.png"

# The crash buffer holds the reason the app died (FATAL EXCEPTION, native tombstone), which is otherwise
# only in the device log artifact.
report_app_death() {
	(set +x; echo "##vso[task.logissue type=error]$1 The crash buffer follows; the device log artifact has the context.")
	$ANDROID_HOME/platform-tools/adb logcat -d -b crash | tail -n 80 || true
}

while [[ $SECONDS -lt $END_TIME ]]; do
    sleep 15

	## Dump the emulator's system log
	if ! $ANDROID_HOME/platform-tools/adb shell logcat -d > $LOGS_PATH/android-device-log-$UNO_UITEST_BUCKET_ID-$UITEST_RUNTIME_TEST_GROUP-$UITEST_TEST_MODE_NAME.interim.txt; then
		# adb exits 255 once the emulator process is gone. The interim log keeps the last dump that worked.
		(set +x; echo "##vso[task.logissue type=error]adb lost the emulator (it crashed or stopped responding), see the emulator log artifact.")
		break
	fi

	$ANDROID_HOME/platform-tools/adb shell screencap "$DEVICE_SCREENSHOT_PATH" || echo "ERROR: could not adb screencap $DEVICE_SCREENSHOT_PATH"
	$ANDROID_HOME/platform-tools/adb pull "$DEVICE_SCREENSHOT_PATH" "$LOGS_SCREENSHOT_PATH" || echo "ERROR: could not adb pull $DEVICE_SCREENSHOT_PATH"

	# exit loop if the output file exists
	if $ANDROID_HOME/platform-tools/adb shell test -e "$UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_PATH" ; then
		echo "Test result file $UITEST_RUNTIME_AUTOSTART_RESULT_FILENAME exists on-device."
		break
	fi

    # exit loop if the APP_PID is not running anymore
    if ! $ANDROID_HOME/platform-tools/adb shell ps | grep "$UNO_UITEST_APP_ID" > /dev/null; then
        # The process can also exit after writing the results, so look for the file once more.
        if ! $ANDROID_HOME/platform-tools/adb shell test -e "$UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_PATH"; then
            report_app_death "The app is not running anymore and wrote no test results."
        fi
        break
    fi

    # A NativeAOT app can outlive its own fatal exception, so the process check above never fires
    if $ANDROID_HOME/platform-tools/adb logcat -d -b crash | grep "Process: $UNO_UITEST_APP_ID," > /dev/null; then
        report_app_death "The app crashed."
        break
    fi
done

if [[ $SECONDS -ge $END_TIME ]]; then
	(set +x; echo "##vso[task.logissue type=error]The test run did not finish within ${TIMEOUT}s.")
fi

$ANDROID_HOME/platform-tools/adb pull $UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_PATH $UITEST_RUNTIME_AUTOSTART_RESULT_FILENAME || echo "ERROR: could not adb pull $UITEST_RUNTIME_AUTOSTART_RESULT_DEVICE_PATH"

## Dump the emulator's system log
$ANDROID_HOME/platform-tools/adb shell logcat -d > $LOGS_PATH/android-device-log-$UNO_UITEST_BUCKET_ID-$UITEST_RUNTIME_TEST_GROUP-$UITEST_TEST_MODE_NAME.txt \
	|| echo "ERROR: could not dump the device log, the interim one is the last that was captured"


if [ ! -f "$UITEST_RUNTIME_AUTOSTART_RESULT_FILENAME" ]; then
	echo "ERROR: The test results file $UITEST_RUNTIME_AUTOSTART_RESULT_FILENAME does not exist (did nunit crash ?)"
	exit 1
fi

## Export the failed tests list for reuse in a pipeline retry
pushd $BUILD_SOURCESDIRECTORY/src/Uno.NUnitTransformTool

echo "Running NUnitTransformTool"

## Fail the build when no test results could be read
dotnet run fail-empty $UITEST_RUNTIME_AUTOSTART_RESULT_LOCAL_PATH

if [ $? -eq 0 ]; then
	dotnet run list-failed $UITEST_RUNTIME_AUTOSTART_RESULT_LOCAL_PATH $UNO_TESTS_FAILED_LIST --report
fi

popd
