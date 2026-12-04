Set-PSDebug -Trace 1

$ErrorActionPreference = 'Stop'

function Assert-ExitCodeIsZero()
{
    if ($LASTEXITCODE -ne 0)
    {
        throw "Exit code must be zero."
	}
}


# UNO_TEST_RESULT_LABEL keeps apart the results of lanes that share this script (e.g. "-webgpu").
$UNO_TESTS_FAILED_LIST="$env:BUILD_SOURCESDIRECTORY\build\uitests-failure-results\failed-tests-windows-runtimetests-windows$env:UNO_TEST_RESULT_LABEL-$env:UITEST_RUNTIME_TEST_GROUP.txt"
$TEST_RESULTS_FILE="$env:build_sourcesdirectory\build\skia-windows$env:UNO_TEST_RESULT_LABEL-runtime-tests-results.xml"

# Create the failed-tests directory up front so a crashed run still has somewhere to write,
# and PublishBuildArtifacts@1 does not retry a missing PathtoPublish.
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $UNO_TESTS_FAILED_LIST) | Out-Null

# convert the content of the file UNO_TESTS_FAILED_LIST to base64 and set it to UITEST_RUNTIME_TESTS_FILTER, if the file exists
if (Test-Path $UNO_TESTS_FAILED_LIST) {
    $base64 = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes((Get-Content $UNO_TESTS_FAILED_LIST)))
    $env:UITEST_RUNTIME_TESTS_FILTER="$base64"
}

cd $env:SamplesAppArtifactPath
# A NativeAOT publish is a native executable; the JIT build runs through the dotnet host.
if ($env:UNO_TEST_APP_NATIVE -eq 'true') {
    # Piped so PowerShell waits for the GUI-subsystem executable to exit.
    .\SamplesApp.exe --runtime-tests=$TEST_RESULTS_FILE | Out-Default
} else {
    dotnet SamplesApp.dll --runtime-tests=$TEST_RESULTS_FILE
}

## Export the failed tests list for reuse in a pipeline retry
pushd $env:BUILD_SOURCESDIRECTORY/src/Uno.NUnitTransformTool

echo "Running NUnitTransformTool"

## Fail the build when no test results could be read
dotnet run fail-empty $TEST_RESULTS_FILE

Assert-ExitCodeIsZero

dotnet run list-failed $TEST_RESULTS_FILE $UNO_TESTS_FAILED_LIST --report

popd
