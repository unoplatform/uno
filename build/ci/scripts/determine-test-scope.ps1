<#
.SYNOPSIS
Determines which optional CI test scopes must run for a pull request based on the touched files.

.DESCRIPTION
This script inspects the diff between the PR head and its target branch to figure out which
optional test stages (template tests, the screenshot comparison, WebGPU, WebAssembly threads and
tvOS) should execute. It sets Azure DevOps variables (both standard and task output) for each scope
so subsequent stages can conditionally run.

When the script cannot determine scope (e.g., non-PR build or git fetch failure) it enables
every scope to stay safe.

.PARAMETER DefaultTargetBranch
Fallback branch used when System.PullRequest.TargetBranch is not available.
#>
param(
    [string]$DefaultTargetBranch = 'refs/heads/master'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scopeVariables = [ordered]@{
    TemplateTestsRequired = $false
    ScreenshotsRequired   = $false
    WebGpuTestsRequired   = $false
    WasmMTTestsRequired   = $false
    TvOSTestsRequired     = $false
}

# Heuristics:
#   TemplateTestsRequired - build infrastructure / project-shape changes that can affect the
#                           generated app templates.
#   ScreenshotsRequired   - code or XAML (styles, templates) in Uno.UI and above (the UI layer: src/Uno.UI*
#                           + src/AddIns), the samples being captured, or the snapshot pipeline itself.
#   WebGpuTestsRequired   - the WebGPU backend, its native packaging and loaders, or the runtime-test
#                           infrastructure. Gates every WebGPU lane but Windows's, which always runs.
#   WasmMTTestsRequired   - WebAssembly-specific code (wasm/WebAssembly paths, TypeScript and
#                           JavaScript under src), the dispatcher (Uno.UI.Dispatching), the
#                           runtime-test infrastructure, the files that gate the threads stage, and
#                           the build inputs of its SamplesApp publish (Directory.Build/Packages
#                           files, the net11 SDK pin, and .vsts-ci.yml and the uno-check install
#                           template for uno-check updates).
#   TvOSTestsRequired     - Apple-specific code or tvOS CI plumbing. tvOS shares the Skia layer with
#                           iOS, which runs on every PR, so other changes are covered there. Also
#                           matches PascalCase names (iOSResourceConverter) and the files that gate
#                           the tvOS stage, so a change to the gate runs the lane it gates.
$patterns = @{
    TemplateTestsRequired = [regex]'(?i)(?:^build/(?!winui-sync/)|\.csproj$|\.props$|\.targets$|^src/uno\.sdk/|^src/sourcegenerators/uno\.ui\.tasks/|^src/.*devserver.*|^src/.*remotecontrol.*)'
    ScreenshotsRequired   = [regex]'(?i)(?:^src/(?:uno\.ui|addins|samplesapp/).*\.(?:cs|xaml)$|^build/ci/tests/\.azure-devops-tests-desktop-windows(?:-snapshots)?\.yml$|^build/ci/templates/screenshot-compare\.yml$|^build/ci/scripts/determine-test-scope\.ps1$)'
    WebGpuTestsRequired   = [regex]'(?i)(?:webgpu|wgpu|^build/ci/tests/|^build/test-scripts/)'
    WasmMTTestsRequired   = [regex]'(?i)(?:wasm|webassembly|^src/uno\.ui\.dispatching/|^src/.*\.(?:ts|js)$|^build/ci/tests/|^build/test-scripts/|^build/ci/\.azure-devops-stages\.yml$|^build/ci/scripts/determine-test-scope\.ps1$|^(?:src/(?:(?!solutiontemplate/)[^/]+/)?)?directory\.(?:build|packages)\.(?:props|targets)$|^build/ci/net11/_global\.json$|^\.vsts-ci\.yml$|^build/ci/templates/dotnet-mobile-install-windows\.yml$)'
    TvOSTestsRequired     = [regex]'(?i)(?:^|[/._-])(?:tvos|ios|uikit|appleuikit|apple)(?:[/._-]|$)|(?:^|[/._-])(?-i:iOS|tvOS|UIKit|Apple)(?-i:[A-Z])|^build/ci/\.azure-devops-stages\.yml$|^build/ci/tests/\.azure-devops-tests-runtime-stages\.yml$|^build/ci/scripts/determine-test-scope\.ps1$'
}

function Set-TestScopeVariable {
    param(
        [string]$Name,
        [bool]$Value
    )

    $stringValue = if ($Value) { 'true' } else { 'false' }
    Write-Host "$Name requires tests: $stringValue"
    Write-Host "##vso[task.setvariable variable=$Name]$stringValue"
    Write-Host "##vso[task.setvariable variable=$Name;isOutput=true]$stringValue"
}

function Publish-TestScopes {
    param([System.Collections.IDictionary]$Values)

    foreach ($key in @($Values.Keys)) {
        Set-TestScopeVariable -Name $key -Value $Values[$key]
    }
}

function Enable-AllScopes {
    param([System.Collections.IDictionary]$Values)

    foreach ($key in @($Values.Keys)) {
        $Values[$key] = $true
    }
}

if ($env:BUILD_REASON -ne 'PullRequest') {
    Enable-AllScopes -Values $scopeVariables
    Publish-TestScopes -Values $scopeVariables
    return
}

$targetRef = if ([string]::IsNullOrWhiteSpace($env:SYSTEM_PULLREQUEST_TARGETBRANCH)) {
    $DefaultTargetBranch
} else {
    $env:SYSTEM_PULLREQUEST_TARGETBRANCH
}

$prevErrorPref = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
git fetch origin $targetRef --depth=200 2>&1 | Out-Null
$fetchExitCode = $LASTEXITCODE
$ErrorActionPreference = $prevErrorPref

if ($fetchExitCode -ne 0) {
    Write-Warning ("Unable to fetch {0} (exit code {1}). Falling back to enabling all test scopes." -f $targetRef, $fetchExitCode)
    Enable-AllScopes -Values $scopeVariables
    Publish-TestScopes -Values $scopeVariables
    # Reset LASTEXITCODE so the Azure pipeline step does not fail due to git fetch's non-zero exit code.
    $global:LASTEXITCODE = 0
    return
}

$diffArgs = @('--name-only', 'FETCH_HEAD..HEAD')
$changedFiles = git diff @diffArgs | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

if (-not $changedFiles) {
    Publish-TestScopes -Values $scopeVariables
    return
}

foreach ($file in $changedFiles) {
    $trimmed = $file.Trim()
    if ([string]::IsNullOrWhiteSpace($trimmed)) {
        continue
    }

    $normalized = $trimmed -replace '\\', '/'

    foreach ($scope in $patterns.GetEnumerator()) {
        if (-not $scopeVariables[$scope.Key] -and $scope.Value.IsMatch($normalized)) {
            Write-Host "File '$normalized' matches pattern for $($scope.Key)."
            $scopeVariables[$scope.Key] = $true
        }
    }
}

Publish-TestScopes -Values $scopeVariables
